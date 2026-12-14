using System.Buffers.Binary;
using System.Text;

using ProLang.Tests.Infrastructure;

namespace ProLang.Tests.Compiler
{
    public sealed class SelfHostedMipsCompilerTests
    {

        #region Public Methods

        [Fact]
        public void SelfHostedCompiler_AllegrexIntrinsics_EmitsRealHardwareInstructionsAndExecutesExactResults()
        {
            const string guestProgram = """
                func main() : uint32
                {
                    let w: uint32 = 0x12345678
                    let a: uint32 = allegrex_ext(w, 8, 16)
                    let b: uint32 = allegrex_ins(0x12340000, 0xABCD, 0, 16)
                    let c: uint32 = allegrex_rotr(0x12345678, 8)
                    let d: uint32 = allegrex_bitrev(0x80000001)
                    let e: int = allegrex_seb(0xFF)
                    let f: int = allegrex_seh(0xFFFE)
                    let g: uint32 = allegrex_wsbh(0x12345678)
                    let h: uint32 = allegrex_wsbw(0x12345678)
                    let mn: int = allegrex_min(-5, 10)
                    let mx: int = allegrex_max(-5, 10)
                    let lz: uint32 = allegrex_clz(0x00100000)
                    let lo: uint32 = allegrex_clo(0xFFF00000)
                    let m1: int = allegrex_madd(100, 3, 7)
                    let m2: int = allegrex_msub(m1, 2, 5)
                    let check: int = (a == 0x3456) + (b == 0x1234ABCD) + (c == 0x78123456) + (d == 0x80000001)
                        + (e == -1) + (f == -2) + (g == 0x34127856) + (h == 0x78563412)
                        + (mn == -5) + (mx == 10) + (lz == 11) + (lo == 12) + (m1 == 121) + (m2 == 111)
                    return check
                }
                """;

            RunResult run = RunSelfHostedCompiler(guestProgram, runVm: true, printDisasm: true, dumpElfHex: false);
            Assert.True(run.Succeeded, run.Describe());

            string output = run.StandardOutput;
            Assert.Contains("RESULT parse=0 codegen=0 validate=0 vm_v0=14 vm_err=", output, StringComparison.Ordinal);

            // Verify actual hardware PSP Allegrex instructions were emitted and decoded by Milestone 6 disassembler!
            Assert.Contains("  ext ", output, StringComparison.Ordinal);
            Assert.Contains("  ins ", output, StringComparison.Ordinal);
            Assert.Contains("  rotr ", output, StringComparison.Ordinal);
            Assert.Contains("  bitrev ", output, StringComparison.Ordinal);
            Assert.Contains("  seb ", output, StringComparison.Ordinal);
            Assert.Contains("  seh ", output, StringComparison.Ordinal);
            Assert.Contains("  wsbh ", output, StringComparison.Ordinal);
            Assert.Contains("  wsbw ", output, StringComparison.Ordinal);
            Assert.Contains("  min ", output, StringComparison.Ordinal);
            Assert.Contains("  max ", output, StringComparison.Ordinal);
            Assert.Contains("  clz ", output, StringComparison.Ordinal);
            Assert.Contains("  clo ", output, StringComparison.Ordinal);
            Assert.Contains("  madd ", output, StringComparison.Ordinal);
            Assert.Contains("  msub ", output, StringComparison.Ordinal);
        }

        [Fact]
        public void SelfHostedCompiler_ExternFfiPspNidInlineAsmAndElf32Object_EmitsValidElfBinary()
        {
            const string guestProgram = """
                @[extern(lib = "c", symbol = "native_compute")]
                extern func ext_compute(x: int) : int

                @[psp_import(module = "sceDisplay", nid = 0x984C27E7)]
                extern func sceDisplayWaitVblankStart() : int

                func helper(x: int) : int
                {
                    asm { "sync", "nop" }
                    let r: int = ext_compute(x)
                    let v: int = sceDisplayWaitVblankStart()
                    return r + v
                }

                func main() : int
                {
                    return helper(7)
                }
                """;

            RunResult run = RunSelfHostedCompiler(guestProgram, runVm: false, printDisasm: true, dumpElfHex: true);
            Assert.True(run.Succeeded, run.Describe());

            string output = run.StandardOutput;
            Assert.Contains("RESULT parse=0 codegen=0 validate=0 vm_v0=0 vm_err=", output, StringComparison.Ordinal);
            Assert.Contains("  sync", output, StringComparison.Ordinal);

            byte[] elfBytes = ExtractHexLine(output, "ELFHEX=");
            Assert.True(elfBytes.Length >= 52, $"ELF too small: {elfBytes.Length}");

            // Validate ELF32-LE MIPS header
            Assert.Equal((byte)0x7F, elfBytes[0]);
            Assert.Equal((byte)'E', elfBytes[1]);
            Assert.Equal((byte)'L', elfBytes[2]);
            Assert.Equal((byte)'F', elfBytes[3]);
            Assert.Equal((byte)1, elfBytes[4]); // ELFCLASS32
            Assert.Equal((byte)1, elfBytes[5]); // ELFDATA2LSB
            Assert.Equal((ushort)1, BinaryPrimitives.ReadUInt16LittleEndian(elfBytes.AsSpan(16, 2))); // ET_REL
            Assert.Equal((ushort)8, BinaryPrimitives.ReadUInt16LittleEndian(elfBytes.AsSpan(18, 2))); // EM_MIPS
            Assert.Equal(0x70001001U, BinaryPrimitives.ReadUInt32LittleEndian(elfBytes.AsSpan(36, 4))); // EF_MIPS_ARCH_32R2 | O32 | NOREORDER
            Assert.Equal((ushort)7, BinaryPrimitives.ReadUInt16LittleEndian(elfBytes.AsSpan(48, 2))); // 7 sections

            uint shoff = BinaryPrimitives.ReadUInt32LittleEndian(elfBytes.AsSpan(32, 4));
            ushort shentsize = BinaryPrimitives.ReadUInt16LittleEndian(elfBytes.AsSpan(46, 2));
            Assert.Equal((ushort)40, shentsize);

            // Inspect sections: [1]=.text, [2]=.rel.text, [4]=.symtab, [5]=.strtab, [6]=.sceNid.table
            uint relOff = BinaryPrimitives.ReadUInt32LittleEndian(elfBytes.AsSpan((int)(shoff + (2 * 40) + 16), 4));
            uint relSize = BinaryPrimitives.ReadUInt32LittleEndian(elfBytes.AsSpan((int)(shoff + (2 * 40) + 20), 4));
            Assert.Equal(8U, relSize); // 1 external R_MIPS_26 relocation for ext_compute!
            uint rInfo = BinaryPrimitives.ReadUInt32LittleEndian(elfBytes.AsSpan((int)(relOff + 4), 4));
            Assert.Equal(4U, rInfo & 0xFFU); // R_MIPS_26 = 4

            uint strOff = BinaryPrimitives.ReadUInt32LittleEndian(elfBytes.AsSpan((int)(shoff + (5 * 40) + 16), 4));
            uint strSize = BinaryPrimitives.ReadUInt32LittleEndian(elfBytes.AsSpan((int)(shoff + (5 * 40) + 20), 4));
            string strTable = Encoding.ASCII.GetString(elfBytes, (int)strOff, (int)strSize);
            Assert.Contains("native_compute", strTable, StringComparison.Ordinal);
            Assert.Contains("sceDisplayWaitVblankStart", strTable, StringComparison.Ordinal);
            Assert.Contains("helper", strTable, StringComparison.Ordinal);
            Assert.Contains("main", strTable, StringComparison.Ordinal);

            // Verify .sceNid.table contains 0x984C27E7 for sceDisplayWaitVblankStart
            uint nidOff = BinaryPrimitives.ReadUInt32LittleEndian(elfBytes.AsSpan((int)(shoff + (6 * 40) + 16), 4));
            uint nidSize = BinaryPrimitives.ReadUInt32LittleEndian(elfBytes.AsSpan((int)(shoff + (6 * 40) + 20), 4));
            Assert.Equal(8U, nidSize);
            Assert.Equal(0x984C27E7U, BinaryPrimitives.ReadUInt32LittleEndian(elfBytes.AsSpan((int)nidOff, 4)));
        }

        [Fact]
        public void SelfHostedCompiler_GenericsMonomorphization_EmitsSpecializedFunctionsAndExecutes()
        {
            const string guestProgram = """
                struct Box<T>
                {
                    val: T;
                }

                func pick_larger<T>(a: T, b: T) : T
                {
                    if (a > b)
                    {
                        return a
                    }
                    return b
                }

                func main() : int
                {
                    let b: Box<int> = Box<int> { val: 42 }
                    let m1: int = pick_larger<int>(b.val, 17)
                    let m2: uint32 = pick_larger<uint32>(5, 100)
                    return m1 + m2
                }
                """;

            RunResult run = RunSelfHostedCompiler(guestProgram, runVm: true, printDisasm: false, dumpElfHex: true);
            Assert.True(run.Succeeded, run.Describe());

            string output = run.StandardOutput;
            Assert.Contains("RESULT parse=0 codegen=0 validate=0 vm_v0=142 vm_err=", output, StringComparison.Ordinal);

            // Confirm both monomorphized generic symbols exist in ELF32 .strtab
            byte[] elfBytes = ExtractHexLine(output, "ELFHEX=");
            uint shoff = BinaryPrimitives.ReadUInt32LittleEndian(elfBytes.AsSpan(32, 4));
            uint strOff = BinaryPrimitives.ReadUInt32LittleEndian(elfBytes.AsSpan((int)(shoff + (5 * 40) + 16), 4));
            uint strSize = BinaryPrimitives.ReadUInt32LittleEndian(elfBytes.AsSpan((int)(shoff + (5 * 40) + 20), 4));
            string strTable = Encoding.ASCII.GetString(elfBytes, (int)strOff, (int)strSize);
            Assert.Contains("pick_larger$int", strTable, StringComparison.Ordinal);
            Assert.Contains("pick_larger$u32", strTable, StringComparison.Ordinal);
        }

        [Fact]
        public void SelfHostedCompiler_RawPointersAndPackedStructs_ExecuteCorrectlyInMipsVm()
        {
            const string guestProgram = """
                @[packed]
                struct PackedHdr
                {
                    tag: uint8;
                    flags: uint8;
                    count: uint16;
                    payload: int;
                }

                func bump(p: *mut int, delta: int)
                {
                    p.* = p.* + delta
                }

                func main() : int
                {
                    let hdr: PackedHdr = PackedHdr { tag: 7, flags: 3, count: 500, payload: 1000 }
                    let ph: *mut PackedHdr = &mut hdr
                    ph.*.payload = ph.*.payload + 234

                    let arr: [int; 4] = [1, 2, 3, 4]
                    let pa: *mut int = &mut arr[0]
                    bump(pa, 9)
                    pa += 2
                    pa.* = 30
                    let sum: int = arr[0] + arr[1] + arr[2] + arr[3]
                    return hdr.tag + hdr.flags + hdr.count + hdr.payload + sum
                }
                """;

            RunResult run = RunSelfHostedCompiler(guestProgram, runVm: true, printDisasm: false, dumpElfHex: false);
            Assert.True(run.Succeeded, run.Describe());

            // 7 + 3 + 500 + 1234 + (10 + 2 + 30 + 4) = 1790
            Assert.Contains("RESULT parse=0 codegen=0 validate=0 vm_v0=1790 vm_err=", run.StandardOutput, StringComparison.Ordinal);
        }

        [Fact]
        public void SelfHostedCompiler_RecursionAndLoops_ExecutesFibonacciAndForLoopExactly()
        {
            const string guestProgram = """
                func fib(n: int) : int
                {
                    if (n <= 1)
                    {
                        return n
                    }
                    return fib(n - 1) + fib(n - 2)
                }

                func main() : int
                {
                    let f10: int = fib(10)
                    let acc: int = 0
                    for (let i = 1 to 10)
                    {
                        acc = acc + i
                    }
                    return f10 + acc
                }
                """;

            RunResult run = RunSelfHostedCompiler(guestProgram, runVm: true, printDisasm: false, dumpElfHex: false);
            Assert.True(run.Succeeded, run.Describe());

            // fib(10) = 55, sum(1..10) = 55 -> 110
            Assert.Contains("RESULT parse=0 codegen=0 validate=0 vm_v0=110 vm_err=", run.StandardOutput, StringComparison.Ordinal);
        }

        [Fact]
        public void SelfHostedCompiler_SliceAndFixedArraysWithSubSlicing_ExecuteCorrectlyInMipsVm()
        {
            const string guestProgram = """
                func double_all(xs: mut [int])
                {
                    let i: int = 0
                    while (i < xs.len)
                    {
                        xs[i] = xs[i] * 2
                        i = i + 1
                    }
                }

                func sum_view(xs: [int]) : int
                {
                    let s: int = 0
                    let i: int = 0
                    while (i < xs.len)
                    {
                        s = s + xs[i]
                        i = i + 1
                    }
                    return s
                }

                func main() : int
                {
                    let arr: [int; 5] = [1, 2, 3, 4, 5]
                    let mid: mut [int] = arr[1..4]
                    double_all(mid)
                    // arr is now [1, 4, 6, 8, 5] -> full sum = 24, mid sum = 18 -> 42
                    return sum_view(arr) + sum_view(mid)
                }
                """;

            RunResult run = RunSelfHostedCompiler(guestProgram, runVm: true, printDisasm: false, dumpElfHex: false);
            Assert.True(run.Succeeded, run.Describe());
            Assert.Contains("RESULT parse=0 codegen=0 validate=0 vm_v0=42 vm_err=", run.StandardOutput, StringComparison.Ordinal);
        }

        #endregion

        #region Private Methods

        private static byte[] ExtractHexLine(string output, string prefix)
        {
            foreach (string rawLine in output.Split('\n'))
            {
                string line = rawLine.Trim();
                if (line.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return Convert.FromHexString(line.Substring(prefix.Length));
                }
            }

            throw new InvalidOperationException($"Missing line with prefix '{prefix}' in output:\n{output}");
        }

        private static RunResult RunSelfHostedCompiler(string guestSource, bool runVm, bool printDisasm, bool dumpElfHex)
        {
            string compilerMainPath = Path.Combine(TestPaths.RepoRoot, "compiler", "main.prl").Replace('\\', '/');
            StringBuilder escapedLines = new StringBuilder();
            string[] lines = guestSource.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            escapedLines.Append("    let guest: string = \"\"");
            for (int i = 0; i < lines.Length; i++)
            {
                string escaped = lines[i]
                    .Replace("\\", "\\\\", StringComparison.Ordinal)
                    .Replace("\"", "\\\"", StringComparison.Ordinal);
                escapedLines.AppendLine();
                escapedLines.Append($"        + \"{escaped}\\n\"");
            }

            string driverSource = $$"""
                import "io"
                import "{{compilerMainPath}}"

                func main()
                {
                {{escapedLines}}
                    let prog: ScProgram = sc_parse(guest)
                    let mips_out: ScMipsOutput = sc_compile_to_mips(prog, 0x08900000)
                    let insts: List<MipsInst> = mips_disasm_bytes(mips_out.code->as_slice(), 0x08900000)
                    let val_errs: List<string> = mips_validate_stream(insts->as_slice())
                    let elf: ByteBuffer = sc_emit_elf32_mips(mips_out)

                    if ({{(printDisasm ? "true" : "false")}})
                    {
                        let i: int = 0
                        while (i < insts->len())
                        {
                            print(mips_format_line(insts->get(i)))
                            i = i + 1
                        }
                    }

                    let v0: uint32 = 0
                    let vm_err: string = ""
                    if ({{(runVm ? "true" : "false")}} && prog.errors->len() == 0 && mips_out.errors->len() == 0 && val_errs->len() == 0)
                    {
                        let res: ScVmResult = sc_vm_run(mips_out, 200000)
                        v0 = res.v0
                        vm_err = res.error
                    }

                    print("RESULT parse=" + string(prog.errors->len())
                        + " codegen=" + string(mips_out.errors->len())
                        + " validate=" + string(val_errs->len())
                        + " vm_v0=" + string(v0)
                        + " vm_err=" + vm_err)

                    if ({{(dumpElfHex ? "true" : "false")}})
                    {
                        let hex: string = "ELFHEX="
                        let b: [uint8] = elf->as_slice()
                        let bi: int = 0
                        while (bi < b.len)
                        {
                            let v: uint32 = b[bi]
                            let hi: int = allegrex_ext(v, 4, 4)
                            let lo: int = allegrex_ext(v, 0, 4)
                            hex = hex + mips_hex_digit(hi) + mips_hex_digit(lo)
                            bi = bi + 1
                        }
                        print(hex)
                    }
                }
                """;

            using ScratchDirectory scratch = ScratchDirectory.Create("self_hosted_mips");
            CompileResult compiled = CompilerHarness.CompileSource(scratch.Path, driverSource, "self_hosted_driver");
            Assert.True(compiled.Succeeded, compiled.DiagnosticText);

            return ProgramRunner.Run(compiled.AssemblyPath!);
        }

        #endregion

    }
}
