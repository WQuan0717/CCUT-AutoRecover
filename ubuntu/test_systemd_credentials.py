"""Opt-in credential-loading regression using an isolated, ephemeral user unit."""
import os
from pathlib import Path
import subprocess
import tempfile
import unittest
import uuid

import ccut_cli as cli


@unittest.skipUnless(os.environ.get("CCUT_SYSTEMD_TEST") == "1", "set CCUT_SYSTEMD_TEST=1 for isolated systemd test")
class CredentialUnitTest(unittest.TestCase):
    def test_real_credential_loading_with_percent_in_path(self):
        runtime = Path(os.environ["XDG_RUNTIME_DIR"]) / "systemd/user"
        runtime.mkdir(parents=True, exist_ok=True)
        name = "ccut-credential-test-" + uuid.uuid4().hex + ".service"
        unit_path = runtime / name
        def run(*args, check=True):
            return subprocess.run(["systemctl", "--user", *args], capture_output=True, text=True, timeout=20, check=check)
        with tempfile.TemporaryDirectory(prefix="ccut-credential-check-") as temporary:
            paths = cli.Paths.for_home(Path(temporary) / "home-test%")
            cli.save_json(paths.config / "credential.json", {"synthetic": "fixture-only"})
            cli.engine.private_directory(paths.state)
            program = Path(temporary) / "verify.py"
            marker = paths.state / "verified"
            program.write_text("import os,json,pathlib\n"
                               "value=json.loads((pathlib.Path(os.environ['CREDENTIALS_DIRECTORY'])/'campus-login').read_text())\n"
                               "assert value=={'synthetic':'fixture-only'}\n"
                               + "pathlib.Path(" + repr(str(marker)) + ").write_text('ok')\n")
            lines = cli.unit_text(paths).splitlines()
            lines = ["ExecStart=/usr/bin/python3 -I " + cli.unit_quote(program) if row.startswith("ExecStart=") else
                     "Type=oneshot" if row == "Type=simple" else
                     "Restart=no" if row.startswith("Restart=") else row for row in lines]
            try:
                unit_path.write_text("\n".join(lines) + "\n")
                run("daemon-reload")
                run("start", name)
                self.assertEqual(marker.read_text(), "ok")
            finally:
                run("stop", name, check=False)
                run("reset-failed", name, check=False)
                unit_path.unlink(missing_ok=True)
                run("daemon-reload")


if __name__ == "__main__":
    unittest.main(verbosity=2)
