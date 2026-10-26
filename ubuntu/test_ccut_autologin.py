import json
import os
from pathlib import Path
import subprocess
import tempfile
import threading
import unittest
from http.server import BaseHTTPRequestHandler, HTTPServer
from unittest.mock import patch

import ccut_autologin as c


PORTAL = "http://222.28.211.100/"
PROBE = "http://www.msftconnecttest.com/connecttest.txt"
CONTEXT = c.Context("wlan0", "lab-uuid", "实验室", "192.168.50.20", "192.168.50.1")
LOGIN = b'''<!--Dr.COMWebLoginID_0.htm--><input name="DDDDD"><input name="upass"><input name="0MKKey" value="123"><script>v46ip='10.73.88.22 ';</script>'''
CONFIG = {
    "interface": "wlan0", "portal_url": PORTAL,
    "connections": [{"uuid": "lab-uuid", "name": "实验室", "gateways": ["192.168.50.1"]}],
    "portal_source_networks": ["10.0.0.0/8"],
    "probes": [{"url": PROBE, "expected": "Microsoft Connect Test"}],
}


class FakeNetwork:
    def __init__(self, page=None, after_post=None, post_error=False, explicit_error=False):
        self.page = page or c.Reply(200, LOGIN)
        self.after_post = after_post
        self.post_error = post_error
        self.explicit_error = explicit_error
        self.posts = []
        self.calls = []

    def request(self, url, form=None):
        self.calls.append((url, form is not None))
        if form is not None:
            self.posts.append((url, form))
            if self.post_error:
                raise OSError("temporary")
            return c.Reply(200, "密码错误".encode("gbk")) if self.explicit_error else c.Reply(200, b"submitted")
        if url == PORTAL:
            return self.page
        if self.posts and self.after_post:
            return self.after_post
        return c.Reply(302, location=PORTAL)


class EngineTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.path = Path(self.temporary.name)
        self.loads = 0
        self.now = 10000.0

    def tearDown(self):
        self.temporary.cleanup()

    def credential(self):
        self.loads += 1
        return {"username": "TEST ONLY", "password": "a&+% 中文"}

    def engine(self, network, provider=None):
        return c.Engine(CONFIG, self.path, provider or (lambda _: CONTEXT), network, self.credential, lambda: self.now)

    def test_nat_form_accepts_router_campus_address(self):
        self.assertEqual(c.login_form(c.Reply(200, LOGIN), CONTEXT, CONFIG), "10.73.88.22")

    def test_direct_campus_form_accepts_own_source(self):
        direct = c.Context("wlan0", "uuid", "CCUT-5G", "10.73.88.22", "10.73.127.254")
        self.assertEqual(c.login_form(c.Reply(200, LOGIN), direct, CONFIG), direct.address)

    def test_router_portal_legacy_ip_variable_and_actual_wan_range(self):
        page = LOGIN.replace(b"v46ip", b"v4ip").replace(b"10.73.88.22", b"10.87.50.20")
        self.assertEqual(c.login_form(c.Reply(200, page), CONTEXT, CONFIG), "10.87.50.20")

    def test_utf8_account_error_is_also_recognized(self):
        self.assertTrue(c.account_problem(c.Reply(200, "密码错误".encode("utf-8"))))

    def test_public_or_phone_source_rejected(self):
        for address in (b"8.8.8.8", b"192.168.137.1", b"not-an-ip"):
            page = LOGIN.replace(b"10.73.88.22", address)
            self.assertIsNone(c.login_form(c.Reply(200, page), CONTEXT, CONFIG))

    def test_incomplete_or_logged_in_page_rejected(self):
        for page in (b"<input name='upass'>", LOGIN.replace(b"_0.htm", b"_1.htm"), LOGIN.replace(b"v46ip", b"other")):
            self.assertIsNone(c.login_form(c.Reply(200, page), CONTEXT, CONFIG))

    def test_trusted_redirect_only(self):
        self.assertTrue(c.portal_redirect(c.Reply(302, location=PORTAL), PROBE, PORTAL))
        for url in ("http://222.28.211.100.evil.example/", "http://222.28.211.100:8080/", "http://user@222.28.211.100/"):
            self.assertFalse(c.portal_redirect(c.Reply(302, location=url), PROBE, PORTAL))

    def test_online_idles_without_loading_password(self):
        network = FakeNetwork()
        network.request = lambda *args: c.Reply(200, b"Microsoft Connect Test")
        outcome = self.engine(network).check()
        self.assertEqual((outcome.state, outcome.retry, self.loads), ("online", None, 0))

    def test_different_network_never_sends_request_or_reads_password(self):
        network = FakeNetwork()
        outcome = self.engine(network, lambda _: None).check()
        self.assertEqual(outcome.state, "waiting_for_allowed_network")
        self.assertEqual((network.calls, self.loads), ([], 0))

    def test_explicit_pause_makes_no_network_request(self):
        (self.path / "paused").touch()
        network = FakeNetwork()
        self.assertEqual(self.engine(network).check().state, "paused")
        self.assertFalse(network.calls)

    def test_read_only_does_not_load_or_post_password(self):
        network = FakeNetwork()
        self.assertEqual(self.engine(network).check(read_only=True).state, "login_required")
        self.assertEqual((len(network.posts), self.loads), (0, 0))

    def test_nat_login_submits_exact_encoded_form_and_verifies(self):
        network = FakeNetwork(after_post=c.Reply(200, b"Microsoft Connect Test"))
        outcome = self.engine(network).check()
        self.assertEqual(outcome.state, "authenticated")
        self.assertEqual(network.posts, [(PORTAL, b"DDDDD=TEST+ONLY&upass=a%26%2B%25+%D6%D0%CE%C4&0MKKey=123&v6ip=")])

    def test_network_change_before_submit_cancels(self):
        values = iter((CONTEXT, None))
        network = FakeNetwork()
        outcome = self.engine(network, lambda _: next(values)).check()
        self.assertEqual(outcome.state, "network_changed")
        self.assertEqual((network.posts, self.loads), ([], 0))

    def test_change_while_loading_credential_cancels(self):
        values = iter((CONTEXT, CONTEXT, None))
        network = FakeNetwork()
        self.assertEqual(self.engine(network, lambda _: next(values)).check().state, "network_changed")
        self.assertFalse(network.posts)

    def test_failures_continue_beyond_three(self):
        network = FakeNetwork(post_error=True)
        engine = self.engine(network)
        outcomes = []
        for _ in range(8):
            outcomes.append(engine.check())
            self.now += 301
        self.assertEqual([x.retry for x in outcomes], [30, 60, 120, 300, 300, 300, 300, 300])
        self.assertEqual(len(network.posts), 8)
        self.assertFalse((self.path / "account_attention").exists())

    def test_submission_cooldown_persists_across_restart(self):
        network = FakeNetwork(post_error=True)
        self.engine(network).check()
        self.now += 5
        outcome = self.engine(network).check()
        self.assertEqual(outcome.state, "authentication_cooldown")
        self.assertEqual(len(network.posts), 1)

    def test_explicit_password_error_pauses_submissions(self):
        network = FakeNetwork(explicit_error=True)
        engine = self.engine(network)
        self.assertEqual(engine.check().state, "account_needs_attention")
        self.now += 1000
        self.assertEqual(engine.check().retry, None)
        self.assertEqual(len(network.posts), 1)

    def test_already_authenticated_outage_never_posts_again(self):
        network = FakeNetwork(page=c.Reply(200, b"Dr.COMWebLoginID_1.htm"))
        self.assertEqual(self.engine(network).check().state, "authenticated_but_offline")
        self.assertEqual((network.posts, self.loads), ([], 0))

    def test_generic_change_password_link_is_not_error(self):
        self.assertFalse(c.account_problem(c.Reply(200, "修改密码 / Change password".encode("gbk"))))

    def test_private_credential_permissions_enforced(self):
        path = self.path / "credential.json"
        c.private_json(path, {"username": "TEST ONLY", "password": "fake"})
        self.assertEqual(path.stat().st_mode & 0o777, 0o600)
        self.assertEqual(c.read_private_json(path)["password"], "fake")
        path.chmod(0o644)
        with self.assertRaises(PermissionError):
            c.read_private_json(path)

    def test_nm_uuid_and_gateway_both_required(self):
        output = "GENERAL.STATE:100 (connected)\nGENERAL.CONNECTION:实验室\nGENERAL.CON-UUID:lab-uuid\nIP4.ADDRESS[1]:192.168.50.20/24\nIP4.GATEWAY:192.168.50.1\n"
        with patch.object(c, "command", return_value=output):
            self.assertEqual(c.network_context(CONFIG), CONTEXT)
        for replacement in (output.replace("lab-uuid", "hotspot-uuid"), output.replace("192.168.50.1\n", "192.168.1.1\n"), output.replace("100 (connected)", "30 (disconnected)")):
            with patch.object(c, "command", return_value=replacement):
                self.assertIsNone(c.network_context(CONFIG))


class HttpIntegrationTests(unittest.TestCase):
    def test_real_get_post_and_no_redirect_following(self):
        calls = []

        class Handler(BaseHTTPRequestHandler):
            protocol_version = "HTTP/1.1"

            def do_GET(self):
                calls.append(("GET", self.client_address[0], b""))
                self.send_response(302)
                self.send_header("Location", "http://127.0.0.1:1/not-followed")
                self.send_header("Content-Length", "0")
                self.end_headers()

            def do_POST(self):
                data = self.rfile.read(int(self.headers["Content-Length"]))
                calls.append(("POST", self.client_address[0], data))
                self.send_response(200)
                self.send_header("Content-Length", "2")
                self.end_headers()
                self.wfile.write(b"OK")

            def log_message(self, *args):
                pass

        server = HTTPServer(("127.0.0.1", 0), Handler)
        thread = threading.Thread(target=server.serve_forever, daemon=True)
        thread.start()
        try:
            url = f"http://127.0.0.1:{server.server_port}/"
            client = c.Curl("lo")
            self.assertEqual(client.request(url).status, 302)
            self.assertEqual(client.request(url, b"fake=encoded%26value").body, b"OK")
            self.assertEqual(calls, [("GET", "127.0.0.1", b""), ("POST", "127.0.0.1", b"fake=encoded%26value")])
        finally:
            server.shutdown()
            server.server_close()
            thread.join(timeout=2)


if __name__ == "__main__":
    unittest.main(verbosity=2)
