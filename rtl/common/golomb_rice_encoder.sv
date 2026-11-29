// golomb_rice_encoder.sv — Single-coefficient Golomb-Rice encoder
// K = log2(M), default M=64 → K=6
// Signed input → sign-mapped unsigned → unary quotient + K-bit remainder
// One bit per cycle, valid/ready handshake

module golomb_rice_encoder #(
    parameter int K = 6  // Golomb-Rice divisor exponent (M = 2^K)
) (
    input  logic        clk,
    input  logic        rst_n,

    input  logic [15:0] signed_coef_i,
    input  logic        valid_i,
    output logic        ready_o,

    output logic        bit_o,
    output logic        bit_valid_o
);

    typedef enum logic [1:0] {
        IDLE,
        UNARY,
        REMAINDER,
        DONE
    } state_t;

    state_t state, next_state;

    logic [15:0] quotient;       // Q = mapped_value >> K
    logic [K-1:0] remainder;     // R = mapped_value & ((1<<K)-1)
    logic [15:0] unary_cnt;      // how many 1s left to emit
    logic [5:0]  rem_bit_idx;    // which remainder bit to emit (MSB-first)

    // ── sign → unsigned mapping: 0→0, +1→2, -1→1, +2→4, -2→3, … ──
    logic [15:0] abs_val;
    logic [15:0] mapped_val;

    assign abs_val   = signed_coef_i[15] ? -signed_coef_i : signed_coef_i;
    assign mapped_val = signed_coef_i[15] ? (abs_val << 1) - 1 : (abs_val << 1);

    // ── state register ──
    always_ff @(posedge clk or negedge rst_n) begin
        if (!rst_n) begin
            state <= IDLE;
        end else begin
            state <= next_state;
        end
    end

    // ── datapath registers ──
    always_ff @(posedge clk) begin
        if (!rst_n) begin
            quotient    <= '0;
            remainder   <= '0;
            unary_cnt   <= '0;
            rem_bit_idx <= '0;
        end else begin
            case (state)
                IDLE: begin
                    if (valid_i) begin
                        quotient    <= mapped_val >> K;
                        remainder   <= mapped_val & ((1 << K) - 1);
                        unary_cnt   <= mapped_val >> K;
                        rem_bit_idx <= K - 1;
                    end
                end
                UNARY: begin
                    if (unary_cnt > 0)
                        unary_cnt <= unary_cnt - 1;
                end
                REMAINDER: begin
                    if (rem_bit_idx > 0)
                        rem_bit_idx <= rem_bit_idx - 1;
                end
                default: ;
            endcase
        end
    end

    // ── next-state logic ──
    always_comb begin
        next_state = state;
        case (state)
            IDLE:   if (valid_i) next_state = UNARY;
            UNARY:  if (unary_cnt == 0) next_state = REMAINDER;
            REMAINDER: if (rem_bit_idx == 0) next_state = DONE;
            DONE:   next_state = IDLE;
        endcase
    end

    // ── outputs ──
    assign ready_o = (state == IDLE);

    always_comb begin
        bit_o       = 1'b0;
        bit_valid_o = 1'b0;
        case (state)
            UNARY: begin
                bit_valid_o = 1'b1;
                bit_o       = (unary_cnt > 0) ? 1'b1 : 1'b0;  // 1s then delimiter 0
            end
            REMAINDER: begin
                bit_valid_o = 1'b1;
                bit_o       = remainder[rem_bit_idx];  // MSB-first
            end
            default: ;
        endcase
    end

endmodule