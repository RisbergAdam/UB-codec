#!/usr/bin/env bash
# run_golomb_rice_test.sh — Run golomb_rice_encoder test directly via Python
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
cd "$SCRIPT_DIR"

export COCOTB_IGNORE_PYTHON_REQUIRES=1

echo "=== Running golomb_rice_encoder test ==="
.venv/bin/python tests/common/test_golomb_rice_encoder.py

echo ""
echo "=== DONE ==="