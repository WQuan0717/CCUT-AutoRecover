#!/usr/bin/env python3
"""User-scoped, headless CCUT installation and configuration. Python 3.10+."""
from __future__ import annotations

import argparse
import dataclasses
import getpass
import ipaddress
import json
import os
from pathlib import Path
import re
import shlex
import shutil
import subprocess
import sys
import tempfile
import time
import uuid
import warnings

# -I intentionally excludes the script directory; only import our adjacent code.
sys.path.insert(0, str(Path(__file__).resolve().parent))
import ccut_autologin as engine

VERSION = "1.0.1"
UNIT = "ccut-autologin.service"
PORTAL = "http://222.28.211.100/"


@dataclasses.dataclass(frozen=True)
class Paths:
    home: Path
    config: Path
    state: Path
    library: Path
    unit: Path
    launcher: Path

    @classmethod
    def for_home(cls, home: Path):
        home = home.absolute()
        return cls(home, home / ".config/ccut-autologin", home / ".local/state/ccut-autologin",
                   home / ".local/lib/ccut-autologin", home / ".config/systemd/user" / UNIT,
                   home / ".local/bin/ccut-autologin")

    @classmethod
    def current(cls):
        paths = cls.for_home(Path.home())
        config = Path(os.environ.get("XDG_CONFIG_HOME", paths.home / ".config")).absolute()
        state = Path(os.environ.get("XDG_STATE_HOME", paths.home / ".local/state")).absolute()
        return dataclasses.replace(paths, config=config / "ccut-autologin",
                                   state=state / "ccut-autologin", unit=config / "systemd/user" / UNIT)


class Systemd:
    """All service and dependency operations pass through this injectable boundary."""
    def call(self, *args, check=True):
        result = subprocess.run(args, capture_output=True, text=True, timeout=25,
                                env=dict(os.environ, LC_ALL="C"))
        if check and result.returncode:
            raise RuntimeError("命令失败：" + shlex.join(args))
        return result

    def active(self):
        return self.call("systemctl", "--user", "is-active", "--quiet", UNIT, check=False).returncode == 0

    def enabled(self):
        return self.call("systemctl", "--user", "is-enabled", "--quiet", UNIT, check=False).returncode == 0

    def service(self, action):
        return self.call("systemctl", "--user", action, UNIT)

    def reload(self):
        self.call("systemctl", "--user", "daemon-reload")

    def verify(self, unit):
        self.call("systemd-analyze", "--user", "verify", str(unit))

    def dependencies(self):
        names = ("python3", "curl", "nmcli", "dbus-monitor", "stdbuf", "systemctl", "systemd-analyze")
        missing = [name for name in names if not shutil.which(name)]
        if missing:
            raise ValueError("缺少依赖，请先安装：" + ", ".join(missing))
        self.call("systemctl", "--user", "show-environment")

    def wifi_interfaces(self):
        output = self.call("nmcli", "--terse", "--escape", "yes", "--fields", "DEVICE,TYPE", "device", "status").stdout
        return [row.rsplit(":", 1)[0].replace(r"\:", ":").replace(r"\\", "\\")
                for row in output.splitlines() if row.endswith(":wifi")]

    def linger(self):
        result = self.call("loginctl", "show-user", str(os.getuid()), "-p", "Linger", "--value", check=False)
        return result.returncode == 0 and result.stdout.strip() == "yes"

    def wait_ready(self, state_dir):
        deadline = time.monotonic() + 8
        while time.monotonic() < deadline:
            result = self.call("systemctl", "--user", "show", UNIT, "-p", "MainPID", "--value", check=False)
            try:
                pid = int(result.stdout.strip())
                observed = json.loads((state_dir / "daemon.json").read_text())["pid"]
                if pid > 0 and pid == observed and self.active():
                    return
            except (OSError, ValueError, KeyError):
                pass
            time.sleep(0.25)
        raise RuntimeError("认证服务未能完成启动；请使用 logs 查看原因。")


def atomic_bytes(path: Path, data: bytes, mode=0o600):
    path.parent.mkdir(parents=True, exist_ok=True)
    fd, name = tempfile.mkstemp(prefix="." + path.name + ".", dir=path.parent)
    try:
        with os.fdopen(fd, "wb") as stream:
            os.fchmod(stream.fileno(), mode)
            stream.write(data)
            stream.flush()
            os.fsync(stream.fileno())
        os.replace(name, path)
    finally:
        Path(name).unlink(missing_ok=True)


def save_json(path, value):
    engine.private_directory(path.parent)
    atomic_bytes(path, (json.dumps(value, ensure_ascii=False, indent=2) + "\n").encode())


def interface_name(value):
    if not re.fullmatch(r"[A-Za-z0-9_.:-]{1,64}", value):
        raise ValueError("网卡名称无效；可运行 interfaces 查看可用网卡。")
    return value


def defaults(interface):
    return {"interface": interface_name(interface), "portal_url": PORTAL,
            "portal_source_networks": ["10.0.0.0/8"],
            "connections": [{"name": name, "gateways": ["10.73.127.254", "10.243.255.254"]}
                            for name in ("CCUT-5G", "CCUT-STU5G")],
            "probes": [{"url": "http://www.msftconnecttest.com/connecttest.txt", "expected": "Microsoft Connect Test"},
                       {"url": "https://cp.cloudflare.com/generate_204", "expected": "204"}]}


def validate_config(config):
    interface_name(config["interface"])
    if config.get("portal_url") != PORTAL or not config.get("probes") or not config.get("connections"):
        raise ValueError("配置不完整或认证地址不正确。")
    for item in config["connections"]:
        if not isinstance(item.get("name"), str) or not item["name"].strip() or not item.get("gateways"):
            raise ValueError("允许的网络必须有名称和网关。")
        for gateway in item["gateways"]:
            if ipaddress.ip_address(gateway).version != 4:
                raise ValueError("请填写 IPv4 网关。")
    for cidr in config["portal_source_networks"]:
        ipaddress.ip_network(cidr)


def unit_quote(value):
    value = str(value)
    if any(character in value for character in "\n\r\0"):
        raise ValueError("安装路径不能包含换行或空字符。")
    return '"' + value.replace("\\", "\\\\").replace('"', r'\"').replace("%", "%%") + '"'


def unit_text(paths):
    credential_path = str(paths.config / "credential.json")
    # LoadCredential is not a shell-like quoted assignment. Some systemd
    # versions also cannot serialize credential sources containing spaces.
    if any(char.isspace() or char in '\\"' for char in credential_path):
        raise ValueError("凭据目录路径不能包含空白、引号或反斜线；请使用普通的用户配置目录。")
    return f'''[Unit]
Description=CCUT headless campus portal recovery
StartLimitIntervalSec=300
StartLimitBurst=5

[Service]
Type=simple
ExecStart=/usr/bin/python3 -I {unit_quote(paths.library / 'ccut_autologin.py')} --daemon --config {unit_quote(paths.config / 'config.json')}
Environment={unit_quote('XDG_CONFIG_HOME=' + str(paths.config.parent))}
Environment={unit_quote('XDG_STATE_HOME=' + str(paths.state.parent))}
Environment=PYTHONUNBUFFERED=1
LoadCredential=campus-login:{credential_path.replace('%', '%%')}
Restart=on-failure
RestartSec=15
TimeoutStopSec=10
KillMode=control-group
UMask=0077
NoNewPrivileges=yes
MemoryMax=96M

[Install]
WantedBy=default.target
'''


def snapshot(paths):
    result = {}
    for path in paths:
        if path.is_symlink():
            raise ValueError("目标文件是符号链接，请先人工检查：" + str(path))
        result[path] = (path.read_bytes(), path.stat().st_mode & 0o777) if path.exists() else None
    return result


def restore(saved):
    for path, value in saved.items():
        if value is None:
            path.unlink(missing_ok=True)
        else:
            atomic_bytes(path, *value)


class Manager:
    def __init__(self, paths=None, system=None):
        self.paths = paths or Paths.current()
        self.system = system or Systemd()

    def config(self):
        config = json.loads((self.paths.config / "config.json").read_text(encoding="utf-8-sig"))
        validate_config(config)
        return config

    def restore_service(self, enabled, active):
        self.system.reload()
        if self.paths.unit.exists():
            self.system.service("enable" if enabled else "disable")
            self.system.service("start" if active else "stop")
        else:
            self.system.call("systemctl", "--user", "disable", UNIT, check=False)

    def install(self, source, interface=None):
        self.system.dependencies()
        p = self.paths
        config_path = p.config / "config.json"
        fresh = not p.unit.exists()
        active, enabled = self.system.active(), self.system.enabled()
        if config_path.exists():
            config = self.config()
            if interface:
                config["interface"] = interface_name(interface)
        else:
            if not interface:
                choices = self.system.wifi_interfaces()
                if len(choices) != 1:
                    raise ValueError("请用 install --interface 网卡名 指定网卡（先运行 interfaces 查看）。")
                interface = choices[0]
            config = defaults(interface)
        validate_config(config)
        payload = {p.library / name: (source / name).read_bytes()
                   for name in ("ccut_autologin.py", "ccut_cli.py")}
        payload[p.unit] = unit_text(p).encode()
        command = str(p.library / "ccut_cli.py")
        payload[p.launcher] = ("#!/usr/bin/python3\nimport os, sys\nos.execv('/usr/bin/python3', "
                               + repr(["/usr/bin/python3", "-I", command]) + " + sys.argv[1:])\n").encode()
        saved = snapshot([*payload, config_path])
        for folder in (p.library, p.config, p.state):
            engine.private_directory(folder)
        backup = p.state / "backups" / uuid.uuid4().hex
        engine.private_directory(backup)
        for number, (path, value) in enumerate(saved.items()):
            if value is not None:
                atomic_bytes(backup / (str(number) + "-" + path.name), value[0])
        try:
            if active:
                self.system.service("stop")
            for path, content in payload.items():
                atomic_bytes(path, content, 0o755 if path == p.launcher else 0o600)
            if saved[config_path] is None or interface:
                save_json(config_path, config)
            self.system.verify(p.unit)
            self.system.reload()
            if fresh:
                self.system.service("enable")
            if active or (fresh and (p.config / "credential.json").exists()):
                self.system.service("start")
                self.system.wait_ready(p.state)
        except Exception:
            self.system.call("systemctl", "--user", "stop", UNIT, check=False)
            restore(saved)
            self.restore_service(enabled, active)
            raise
        return {"installed": True, "version": VERSION, "command": str(p.launcher),
                "credential_configured": (p.config / "credential.json").exists(),
                "active": self.system.active(), "enabled": self.system.enabled(),
                "linger": self.system.linger(), "backup": str(backup)}

    def configure(self, username, password):
        self.config()
        for value in (username, password):
            if not isinstance(value, str) or not value or len(value) > 512:
                raise ValueError("账号和密码不能为空或超过 512 个字符。")
        # Match the campus form encoding before saving an unusable credential.
        username.encode("gbk"); password.encode("gbk")
        path = self.paths.config / "credential.json"
        saved = snapshot([path])
        active, enabled = self.system.active(), self.system.enabled()
        try:
            save_json(path, {"username": username, "password": password})
            if active or (enabled and self.paths.unit.exists()):
                self.system.service("reset-failed")
                self.system.service("restart")
                self.system.wait_ready(self.paths.state)
        except Exception:
            restore(saved)
            if active:
                self.system.service("restart")
                self.system.wait_ready(self.paths.state)
            raise
        (self.paths.state / "account_attention").unlink(missing_ok=True)
        return {"saved": True, "password": "未显示", "active": self.system.active()}

    def update_config(self, config):
        validate_config(config)
        path = self.paths.config / "config.json"
        saved = snapshot([path])
        active = self.system.active()
        try:
            save_json(path, config)
            if active:
                self.system.service("restart")
        except Exception:
            restore(saved)
            if active:
                self.system.service("restart")
            raise

    def add_network(self, name, gateways, connection_uuid=None):
        if not name.strip():
            raise ValueError("网络名称不能为空。")
        item = {"name": name, "gateways": list(dict.fromkeys(gateways))}
        if connection_uuid:
            item["uuid"] = str(uuid.UUID(connection_uuid))
        config = self.config()
        # Named profiles are explicit allowlist entries, not scanned discoveries.
        config["connections"] = [row for row in config["connections"] if row["name"] != name] + [item]
        self.update_config(config)

    def remove_network(self, name):
        config = self.config()
        matching = [row for row in config["connections"] if row["name"] == name]
        if not matching:
            raise ValueError("名单中没有这个网络。")
        config["connections"] = [row for row in config["connections"] if row["name"] != name]
        self.update_config(config)

    def status(self):
        value = {"version": VERSION, "active": self.system.active(), "enabled": self.system.enabled(),
                 "linger": self.system.linger(), "paused": (self.paths.state / "paused").exists(),
                 "credential_configured": (self.paths.config / "credential.json").exists()}
        path = self.paths.state / "status.json"
        if path.exists():
            value["last_check"] = json.loads(path.read_text())
        return value

    def pause(self, paused):
        engine.private_directory(self.paths.state)
        if paused:
            save_json(self.paths.state / "paused", {"paused": True})
        else:
            (self.paths.state / "paused").unlink(missing_ok=True)
            (self.paths.state / "account_attention").unlink(missing_ok=True)
        if self.system.active():
            self.system.call("systemctl", "--user", "kill", "--kill-who=main", "--signal=SIGUSR1", UNIT)

    def uninstall(self, purge=False):
        p = self.paths
        # Validate all dedicated directories before deleting anything.
        directories = [p.library] + ([p.config, p.state] if purge else [])
        for folder in directories:
            if folder.name != "ccut-autologin" or folder.is_symlink():
                raise ValueError("拒绝删除非专用目录或符号链接：" + str(folder))
            if folder.exists() and any(item.is_symlink() for item in folder.rglob("*")):
                raise ValueError("目录中包含符号链接，请先人工检查。")
        if p.unit.exists():
            self.system.service("stop")
            self.system.service("disable")
        p.unit.unlink(missing_ok=True)
        p.launcher.unlink(missing_ok=True)
        for folder in directories:
            if folder.exists():
                shutil.rmtree(folder)
        self.system.reload()
        return {"uninstalled": True, "credentials_removed": purge}


def prompt_credentials(paths, username=None):
    if not sys.stdin.isatty():
        raise ValueError("configure 需要交互式终端；通过 SSH 登录后执行，不接受命令参数或管道中的密码。")
    previous = ""
    file = paths.config / "credential.json"
    if file.exists():
        previous = engine.read_private_json(file).get("username", "")
    if username is None:
        username = input("学号/校园网账号" + (f" [{previous}]" if previous else "") + "：").strip() or previous
    with warnings.catch_warnings():
        warnings.simplefilter("error", getpass.GetPassWarning)
        password = getpass.getpass("校园网密码（输入不回显）：")
        confirm = getpass.getpass("再次输入密码：")
    if password != confirm:
        raise ValueError("两次密码不一致，未保存。")
    return username.strip(), password


def parser():
    result = argparse.ArgumentParser(description="CCUT Ubuntu 无桌面校园网认证管理")
    result.add_argument("--version", action="version", version=VERSION)
    commands = result.add_subparsers(dest="command", required=True)
    install = commands.add_parser("install", help="安装或升级，保留已有账号配置")
    install.add_argument("--interface", help="物理网卡，例如 wlan0 或 enp3s0")
    configure = commands.add_parser("configure", help="交互式设置账号密码，不回显密码")
    configure.add_argument("--username", help="校园网账号；密码仍通过交互输入")
    interface = commands.add_parser("interface", help="查看或修改绑定网卡")
    interface.add_argument("name", nargs="?")
    networks = commands.add_parser("networks", help="管理允许认证的 NetworkManager 连接名单")
    operations = networks.add_subparsers(dest="operation", required=True)
    operations.add_parser("list")
    add = operations.add_parser("add")
    add.add_argument("--name", required=True)
    add.add_argument("--gateway", action="append", required=True)
    add.add_argument("--uuid", help="可选：限定 NetworkManager 的连接 UUID")
    remove = operations.add_parser("remove")
    remove.add_argument("--name", required=True)
    for name in ("interfaces", "status", "check", "pause", "resume", "start", "stop", "enable", "disable"):
        commands.add_parser(name)
    logs = commands.add_parser("logs")
    logs.add_argument("--lines", type=int, default=30)
    uninstall = commands.add_parser("uninstall")
    uninstall.add_argument("--purge", action="store_true", help="同时删除账号密码、配置、状态和备份")
    uninstall.add_argument("--yes", action="store_true", help="跳过交互确认")
    return result


def main(argv=None):
    args = parser().parse_args(argv)
    if os.getuid() == 0:
        raise ValueError("请使用普通用户执行，不要使用 sudo。")
    manager = Manager()
    output = None
    if args.command == "install":
        output = manager.install(Path(__file__).resolve().parent, args.interface)
        if not output["credential_configured"]:
            print("安装完成；请接着执行 " + output["command"] + " configure 设置账号密码。", file=sys.stderr)
        if not output["linger"]:
            print("当前未开启 linger：服务在登录后启动。若需要无人登录开机运行，请由管理员执行 sudo loginctl enable-linger 用户名。", file=sys.stderr)
    elif args.command == "configure":
        username, password = prompt_credentials(manager.paths, args.username)
        try:
            output = manager.configure(username, password)
        finally:
            password = None
    elif args.command == "interface":
        config = manager.config()
        if args.name:
            config["interface"] = interface_name(args.name)
            manager.update_config(config)
        output = {"interface": config["interface"]}
    elif args.command == "networks":
        if args.operation == "add":
            manager.add_network(args.name, args.gateway, args.uuid)
        elif args.operation == "remove":
            manager.remove_network(args.name)
        output = manager.config()["connections"]
    elif args.command == "interfaces":
        print(manager.system.call("nmcli", "--fields", "DEVICE,TYPE,STATE", "device", "status").stdout, end="")
    elif args.command == "status":
        output = manager.status()
    elif args.command in ("pause", "resume"):
        manager.pause(args.command == "pause")
        output = {"paused": args.command == "pause"}
    elif args.command == "check":
        config = manager.config()
        # Explicitly read-only: never load or submit saved credentials.
        outcome = engine.Engine(config, state_dir=manager.paths.state).check(read_only=True)
        output = dataclasses.asdict(outcome)
    elif args.command in ("start", "stop", "enable", "disable"):
        if args.command == "start" and not (manager.paths.config / "credential.json").exists():
            raise ValueError("请先执行 configure 设置账号密码。")
        if args.command == "start":
            manager.system.service("reset-failed")
        manager.system.service(args.command)
        if args.command == "start":
            manager.system.wait_ready(manager.paths.state)
        output = manager.status()
    elif args.command == "logs":
        if not 1 <= args.lines <= 1000:
            raise ValueError("日志行数需为 1–1000。")
        print(manager.system.call("journalctl", "--user", "-u", UNIT, "-n", str(args.lines), "--no-pager").stdout, end="")
    elif args.command == "uninstall":
        if not args.yes:
            if not sys.stdin.isatty() or input("卸载" + ("并删除账号密码及配置" if args.purge else "（保留账号配置）") + "？输入 yes：") != "yes":
                print("已取消。")
                return 0
        output = manager.uninstall(args.purge)
    if output is not None:
        print(json.dumps(output, ensure_ascii=False, indent=2))
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except (OSError, ValueError, KeyError, RuntimeError, subprocess.TimeoutExpired, getpass.GetPassWarning) as error:
        # Raw server output and credential dictionaries must never reach the terminal.
        message = str(error) if isinstance(error, (ValueError, RuntimeError)) and not isinstance(error, UnicodeError) else type(error).__name__
        print("操作未完成：" + message, file=sys.stderr)
        raise SystemExit(1)
