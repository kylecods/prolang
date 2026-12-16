using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;

using ProLang.Tests.Infrastructure;

namespace ProLang.Tests.Compiler
{
    public sealed class MipsDisassemblerTests
    {

        #region Public Methods

        [Fact]
        public void CoreMips32r1AndCop1_AllInstructionFamilies_RoundTripThroughByteBuffer()
        {
            const string source = """
                import "io"
                import "collections/bytebuf"
                import "collections/list"
                import "mips"

                func main()
                {
                    let buf: ByteBuffer = ByteBuffer->new()
                    buf->push_u32_le(mips_nop())
                    buf->push_u32_le(mips_sll(2, 4, 3))
                    buf->push_u32_le(mips_srl(2, 4, 5))
                    buf->push_u32_le(mips_sra(2, 4, 7))
                    buf->push_u32_le(mips_sllv(2, 4, 5))
                    buf->push_u32_le(mips_srlv(2, 4, 5))
                    buf->push_u32_le(mips_srav(2, 4, 5))
                    buf->push_u32_le(mips_addu(2, 4, 5))
                    buf->push_u32_le(mips_subu(2, 4, 5))
                    buf->push_u32_le(mips_and(2, 4, 5))
                    buf->push_u32_le(mips_or(2, 4, 5))
                    buf->push_u32_le(mips_xor(2, 4, 5))
                    buf->push_u32_le(mips_nor(2, 4, 5))
                    buf->push_u32_le(mips_slt(2, 4, 5))
                    buf->push_u32_le(mips_sltu(2, 4, 5))
                    buf->push_u32_le(mips_mult(4, 5))
                    buf->push_u32_le(mips_div(4, 5))
                    buf->push_u32_le(mips_mfhi(2))
                    buf->push_u32_le(mips_mflo(3))
                    buf->push_u32_le(mips_addiu(29, 29, -32))
                    buf->push_u32_le(mips_andi(2, 4, 0x00FF))
                    buf->push_u32_le(mips_ori(2, 4, 0x1234))
                    buf->push_u32_le(mips_xori(2, 4, 0xABCD))
                    buf->push_u32_le(mips_lui(2, 0x0890))
                    buf->push_u32_le(mips_slti(2, 4, -5))
                    buf->push_u32_le(mips_sltiu(2, 4, 16))
                    buf->push_u32_le(mips_lb(8, -4, 29))
                    buf->push_u32_le(mips_lbu(9, 1, 29))
                    buf->push_u32_le(mips_lh(10, 2, 29))
                    buf->push_u32_le(mips_lhu(11, 4, 29))
                    buf->push_u32_le(mips_lw(12, 8, 29))
                    buf->push_u32_le(mips_sb(8, 0, 29))
                    buf->push_u32_le(mips_sh(10, 2, 29))
                    buf->push_u32_le(mips_sw(12, 8, 29))
                    buf->push_u32_le(mips_beq(4, 5, 2))
                    buf->push_u32_le(mips_nop())
                    buf->push_u32_le(mips_bne(4, 5, -2))
                    buf->push_u32_le(mips_nop())
                    buf->push_u32_le(mips_blez(4, 1))
                    buf->push_u32_le(mips_nop())
                    buf->push_u32_le(mips_bgtz(4, 1))
                    buf->push_u32_le(mips_nop())
                    buf->push_u32_le(mips_bltz(4, 1))
                    buf->push_u32_le(mips_nop())
                    buf->push_u32_le(mips_bgez(4, 1))
                    buf->push_u32_le(mips_nop())
                    buf->push_u32_le(mips_j(0x00100000))
                    buf->push_u32_le(mips_nop())
                    buf->push_u32_le(mips_jal(0x00100010))
                    buf->push_u32_le(mips_nop())
                    buf->push_u32_le(mips_jalr(31, 25))
                    buf->push_u32_le(mips_nop())
                    buf->push_u32_le(mips_syscall(12))
                    buf->push_u32_le(mips_break(1))
                    buf->push_u32_le(mips_add_s(0, 2, 4))
                    buf->push_u32_le(mips_sub_s(0, 2, 4))
                    buf->push_u32_le(mips_mul_s(0, 2, 4))
                    buf->push_u32_le(mips_div_s(0, 2, 4))
                    buf->push_u32_le(mips_sqrt_s(0, 2))
                    buf->push_u32_le(mips_abs_s(0, 2))
                    buf->push_u32_le(mips_mov_s(0, 2))
                    buf->push_u32_le(mips_neg_s(0, 2))
                    buf->push_u32_le(mips_cvt_s_w(0, 2))
                    buf->push_u32_le(mips_cvt_w_s(0, 2))
                    buf->push_u32_le(mips_trunc_w_s(0, 2))
                    buf->push_u32_le(mips_c_eq_s(2, 4))
                    buf->push_u32_le(mips_c_lt_s(2, 4))
                    buf->push_u32_le(mips_c_le_s(2, 4))
                    buf->push_u32_le(mips_bc1f(2))
                    buf->push_u32_le(mips_nop())
                    buf->push_u32_le(mips_bc1t(2))
                    buf->push_u32_le(mips_nop())
                    buf->push_u32_le(mips_mfc1(2, 4))
                    buf->push_u32_le(mips_mtc1(2, 4))
                    buf->push_u32_le(mips_lwc1(4, 16, 29))
                    buf->push_u32_le(mips_swc1(4, 20, 29))
                    buf->push_u32_le(mips_jr(31))
                    buf->push_u32_le(mips_nop())

                    let insts: List<MipsInst> = mips_disasm_bytes(buf->as_slice(), 0x00400000)
                    let errs: List<string> = mips_validate_stream(insts->as_slice())
                    print("count=" + string(insts->len()) + " errors=" + string(errs->len()))
                    let i: int = 0
                    while (i < insts->len())
                    {
                        print(mips_format_inst(insts->get(i)))
                        i = i + 1
                    }
                }
                """;

            RunResult run = CompileAndRun(source, "mips_core_roundtrip");
            Assert.True(run.Succeeded, run.Describe());

            string[] lines = run.StandardOutput.Trim().Split(Environment.NewLine);
            Assert.Equal("count=78 errors=0", lines[0]);
            Assert.Equal("nop", lines[1]);
            Assert.Equal("sll $v0, $a0, 3", lines[2]);
            Assert.Equal("addu $v0, $a0, $a1", lines[8]);
            Assert.Equal("addiu $sp, $sp, -32", lines[20]);
            Assert.Equal("lui $v0, 0x0890", lines[24]);
            Assert.Equal("lw $t4, 8($sp)", lines[31]);
            Assert.Equal("beq $a0, $a1, 0x00400094", lines[35]);
            Assert.Equal("j 0x00400000", lines[47]);
            Assert.Equal("jal 0x00400040", lines[49]);
            Assert.Equal("jalr $t9", lines[51]);
            Assert.Equal("syscall 12", lines[53]);
            Assert.Equal("break 1", lines[54]);
            Assert.Equal("add.s $f0, $f2, $f4", lines[55]);
            Assert.Equal("trunc.w.s $f0, $f2", lines[65]);
            Assert.Equal("c.le.s $f2, $f4", lines[68]);
            Assert.Equal("mfc1 $v0, $f4", lines[73]);
            Assert.Equal("swc1 $f4, 20($sp)", lines[76]);
            Assert.Equal("jr $ra", lines[77]);
        }

        [Fact]
        public void LlvmAssemblerOracle_DecodesAllMips32r2AndCop1InstructionsIdentically()
        {
            string? zigPath = FindTool("zig");
            if (zigPath is null)
            {
                return;
            }

            const string assembly = """
                .set noreorder
                .text
                    ext       $2, $4, 8, 16
                    ins       $2, $4, 8, 16
                    rotr      $2, $4, 5
                    rotrv     $2, $4, $5
                    seb       $2, $4
                    seh       $2, $4
                    wsbh      $2, $4
                    clz       $2, $4
                    clo       $2, $4
                    madd      $4, $5
                    maddu     $4, $5
                    msub      $4, $5
                    msubu     $4, $5
                    movz      $2, $4, $5
                    movn      $2, $4, $5
                    sync
                    add.s     $f0, $f2, $f4
                    sub.s     $f0, $f2, $f4
                    mul.s     $f0, $f2, $f4
                    div.s     $f0, $f2, $f4
                    sqrt.s    $f0, $f2
                    abs.s     $f0, $f2
                    mov.s     $f0, $f2
                    neg.s     $f0, $f2
                    cvt.s.w   $f0, $f2
                    cvt.w.s   $f0, $f2
                    trunc.w.s $f0, $f2
                    c.eq.s    $f2, $f4
                    c.lt.s    $f2, $f4
                    c.le.s    $f2, $f4
                    bc1f      .+12
                    nop
                    bc1t      .+12
                    nop
                    mfc1      $2, $f4
                    mtc1      $2, $f4
                    lwc1      $f4, 16($sp)
                    swc1      $f4, 20($sp)
                """;

            using ScratchDirectory scratch = ScratchDirectory.Create("llvm_mips_oracle");
            string asmPath = Path.Combine(scratch.Path, "oracle.s");
            string objPath = Path.Combine(scratch.Path, "oracle.o");
            File.WriteAllText(asmPath, assembly);

            ProcessStartInfo zigPsi = new ProcessStartInfo
            {
                FileName = zigPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            zigPsi.ArgumentList.Add("cc");
            zigPsi.ArgumentList.Add("-target");
            zigPsi.ArgumentList.Add("mipsel-freestanding-eabihf");
            zigPsi.ArgumentList.Add("-mcpu=mips32r2");
            zigPsi.ArgumentList.Add("-c");
            zigPsi.ArgumentList.Add(asmPath);
            zigPsi.ArgumentList.Add("-o");
            zigPsi.ArgumentList.Add(objPath);

            using Process zigProc = Process.Start(zigPsi)!;
            string zigErr = zigProc.StandardError.ReadToEnd();
            zigProc.WaitForExit();
            Assert.True(zigProc.ExitCode == 0, $"zig cc failed: {zigErr}");

            uint[] words = ExtractElf32LeTextWords(File.ReadAllBytes(objPath));
            Assert.Equal(38, words.Length);

            string cliSourcePath = Path.Combine(TestPaths.RepoRoot, "tools", "mips-disasm", "main.prl");
            CompileResult compiled = CompilerHarness.CompileToFile(scratch.Path, cliSourcePath);
            Assert.True(compiled.Succeeded, compiled.DiagnosticText);

            List<string> cliArgs = ["--base", "00000000", "--validate"];
            foreach (uint word in words)
            {
                cliArgs.Add(word.ToString("x8"));
            }

            RunResult run = ProgramRunner.Run(compiled.AssemblyPath!, arguments: [.. cliArgs]);
            Assert.True(run.Succeeded, run.Describe());

            string[] actual = run.StandardOutput.Trim().Split(Environment.NewLine);
            string[] expected =
            [
                "00000000: 7c827a00  ext $v0, $a0, 8, 16",
                "00000004: 7c82ba04  ins $v0, $a0, 8, 16",
                "00000008: 00241142  rotr $v0, $a0, 5",
                "0000000c: 00a41046  rotrv $v0, $a0, $a1",
                "00000010: 7c041420  seb $v0, $a0",
                "00000014: 7c041620  seh $v0, $a0",
                "00000018: 7c0410a0  wsbh $v0, $a0",
                "0000001c: 70821020  clz $v0, $a0",
                "00000020: 70821021  clo $v0, $a0",
                "00000024: 70850000  madd $a0, $a1",
                "00000028: 70850001  maddu $a0, $a1",
                "0000002c: 70850004  msub $a0, $a1",
                "00000030: 70850005  msubu $a0, $a1",
                "00000034: 0085100a  movz $v0, $a0, $a1",
                "00000038: 0085100b  movn $v0, $a0, $a1",
                "0000003c: 0000000f  sync",
                "00000040: 46041000  add.s $f0, $f2, $f4",
                "00000044: 46041001  sub.s $f0, $f2, $f4",
                "00000048: 46041002  mul.s $f0, $f2, $f4",
                "0000004c: 46041003  div.s $f0, $f2, $f4",
                "00000050: 46001004  sqrt.s $f0, $f2",
                "00000054: 46001005  abs.s $f0, $f2",
                "00000058: 46001006  mov.s $f0, $f2",
                "0000005c: 46001007  neg.s $f0, $f2",
                "00000060: 46801020  cvt.s.w $f0, $f2",
                "00000064: 46001024  cvt.w.s $f0, $f2",
                "00000068: 4600100d  trunc.w.s $f0, $f2",
                "0000006c: 46041032  c.eq.s $f2, $f4",
                "00000070: 4604103c  c.lt.s $f2, $f4",
                "00000074: 4604103e  c.le.s $f2, $f4",
                "00000078: 45000002  bc1f 0x00000084",
                "0000007c: 00000000  nop",
                "00000080: 45010002  bc1t 0x0000008c",
                "00000084: 00000000  nop",
                "00000088: 44022000  mfc1 $v0, $f4",
                "0000008c: 44822000  mtc1 $v0, $f4",
                "00000090: c7a40010  lwc1 $f4, 16($sp)",
                "00000094: e7a40014  swc1 $f4, 20($sp)",
                "OK: 0 validation errors",
            ];

            Assert.Equal(expected, actual);
        }

        [Fact]
        public void PspAllegrexExtensions_AllTwentyInstructions_RoundTripAndFormatExactly()
        {
            const string source = """
                import "io"
                import "collections/bytebuf"
                import "collections/list"
                import "mips"

                func main()
                {
                    let buf: ByteBuffer = ByteBuffer->new()
                    buf->push_u32_le(mips_ext(2, 4, 8, 16))
                    buf->push_u32_le(mips_ins(2, 4, 8, 16))
                    buf->push_u32_le(mips_rotr(2, 4, 5))
                    buf->push_u32_le(mips_rotrv(2, 4, 5))
                    buf->push_u32_le(mips_wsbh(2, 4))
                    buf->push_u32_le(mips_wsbw(2, 4))
                    buf->push_u32_le(mips_seb(2, 4))
                    buf->push_u32_le(mips_bitrev(2, 4))
                    buf->push_u32_le(mips_seh(2, 4))
                    buf->push_u32_le(mips_clz(2, 4))
                    buf->push_u32_le(mips_clo(2, 4))
                    buf->push_u32_le(mips_madd(4, 5))
                    buf->push_u32_le(mips_maddu(4, 5))
                    buf->push_u32_le(mips_max(2, 4, 5))
                    buf->push_u32_le(mips_min(2, 4, 5))
                    buf->push_u32_le(mips_msub(4, 5))
                    buf->push_u32_le(mips_msubu(4, 5))
                    buf->push_u32_le(mips_movz(2, 4, 5))
                    buf->push_u32_le(mips_movn(2, 4, 5))
                    buf->push_u32_le(mips_sync())

                    let insts: List<MipsInst> = mips_disasm_bytes(buf->as_slice(), 0x08900000)
                    let errs: List<string> = mips_validate_stream(insts->as_slice())
                    let allegrexCount: int = 0
                    let i: int = 0
                    while (i < insts->len())
                    {
                        let inst: MipsInst = insts->get(i)
                        if (inst.is_allegrex)
                        {
                            allegrexCount = allegrexCount + 1
                        }
                        print(mips_format_line(inst))
                        i = i + 1
                    }
                    print("allegrex=" + string(allegrexCount) + " errors=" + string(errs->len()))
                }
                """;

            RunResult run = CompileAndRun(source, "psp_allegrex_20");
            Assert.True(run.Succeeded, run.Describe());

            string[] actual = run.StandardOutput.Trim().Split(Environment.NewLine);
            string[] expected =
            [
                "08900000: 7c827a00  ext $v0, $a0, 8, 16",
                "08900004: 7c82ba04  ins $v0, $a0, 8, 16",
                "08900008: 00241142  rotr $v0, $a0, 5",
                "0890000c: 00a41046  rotrv $v0, $a0, $a1",
                "08900010: 7c0410a0  wsbh $v0, $a0",
                "08900014: 7c0410e0  wsbw $v0, $a0",
                "08900018: 7c041420  seb $v0, $a0",
                "0890001c: 7c041520  bitrev $v0, $a0",
                "08900020: 7c041620  seh $v0, $a0",
                "08900024: 00801016  clz $v0, $a0",
                "08900028: 00801017  clo $v0, $a0",
                "0890002c: 0085001c  madd $a0, $a1",
                "08900030: 0085001d  maddu $a0, $a1",
                "08900034: 0085102c  max $v0, $a0, $a1",
                "08900038: 0085102d  min $v0, $a0, $a1",
                "0890003c: 0085002e  msub $a0, $a1",
                "08900040: 0085002f  msubu $a0, $a1",
                "08900044: 0085100a  movz $v0, $a0, $a1",
                "08900048: 0085100b  movn $v0, $a0, $a1",
                "0890004c: 0000000f  sync",
                "allegrex=20 errors=0",
            ];

            Assert.Equal(expected, actual);
        }

        [Fact]
        public void ToolsMipsDisasmCli_ParsesHexArgsBasePcAndValidateFlag()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("tools_mips_disasm_cli");
            string cliSourcePath = Path.Combine(TestPaths.RepoRoot, "tools", "mips-disasm", "main.prl");
            CompileResult compiled = CompilerHarness.CompileToFile(scratch.Path, cliSourcePath);
            Assert.True(compiled.Succeeded, compiled.DiagnosticText);

            RunResult run = ProgramRunner.Run(
                compiled.AssemblyPath!,
                arguments: ["--base", "08900000", "--validate", "7c827a00", "7c82ba04", "03e00008", "00000000"]);
            Assert.True(run.Succeeded, run.Describe());

            string[] expected =
            [
                "08900000: 7c827a00  ext $v0, $a0, 8, 16",
                "08900004: 7c82ba04  ins $v0, $a0, 8, 16",
                "08900008: 03e00008  jr $ra",
                "0890000c: 00000000  nop",
                "OK: 0 validation errors",
            ];

            Assert.Equal(expected, run.StandardOutput.Trim().Split(Environment.NewLine));
        }

        [Fact]
        public void Validator_CatchesUnknownOpcodeIllegalBitfieldsDelaySlotViolationsAndMisalignedStack()
        {
            const string source = """
                import "io"
                import "collections/list"
                import "mips"

                func main()
                {
                    let bad: [uint32; 7] = [
                        0xFC000000,                  // unknown opcode 0x3F
                        mips_enc_r(0x1F, 4, 2, 20, 20, 0x00), // ext pos=20 size=21 -> pos+size=41 > 32
                        mips_enc_r(0x1F, 4, 2, 4, 10, 0x04),  // ins lsb=10 msb=4 -> size=-5 < 1
                        mips_lw(2, 2, 29),           // misaligned $sp word load
                        mips_lh(2, 1, 29),           // misaligned $sp halfword load
                        mips_beq(4, 5, 1),           // branch followed by...
                        mips_jr(31)                  // ...branch inside delay slot AND missing trailing delay slot
                    ]

                    let insts: List<MipsInst> = mips_disasm_words(bad, 0x00001000)
                    let errs: List<string> = mips_validate_stream(insts->as_slice())
                    print("errors=" + string(errs->len()))
                    let i: int = 0
                    while (i < errs->len())
                    {
                        print(errs->get(i))
                        i = i + 1
                    }
                }
                """;

            RunResult run = CompileAndRun(source, "mips_validator_negatives");
            Assert.True(run.Succeeded, run.Describe());

            string[] expected =
            [
                "errors=7",
                "0x00001000: unknown instruction word 0xfc000000",
                "0x00001004: illegal bitfield range pos=20, size=21",
                "0x00001008: illegal bitfield range pos=10, size=-5",
                "0x0000100c: misaligned $sp word offset 2",
                "0x00001010: misaligned $sp halfword offset 1",
                "0x00001018: illegal branch/jump inside delay slot of 0x00001014",
                "0x00001018: branch/jump missing delay-slot instruction",
            ];

            Assert.Equal(expected, run.StandardOutput.Trim().Split(Environment.NewLine));
        }

        #endregion

        #region Private Methods

        private static RunResult CompileAndRun(string source, string name)
        {
            using ScratchDirectory scratch = ScratchDirectory.Create(name);
            CompileResult compiled = CompilerHarness.CompileSource(scratch.Path, source, name);
            Assert.True(compiled.Succeeded, compiled.DiagnosticText);

            return ProgramRunner.Run(compiled.AssemblyPath!);
        }

        private static uint[] ExtractElf32LeTextWords(byte[] elfBytes)
        {
            uint shoff = BinaryPrimitives.ReadUInt32LittleEndian(elfBytes.AsSpan(32, 4));
            ushort shentsize = BinaryPrimitives.ReadUInt16LittleEndian(elfBytes.AsSpan(46, 2));
            ushort shnum = BinaryPrimitives.ReadUInt16LittleEndian(elfBytes.AsSpan(48, 2));
            ushort shstrndx = BinaryPrimitives.ReadUInt16LittleEndian(elfBytes.AsSpan(50, 2));
            uint shstrOff = BinaryPrimitives.ReadUInt32LittleEndian(elfBytes.AsSpan((int)(shoff + (shstrndx * shentsize) + 16), 4));

            for (int i = 0; i < shnum; i++)
            {
                int off = (int)(shoff + (i * shentsize));
                uint nameOff = BinaryPrimitives.ReadUInt32LittleEndian(elfBytes.AsSpan(off, 4));
                int start = (int)(shstrOff + nameOff);
                int end = start;
                while (end < elfBytes.Length && elfBytes[end] != 0)
                {
                    end++;
                }

                string name = Encoding.ASCII.GetString(elfBytes, start, end - start);
                if (string.Equals(name, ".text", StringComparison.Ordinal))
                {
                    int textOff = (int)BinaryPrimitives.ReadUInt32LittleEndian(elfBytes.AsSpan(off + 16, 4));
                    int textSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(elfBytes.AsSpan(off + 20, 4));
                    uint[] words = new uint[textSize / 4];
                    for (int w = 0; w < words.Length; w++)
                    {
                        words[w] = BinaryPrimitives.ReadUInt32LittleEndian(elfBytes.AsSpan(textOff + (w * 4), 4));
                    }

                    return words;
                }
            }

            throw new InvalidOperationException("No .text section found in ELF32 object.");
        }

        private static string? FindTool(string toolName)
        {
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            string[] extensions = OperatingSystem.IsWindows() ? [".exe", ".cmd", ".bat", ""] : [""];

            foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                foreach (string ext in extensions)
                {
                    string candidate = Path.Combine(dir.Trim(), toolName + ext);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }

            return null;
        }

        #endregion

    }
}
