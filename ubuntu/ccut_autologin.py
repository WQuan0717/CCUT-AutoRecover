#!/usr/bin/env python3
"""Headless CCUT portal authentication; no desktop, Wi-Fi switching or root required."""
from __future__ import annotations

import argparse
import dataclasses
import fcntl
import ipaddress
import json
import os
from pathlib import Path
import re
import selectors
import signal
import stat
import subprocess
import sys
import time
from urllib.parse import urlencode, urljoin, urlsplit


CONFIG_DIR = Path(os.environ.get("XDG_CONFIG_HOME", Path.home() / ".config")) / "ccut-autologin"
STATE_DIR = Path(os.environ.get("XDG_STATE_HOME", Path.home() / ".local/state")) / "ccut-autologin"
BACKOFF = (30, 60, 120, 300)


@dataclasses.dataclass(frozen=True)
class Context:
    interface: str
    uuid: str
    name: str
    address: str
    gateway: str


@dataclasses.dataclass(frozen=True)
class Reply:
    status: int = 0
    body: bytes = b""
    location: str = ""


@dataclasses.dataclass(frozen=True)
class Outcome:
    state: str
    retry: int | None = None
    observed_ip: str = ""


def private_directory(path: Path) -> None:
    path.mkdir(parents=True, exist_ok=True, mode=0o700)
    path.chmod(0o700)


def private_json(path: Path, value: dict) -> None:
    private_directory(path.parent)
    temporary = path.with_name(path.name + ".tmp")
    fd = os.open(temporary, os.O_WRONLY | os.O_CREAT | os.O_TRUNC | os.O_NOFOLLOW, 0o600)
    with os.fdopen(fd, "w", encoding="utf-8") as stream:
        json.dump(value, stream, ensure_ascii=False)
    os.replace(temporary, path)


def read_private_json(path: Path) -> dict:
    fd = os.open(path, os.O_RDONLY | os.O_NOFOLLOW)
    with os.fdopen(fd, "r", encoding="utf-8-sig") as stream:
        metadata = os.fstat(stream.fileno())
        if not stat.S_ISREG(metadata.st_mode) or metadata.st_uid != os.getuid() or metadata.st_mode & 0o077:
            raise PermissionError("credential permissions must be owner-only")
        value = json.load(stream)
    if not isinstance(value, dict):
        raise ValueError("expected object")
    return value


def command(args: list[str], timeout: int = 8) -> str:
    environment = dict(os.environ, LC_ALL="C", LANG="C")
    result = subprocess.run(args, capture_output=True, timeout=timeout, env=environment)
    if result.returncode:
        raise OSError("command failed")
    return result.stdout.decode("utf-8", errors="replace")


def network_context(config: dict) -> Context | None:
    interface = config["interface"]
    if not re.fullmatch(r"[A-Za-z0-9_.:-]{1,64}", interface):
        raise ValueError("invalid interface")
    text = command([
        "nmcli", "--terse", "--escape", "yes", "--fields",
        "GENERAL.STATE,GENERAL.CONNECTION,GENERAL.CON-UUID,IP4.ADDRESS,IP4.GATEWAY",
        "device", "show", interface,
    ])
    values: dict[str, list[str]] = {}
    for line in text.splitlines():
        key, separator, value = line.partition(":")
        if separator:
            value = re.sub(r"\\([\\:])", r"\1", value)
            values.setdefault(key.split("[")[0], []).append(value)
    if not values.get("GENERAL.STATE", [""])[0].startswith("100"):
        return None
    uuid = values.get("GENERAL.CON-UUID", [""])[0]
    name = values.get("GENERAL.CONNECTION", [""])[0]
    gateways = values.get("IP4.GATEWAY", [])
    for allowed in config["connections"]:
        allowed_uuid = allowed.get("uuid")
        matches = uuid == allowed_uuid if allowed_uuid else name == allowed.get("name")
        if not matches:
            continue
        for gateway in gateways:
            if gateway not in allowed["gateways"]:
                continue
            for address in values.get("IP4.ADDRESS", []):
                try:
                    parsed = ipaddress.ip_interface(address)
                    if parsed.version == 4 and not parsed.ip.is_link_local:
                        return Context(interface, uuid, name, str(parsed.ip), gateway)
                except ValueError:
                    pass
    return None


class Curl:
    def __init__(self, interface: str):
        self.interface = interface

    def request(self, url: str, form: bytes | None = None) -> Reply:
        parsed = urlsplit(url)
        if parsed.scheme not in ("http", "https") or parsed.username or parsed.password:
            raise ValueError("invalid URL")
        args = [
            "curl", "--noproxy", "*", "--interface", self.interface,
            "--silent", "--show-error", "--connect-timeout", "3", "--max-time", "6",
            "--max-filesize", "131072", "--dump-header", "-", "--url", url,
        ]
        if form is not None:
            args += ["--header", "Expect:", "--header", "Content-Type: application/x-www-form-urlencoded", "--data-binary", "@-"]
        # No redirects, cookies, proxy discovery or credentials in argv/temp files.
        result = subprocess.run(args, input=form, capture_output=True, timeout=8)
        if result.returncode:
            raise OSError("network request failed")
        data = result.stdout
        if len(data) > 131072:
            raise OSError("response exceeded limit")
        while True:
            header, separator, body = data.partition(b"\r\n\r\n")
            if not separator:
                raise OSError("invalid response")
            first = header.splitlines()[0].split()
            status_code = int(first[1])
            if 100 <= status_code < 200:
                data = body
                continue
            location = ""
            for line in header.splitlines()[1:]:
                key, _, value = line.partition(b":")
                if key.lower() == b"location":
                    location = value.strip().decode("latin-1")
            return Reply(status_code, body, location)


def is_online(reply: Reply, expected: str) -> bool:
    if expected == "204":
        return reply.status == 204 and not reply.body.strip()
    return reply.status == 200 and reply.body.strip() == expected.encode("ascii")


def portal_redirect(reply: Reply, request_url: str, portal_url: str) -> bool:
    if not 300 <= reply.status < 400 or not reply.location:
        return False
    target = urlsplit(urljoin(request_url, reply.location))
    trusted = urlsplit(portal_url)
    return (
        not target.username and not target.password
        and (target.scheme, target.hostname, target.port or 80) == (trusted.scheme, trusted.hostname, trusted.port or 80)
    )


def page_text(body: bytes) -> str:
    try:
        return body.decode("utf-8")
    except UnicodeError:
        return body.decode("gb18030", errors="replace")


def login_form(reply: Reply, context: Context, config: dict) -> str | None:
    if reply.status != 200:
        return None
    body = page_text(reply.body)
    if "Dr.COMWebLoginID_0.htm" not in body:
        return None
    if not all(re.search(r"name\s*=\s*['\"]" + field + r"['\"]", body, re.I) for field in ("DDDDD", "upass", "0MKKey")):
        return None
    match = re.search(r"\b(?:v46ip|v4ip)\s*=\s*['\"]\s*([^'\"]+)", body)
    if not match:
        return None
    try:
        observed = ipaddress.ip_address(match.group(1).strip())
    except ValueError:
        return None
    # Behind the lab router, the portal sees its campus-side NAT address.
    if str(observed) == context.address or any(observed in ipaddress.ip_network(cidr) for cidr in config["portal_source_networks"]):
        return str(observed)
    return None


def account_problem(reply: Reply) -> bool:
    body = page_text(reply.body)
    # Match explicit failures, not generic links such as "change password".
    return bool(re.search(
        r"密码错误|密码不正确|账号不存在|账户不存在|账号已停用|账户已停用|账号欠费|账户欠费|"
        r"需要.{0,6}验证码|请输入.{0,6}验证码|incorrect password|invalid password|account disabled",
        body, re.I,
    ))


class Engine:
    def __init__(self, config: dict, state_dir: Path = STATE_DIR, context_provider=network_context, transport=None, credential_loader=None, clock=time.time):
        self.config = config
        self.state_dir = state_dir
        self.context_provider = context_provider
        self.transport = transport or Curl(config["interface"])
        self.clock = clock
        self.level = 0
        self.checks = 0
        self.last_submit = 0.0
        self.credential_loader = credential_loader or self.load_credential
        try:
            self.last_submit = float(json.loads((state_dir / "submission.json").read_text())["last_submit"])
        except (OSError, ValueError, KeyError):
            pass

    def load_credential(self) -> dict:
        credentials_directory = os.environ.get("CREDENTIALS_DIRECTORY")
        path = Path(credentials_directory) / "campus-login" if credentials_directory else CONFIG_DIR / "credential.json"
        value = read_private_json(path)
        if not all(isinstance(value.get(key), str) and value[key] and len(value[key]) <= 512 for key in ("username", "password")):
            raise ValueError("invalid credential")
        return value

    def retry(self, state: str, observed: str = "") -> Outcome:
        seconds = BACKOFF[min(self.level, len(BACKOFF) - 1)]
        self.level = min(self.level + 1, len(BACKOFF) - 1)
        return Outcome(state, seconds, observed)

    def verify_internet(self) -> bool:
        for probe in self.config["probes"]:
            try:
                if is_online(self.transport.request(probe["url"]), probe["expected"]):
                    return True
            except (OSError, ValueError, subprocess.TimeoutExpired):
                continue
        return False

    def check(self, read_only: bool = False) -> Outcome:
        self.checks += 1
        if (self.state_dir / "paused").exists():
            return Outcome("paused")
        context = self.context_provider(self.config)
        if context is None:
            self.level = 0
            return Outcome("waiting_for_allowed_network")
        for probe in self.config["probes"]:
            try:
                reply = self.transport.request(probe["url"])
                if is_online(reply, probe["expected"]):
                    self.level = 0
                    if not read_only:
                        (self.state_dir / "account_attention").unlink(missing_ok=True)
                    return Outcome("online")
                if portal_redirect(reply, probe["url"], self.config["portal_url"]):
                    break
            except (OSError, ValueError, subprocess.TimeoutExpired):
                continue
        if (self.state_dir / "account_attention").exists() and not read_only:
            return Outcome("account_needs_attention")
        try:
            page = self.transport.request(self.config["portal_url"])
        except (OSError, ValueError, subprocess.TimeoutExpired):
            return self.retry("waiting_for_portal")
        observed = login_form(page, context, self.config)
        if observed is None:
            return self.retry("authenticated_but_offline" if b"Dr.COMWebLoginID_1.htm" in page.body else "unrecognized_portal")
        if read_only:
            return Outcome("login_required", observed_ip=observed)
        now = self.clock()
        since = now - self.last_submit
        if self.last_submit and -300 <= since < 60:
            return Outcome("authentication_cooldown", max(1, int(60 - max(since, 0))), observed)
        # An unrelated hotspot, disconnect, or DHCP change invalidates this attempt.
        if self.context_provider(self.config) != context:
            return self.retry("network_changed")
        try:
            credential = self.credential_loader()
            form = urlencode({"DDDDD": credential["username"], "upass": credential["password"], "0MKKey": "123", "v6ip": ""}, encoding="gbk", errors="strict").encode("ascii")
        except (OSError, ValueError, UnicodeError):
            private_json(self.state_dir / "account_attention", {"reason": "credential_unavailable"})
            return Outcome("credential_needs_attention")
        if self.context_provider(self.config) != context:
            return self.retry("network_changed")
        self.last_submit = now
        private_json(self.state_dir / "submission.json", {"last_submit": now})
        try:
            reply = self.transport.request(self.config["portal_url"], form)
        except (OSError, ValueError, subprocess.TimeoutExpired):
            return self.retry("temporary_authentication_failure", observed)
        finally:
            credential = None
            form = None
        if self.verify_internet():
            self.level = 0
            return Outcome("authenticated", 3, observed)
        if account_problem(reply):
            private_json(self.state_dir / "account_attention", {"reason": "explicit_account_error"})
            return Outcome("account_needs_attention")
        return self.retry("temporary_authentication_failure", observed)


def load_config(path: Path) -> dict:
    config = json.loads(path.read_text(encoding="utf-8-sig"))
    if config.get("portal_url") != "http://222.28.211.100/":
        raise ValueError("unapproved portal")
    if not config.get("connections") or not config.get("probes"):
        raise ValueError("configuration incomplete")
    for cidr in config["portal_source_networks"]:
        ipaddress.ip_network(cidr)
    return config


def monitor() -> subprocess.Popen:
    matches = [
        "type='signal',sender='org.freedesktop.NetworkManager',path='/org/freedesktop/NetworkManager',interface='org.freedesktop.DBus.Properties',member='PropertiesChanged',arg0='org.freedesktop.NetworkManager'",
        "type='signal',sender='org.freedesktop.NetworkManager',interface='org.freedesktop.NetworkManager.Device',member='StateChanged'",
        "type='signal',sender='org.freedesktop.login1',interface='org.freedesktop.login1.Manager',member='PrepareForSleep'",
    ]
    return subprocess.Popen(["stdbuf", "-oL", "dbus-monitor", "--system", "--profile", *matches], stdout=subprocess.PIPE, stderr=subprocess.DEVNULL)


def daemon(config: dict) -> int:
    private_directory(STATE_DIR)
    lock = (STATE_DIR / "daemon.lock").open("a")
    try:
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
    except BlockingIOError:
        return 0
    private_json(STATE_DIR / "daemon.json", {"pid": os.getpid()})
    stopped = False
    requested = False

    def stop(_signum, _frame):
        nonlocal stopped
        stopped = True

    def retry(_signum, _frame):
        nonlocal requested
        requested = True

    signal.signal(signal.SIGTERM, stop)
    signal.signal(signal.SIGINT, stop)
    signal.signal(signal.SIGUSR1, retry)
    engine = Engine(config)
    process = monitor()
    assert process.stdout is not None
    selector = selectors.DefaultSelector()
    selector.register(process.stdout, selectors.EVENT_READ, "network")
    read_signal, write_signal = os.pipe2(os.O_NONBLOCK | os.O_CLOEXEC)
    previous_wakeup = signal.set_wakeup_fd(write_signal)
    selector.register(read_signal, selectors.EVENT_READ, "signal")
    deadline: float | None = time.monotonic() + 15
    current_state = "starting"

    def save_state(outcome: Outcome) -> None:
        nonlocal current_state
        if current_state != outcome.state:
            # State labels only: never log credentials, request bodies or server pages.
            print("state=" + outcome.state, flush=True)
            current_state = outcome.state
        private_json(STATE_DIR / "status.json", {
            "state": outcome.state, "checks": engine.checks,
            "next_check_utc": time.time() + max(0, deadline - time.monotonic()) if deadline is not None else None,
            "portal_observed_ip": outcome.observed_ip, "updated_utc": time.time(),
        })

    save_state(Outcome("starting", 15))
    try:
        while not stopped:
            if requested:
                requested = False
                engine.level = 0
                deadline = time.monotonic()
            if deadline is not None and time.monotonic() >= deadline:
                try:
                    outcome = engine.check()
                except (OSError, ValueError, subprocess.TimeoutExpired):
                    outcome = engine.retry("temporary_network_failure")
                deadline = time.monotonic() + outcome.retry if outcome.retry is not None else None
                save_state(outcome)
            # Online: block in select until a real event or an explicit user signal.
            timeout = max(0.0, deadline - time.monotonic()) if deadline is not None else None
            for key, _ in selector.select(timeout):
                chunk = os.read(key.fd, 65536)
                if key.data == "signal":
                    continue
                if not chunk:
                    raise OSError("network event monitor stopped")
                if b"\tsig\t" in chunk or re.search(rb"(?m)^sig\s", chunk):
                    proposed = time.monotonic() + 10
                    deadline = min(deadline, proposed) if deadline is not None else proposed
            if process.poll() is not None:
                raise OSError("network event monitor stopped")
        return 0
    finally:
        signal.set_wakeup_fd(previous_wakeup)
        selector.close()
        os.close(read_signal)
        os.close(write_signal)
        process.terminate()
        try:
            process.wait(timeout=3)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait()
        lock.close()


def notify() -> None:
    try:
        value = json.loads((STATE_DIR / "daemon.json").read_text())
        pid = int(value["pid"])
        cmdline = Path(f"/proc/{pid}/cmdline").read_bytes()
        if b"ccut_autologin.py" in cmdline:
            os.kill(pid, signal.SIGUSR1)
    except (OSError, ValueError, KeyError):
        pass


def main() -> int:
    parser = argparse.ArgumentParser()
    action = parser.add_mutually_exclusive_group(required=True)
    for flag in ("daemon", "check", "once", "status", "pause", "resume"):
        action.add_argument("--" + flag, action="store_true")
    parser.add_argument("--config", type=Path, default=CONFIG_DIR / "config.json")
    args = parser.parse_args()
    if args.status:
        print((STATE_DIR / "status.json").read_text())
        return 0
    if args.pause or args.resume:
        private_directory(STATE_DIR)
        if args.pause:
            private_json(STATE_DIR / "paused", {"paused": True})
        else:
            (STATE_DIR / "paused").unlink(missing_ok=True)
            (STATE_DIR / "account_attention").unlink(missing_ok=True)
        notify()
        return 0
    config = load_config(args.config)
    if args.daemon:
        return daemon(config)
    engine = Engine(config)
    outcome = engine.check(read_only=args.check)
    print(json.dumps(dataclasses.asdict(outcome), ensure_ascii=False))
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except (OSError, ValueError, subprocess.TimeoutExpired) as error:
        print("ccut-autologin failed: " + type(error).__name__, file=sys.stderr)
        raise SystemExit(1)
