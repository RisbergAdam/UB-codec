# test_runner.py — Shared Cocotb runner utilities (no Makefile needed)
import os
import sys
from pathlib import Path
from typing import Sequence

import cocotb
from cocotb.clock import Clock
from cocotb.triggers import Timer
from cocotb_tools.runner import get_runner


PROJ_PATH = Path(__file__).resolve().parent
RTL_PATH = PROJ_PATH.parent / "rtl"


def run_test(sources: Sequence[str | Path], hdl_toplevel: str) -> None:
    """Build + run a cocotb test using Icarus Verilog.

    Call from any test file's ``if __name__ == "__main__":`` block.
    The calling script's module name is auto-derived as the test module.
    """
    test_module = _caller_module()
    runner = get_runner("icarus")

    resolved_sources = [
        s if isinstance(s, Path) and s.is_absolute() else _resolve(s)
        for s in sources
    ]

    runner.build(
        verilog_sources=resolved_sources,
        hdl_toplevel=hdl_toplevel,
        timescale=("1ns", "1ps"),
    )
    runner.test(
        hdl_toplevel=hdl_toplevel,
        test_module=test_module,
        timescale=("1ns", "1ps"),
    )


def start_clk(dut, period_ns: int = 10) -> None:
    """Start clock with given period (ns). Must be called from a cocotb test."""
    cocotb.start_soon(Clock(dut.clk, period_ns, unit="ns").start())


async def wait_cycles(cycles: int, period_ns: int = 10) -> None:
    """Wait for ``cycles`` clock cycles."""
    await Timer(cycles * period_ns, unit="ns")


# ── helpers ───────────────────────────────────────────────────────────

def _caller_module() -> str:
    """Derive test module name from the calling script, relative to PROJ_PATH.

    Example: dv/tests/common/test_foo.py → tests.common.test_foo
    """
    frm = sys._getframe(2)
    caller = frm.f_globals.get("__file__")
    if not caller:
        return frm.f_globals.get("__name__", "__unknown__")
    rel = os.path.relpath(caller, PROJ_PATH)
    return rel.replace(".py", "").replace(os.sep, ".")


def _resolve(src: str | Path) -> Path:
    """Resolve a source path: absolute stays, relative → relative to PROJ_PATH."""
    p = Path(src)
    if p.is_absolute():
        return p
    return PROJ_PATH / p
