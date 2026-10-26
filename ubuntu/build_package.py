#!/usr/bin/env python3
"""Build a source-only Linux installer archive from a fixed allowlist."""
import hashlib
from pathlib import Path
import tarfile

ROOT = Path(__file__).resolve().parent
VERSION = "1.0.1"
FILES = ("ccut_autologin.py", "ccut_cli.py", "install.sh", "README.md")


def build():
    output = ROOT / "dist"
    output.mkdir(exist_ok=True)
    package = output / f"CCUT-AutoRecover-Ubuntu-{VERSION}.tar.gz"
    prefix = f"ccut-autorecover-ubuntu-{VERSION}"
    with tarfile.open(package, "w:gz") as archive:
        for name in FILES:
            path = ROOT / name
            if path.is_symlink() or not path.is_file():
                raise RuntimeError("Invalid source file: " + name)
            info = archive.gettarinfo(str(path), arcname=f"{prefix}/{name}")
            info.uid = info.gid = 0
            info.uname = info.gname = ""
            info.mode = 0o755 if name == "install.sh" else 0o644
            with path.open("rb") as stream:
                archive.addfile(info, stream)
    digest = hashlib.sha256(package.read_bytes()).hexdigest()
    package.with_suffix(package.suffix + ".sha256").write_text(f"{digest}  {package.name}\n", encoding="ascii")
    print(package)
    print("SHA256: " + digest)
    return package


if __name__ == "__main__":
    build()
