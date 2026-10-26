#!/bin/sh
set -eu
exec python3 "$(dirname "$0")/ccut_cli.py" install "$@"
