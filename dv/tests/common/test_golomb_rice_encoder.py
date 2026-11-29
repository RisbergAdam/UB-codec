# test_golomb_rice_encoder.py — Cocotb test for golomb_rice_encoder
from test_runner import run_test, start_clk
from cocotb.triggers import RisingEdge, ClockCycles
import cocotb
import random
import sys
from pathlib import Path

# Allow direct execution: python tests/common/test_golomb_rice_encoder.py
sys.path.insert(0, str(Path(__file__).resolve().parent.parent.parent))


K = 6  # matches RTL default


def golden_golomb_rice_signed(value: int, k: int) -> list[int]:
    """Bit-exact golden model matching WriteSignedGolombRice + WriteGolombRice."""
    # signed → unsigned mapping
    abs_val = -value if value < 0 else value
    mapped = (abs_val << 1) - 1 if value < 0 else (abs_val << 1)

    q = mapped >> k
    r = mapped & ((1 << k) - 1)

    bits = []
    # unary: q ones, then 0 delimiter
    bits.extend([1] * q)
    bits.append(0)
    # remainder: K bits MSB-first
    for i in range(k - 1, -1, -1):
        bits.append((r >> i) & 1)
    return bits


async def send_coef(dut, value: int) -> list[int]:
    """Send one signed coefficient, collect output bits. Returns bit list."""
    dut.signed_coef_i.value = value
    dut.valid_i.value = 1
    # wait for ready
    while not dut.ready_o.value:
        await RisingEdge(dut.clk)
    await RisingEdge(dut.clk)
    dut.valid_i.value = 0

    bits = []
    done = False
    while not done:
        await RisingEdge(dut.clk)
        if dut.bit_valid_o.value:
            bits.append(int(dut.bit_o.value))
        if dut.ready_o.value:
            done = True
    return bits


@cocotb.test()
async def test_random_values(dut):
    """Test 200 random signed 16-bit values against golden model."""
    start_clk(dut)

    dut.rst_n.value = 0
    dut.valid_i.value = 0
    dut.signed_coef_i.value = 0
    await ClockCycles(dut.clk, 4)
    dut.rst_n.value = 1
    await ClockCycles(dut.clk, 2)

    rng = random.Random(42)
    test_vals = [0, 1, -1, 2, -2, 63, -63, 64, -64, 255, -255, 32767, -32768]
    test_vals += [rng.randint(-32768, 32767) for _ in range(187)]

    for val in test_vals:
        got = await send_coef(dut, val)
        expected = golden_golomb_rice_signed(val, K)
        assert got == expected, (
            f"val={val}: got={got}, expected={expected}"
        )

    dut._log.info("PASS: all 200 values match golden model.")


# ── direct run: python tests/common/test_golomb_rice_encoder.py ──
if __name__ == "__main__":
    run_test(
        sources=["../rtl/common/golomb_rice_encoder.sv"],
        hdl_toplevel="golomb_rice_encoder",
    )
