import contextlib
import io
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import ccut_cli as cli


class FakeSystemd:
    def __init__(self, active=False, enabled=False):
        self.is_active = active
        self.is_enabled = enabled
        self.events = []
        self.fail_verify = False
        self.fail_restart = False
        self.fail_ready = False

    def dependencies(self):
        self.events.append("dependencies")

    def active(self):
        return self.is_active

    def enabled(self):
        return self.is_enabled

    def linger(self):
        return False

    def wifi_interfaces(self):
        return ["wlan0"]

    def service(self, action):
        self.events.append(action)
        if action == "restart" and self.fail_restart:
            self.fail_restart = False
            raise RuntimeError("synthetic restart failure")
        if action in ("start", "restart"):
            self.is_active = True
        elif action == "stop":
            self.is_active = False
        elif action == "enable":
            self.is_enabled = True
        elif action == "disable":
            self.is_enabled = False

    def call(self, *args, **kwargs):
        self.events.append(args)
        if args[2] == "stop":
            self.is_active = False
        elif args[2] == "disable":
            self.is_enabled = False

    def verify(self, unit):
        self.events.append("verify")
        if self.fail_verify:
            raise RuntimeError("synthetic unit verification failure")

    def reload(self):
        self.events.append("reload")

    def wait_ready(self, state_dir):
        self.events.append("ready")
        if self.fail_ready:
            self.fail_ready = False
            raise RuntimeError("synthetic credential setup failure")


class ManagementTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.paths = cli.Paths.for_home(Path(self.temp.name) / "home-test%")
        self.system = FakeSystemd()
        self.manager = cli.Manager(self.paths, self.system)
        self.source = Path(__file__).resolve().parent

    def tearDown(self):
        self.temp.cleanup()

    def install(self):
        return self.manager.install(self.source, "wlan0")

    def credential(self):
        return self.manager.configure("TEST ONLY", "Synthetic-Pass-&% 中文  ")

    def test_offline_install_without_credentials_or_linger(self):
        result = self.install()
        self.assertTrue(result["installed"])
        self.assertTrue(self.system.enabled())
        self.assertFalse(self.system.active())
        self.assertFalse(result["credential_configured"])
        self.assertFalse(result["linger"])
        self.assertEqual(self.paths.launcher.stat().st_mode & 0o777, 0o755)

    def test_auto_detect_single_wifi(self):
        self.manager.install(self.source)
        self.assertEqual(self.manager.config()["interface"], "wlan0")

    def test_multiple_wifi_requires_explicit_choice(self):
        self.system.wifi_interfaces = lambda: ["wlan0", "wlan1"]
        with self.assertRaises(ValueError):
            self.manager.install(self.source)
        self.assertFalse(self.paths.unit.exists())

    def test_configure_starts_enabled_service_and_masks_result(self):
        self.install()
        result = self.credential()
        path = self.paths.config / "credential.json"
        self.assertTrue(self.system.active())
        self.assertNotIn("Synthetic", json.dumps(result))
        self.assertEqual(path.stat().st_mode & 0o777, 0o600)
        self.assertEqual(path.parent.stat().st_mode & 0o777, 0o700)
        self.assertEqual(cli.engine.read_private_json(path)["password"], "Synthetic-Pass-&% 中文  ")
        self.assertIn("reset-failed", self.system.events)

    def test_upgrade_preserves_credentials_config_pause_and_disabled_state(self):
        self.install(); self.credential()
        self.system.service("stop"); self.system.service("disable")
        config = self.manager.config()
        config["custom_option"] = "preserve"
        config["connections"].append({"name": "Lab-Test", "gateways": ["192.168.50.1"]})
        cli.save_json(self.paths.config / "config.json", config)
        self.manager.pause(True)
        files = [self.paths.config / "config.json", self.paths.config / "credential.json", self.paths.state / "paused"]
        before = {path: path.read_bytes() for path in files}
        self.manager.install(self.source)
        self.assertEqual(before, {path: path.read_bytes() for path in files})
        self.assertFalse(self.system.enabled())
        self.assertFalse(self.system.active())

    def test_failed_upgrade_restores_files_and_service_state(self):
        self.install(); self.credential()
        engine = self.paths.library / "ccut_autologin.py"
        engine.write_bytes(b"original-version")
        config = (self.paths.config / "config.json").read_bytes()
        secret = (self.paths.config / "credential.json").read_bytes()
        self.system.fail_verify = True
        with self.assertRaises(RuntimeError):
            self.manager.install(self.source, "eth0")
        self.assertEqual(engine.read_bytes(), b"original-version")
        self.assertEqual((self.paths.config / "config.json").read_bytes(), config)
        self.assertEqual((self.paths.config / "credential.json").read_bytes(), secret)
        self.assertTrue(self.system.active())
        self.assertTrue(self.system.enabled())

    def test_failed_fresh_install_leaves_no_unit_or_credential(self):
        self.system.fail_verify = True
        with self.assertRaises(RuntimeError):
            self.install()
        self.assertFalse(self.paths.unit.exists())
        self.assertFalse((self.paths.config / "credential.json").exists())
        self.assertFalse(self.system.enabled())

    def test_startup_failure_after_start_rolls_back_upgrade(self):
        self.install(); self.credential()
        program = self.paths.library / "ccut_autologin.py"
        program.write_bytes(b"old-engine")
        self.system.fail_ready = True
        with self.assertRaises(RuntimeError):
            self.manager.install(self.source)
        self.assertEqual(program.read_bytes(), b"old-engine")
        self.assertTrue(self.system.active())

    def test_credential_restart_failure_restores_old_password(self):
        self.install(); self.credential()
        path = self.paths.config / "credential.json"
        original = path.read_bytes()
        self.system.fail_restart = True
        with self.assertRaises(RuntimeError):
            self.manager.configure("OTHER TEST", "other-fake-password")
        self.assertEqual(path.read_bytes(), original)
        self.assertTrue(self.system.active())

    def test_credential_change_preserves_pause_and_clears_account_error(self):
        self.install(); self.credential(); self.manager.pause(True)
        cli.save_json(self.paths.state / "account_attention", {"reason": "synthetic"})
        self.credential()
        self.assertTrue((self.paths.state / "paused").exists())
        self.assertFalse((self.paths.state / "account_attention").exists())

    def test_disabled_service_not_started_by_configuration(self):
        self.install(); self.system.service("disable")
        self.credential()
        self.assertFalse(self.system.active())
        self.assertFalse(self.system.enabled())

    def test_add_nat_network_binds_uuid_and_gateway(self):
        self.install()
        identity = "11111111-2222-3333-4444-555555555555"
        self.manager.add_network("Lab-Test", ["192.168.50.1", "192.168.50.1"], identity)
        self.assertEqual(self.manager.config()["connections"][-1],
                         {"name": "Lab-Test", "gateways": ["192.168.50.1"], "uuid": identity})

    def test_invalid_gateway_cannot_change_config(self):
        self.install()
        path = self.paths.config / "config.json"
        original = path.read_bytes()
        with self.assertRaises(ValueError):
            self.manager.add_network("Lab-Test", ["not-an-ip"])
        self.assertEqual(path.read_bytes(), original)

    def test_last_network_cannot_be_removed(self):
        self.install()
        self.manager.remove_network("CCUT-STU5G")
        with self.assertRaises(ValueError):
            self.manager.remove_network("CCUT-5G")
        self.assertEqual(len(self.manager.config()["connections"]), 1)

    def test_config_failure_rolls_back_and_restarts_original(self):
        self.install(); self.credential()
        original = (self.paths.config / "config.json").read_bytes()
        self.system.fail_restart = True
        with self.assertRaises(RuntimeError):
            self.manager.add_network("Lab-Test", ["192.168.50.1"])
        self.assertEqual((self.paths.config / "config.json").read_bytes(), original)
        self.assertTrue(self.system.active())

    def test_uninstall_keeps_credentials_unless_purge_requested(self):
        self.install(); self.credential()
        self.manager.uninstall()
        self.assertFalse(self.paths.unit.exists())
        self.assertFalse(self.paths.launcher.exists())
        self.assertFalse(self.paths.library.exists())
        self.assertTrue((self.paths.config / "credential.json").exists())

    def test_purge_removes_credentials_and_backups(self):
        self.install(); self.credential()
        self.manager.uninstall(purge=True)
        self.assertFalse(self.paths.config.exists())
        self.assertFalse(self.paths.state.exists())

    def test_purge_rejects_symlink_before_stopping_service(self):
        self.install(); self.credential()
        outside = Path(self.temp.name) / "keep.txt"
        outside.write_text("keep")
        (self.paths.state / "link").symlink_to(outside)
        with self.assertRaises(ValueError):
            self.manager.uninstall(purge=True)
        self.assertEqual(outside.read_text(), "keep")
        self.assertTrue(self.system.active())

    def test_atomic_password_file_tightens_existing_permissions(self):
        self.install(); self.credential()
        path = self.paths.config / "credential.json"
        path.chmod(0o644)
        self.credential()
        self.assertEqual(path.stat().st_mode & 0o777, 0o600)

    def test_unit_escapes_paths_and_never_contains_credentials(self):
        unit = cli.unit_text(self.paths)
        self.assertIn('home-test%%', unit)
        self.assertIn('LoadCredential=', unit)
        self.assertIn('LoadCredential=campus-login:/', unit)
        self.assertNotIn('LoadCredential="', unit)
        self.assertNotIn('Synthetic-Pass', unit)
        self.assertIn('NoNewPrivileges=yes', unit)

    def test_unsupported_credential_path_rejected_before_installation(self):
        paths = cli.Paths.for_home(Path(self.temp.name) / "home with spaces")
        manager = cli.Manager(paths, self.system)
        with self.assertRaises(ValueError):
            manager.install(self.source, "wlan0")
        self.assertFalse(paths.unit.exists())
        self.assertNotIn("stop", self.system.events)

    def test_status_does_not_load_credentials(self):
        self.install(); self.credential()
        with patch.object(cli.engine, "read_private_json", side_effect=AssertionError("no secret read")):
            result = self.manager.status()
        self.assertTrue(result["credential_configured"])
        self.assertNotIn("username", result)

    def test_password_command_line_argument_is_not_supported(self):
        with contextlib.redirect_stderr(io.StringIO()), self.assertRaises(SystemExit):
            cli.parser().parse_args(["configure", "--password", "SYNTHETIC"])

    def test_noninteractive_password_input_is_rejected(self):
        with patch.object(cli.sys.stdin, "isatty", return_value=False), self.assertRaises(ValueError):
            cli.prompt_credentials(self.paths)

    def test_prompt_mismatch_does_not_save_a_password(self):
        with patch.object(cli.sys.stdin, "isatty", return_value=True), \
             patch.object(cli.getpass, "getpass", side_effect=["fake-a", "fake-b"]), \
             self.assertRaises(ValueError):
            cli.prompt_credentials(self.paths, "TEST")
        self.assertFalse((self.paths.config / "credential.json").exists())


if __name__ == "__main__":
    unittest.main(verbosity=2)
