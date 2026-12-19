using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

using ProLang.Compiler;
using ProLang.Tests.Infrastructure;

namespace ProLang.Tests.Compiler
{
    public sealed class ProLangCSecurityAndCorrectnessTests : IClassFixture<ProLangCSecurityAndCorrectnessTests.Stage2CompilerFixture>
    {

        #region Fields

        private readonly Stage2CompilerFixture _fixture;

        #endregion

        #region Constructors

        public ProLangCSecurityAndCorrectnessTests(Stage2CompilerFixture fixture)
        {
            _fixture = fixture;
        }

        #endregion

        #region Public Methods

        [Fact]
        public void Finding01_BoundsChecks_SliceFixedArraySubstringAndCharCodeFailWithExactStderr()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("finding01_bounds");

            string sliceReadExe = CompileNative(scratch.Path, "slice_read", """
                func main() : int
                {
                    let a: mut [int] = slice_alloc<int>(4)
                    return a[4]
                }
                """);
            RunResult r1 = RunExecutable(sliceReadExe, []);
            Assert.Equal(1, r1.ExitCode);
            Assert.Equal("index out of bounds", r1.StandardError.Trim());

            string sliceWriteExe = CompileNative(scratch.Path, "slice_write", """
                func main() : int
                {
                    let a: mut [int] = slice_alloc<int>(4)
                    a[4] = 99
                    return 0
                }
                """);
            RunResult r2 = RunExecutable(sliceWriteExe, []);
            Assert.Equal(1, r2.ExitCode);
            Assert.Equal("index out of bounds", r2.StandardError.Trim());

            string fixedNegExe = CompileNative(scratch.Path, "fixed_neg", """
                func main() : int
                {
                    let arr: [int; 4] = [1, 2, 3, 4]
                    let idx: int = 0 - 1
                    return arr[idx]
                }
                """);
            RunResult r3 = RunExecutable(fixedNegExe, []);
            Assert.Equal(1, r3.ExitCode);
            Assert.Equal("index out of bounds", r3.StandardError.Trim());

            string addrOfExe = CompileNative(scratch.Path, "addrof_oob", """
                func main() : int
                {
                    let arr: [int; 4] = [1, 2, 3, 4]
                    let p: *mut int = &mut arr[4]
                    return p.*
                }
                """);
            RunResult r4 = RunExecutable(addrOfExe, []);
            Assert.Equal(1, r4.ExitCode);
            Assert.Equal("index out of bounds", r4.StandardError.Trim());

            string subSliceExe = CompileNative(scratch.Path, "subslice_oob", """
                func main() : int
                {
                    let arr: [int; 4] = [1, 2, 3, 4]
                    let s: [int] = arr[1..5]
                    return s.len
                }
                """);
            RunResult r5 = RunExecutable(subSliceExe, []);
            Assert.Equal(1, r5.ExitCode);
            Assert.Equal("slice bounds out of range", r5.StandardError.Trim());

            string subStrExe = CompileNative(scratch.Path, "substr_oob", """
                func main() : int
                {
                    let s: string = "abc"
                    let t: string = s.substring(4, 21)
                    return t.length()
                }
                """);
            RunResult r6 = RunExecutable(subStrExe, []);
            Assert.Equal(1, r6.ExitCode);
            Assert.Equal("substring bounds out of range", r6.StandardError.Trim());

            string charCodeExe = CompileNative(scratch.Path, "charcode_oob", """
                func main() : int
                {
                    let s: string = "abc"
                    return s.charCode(3)
                }
                """);
            RunResult r7 = RunExecutable(charCodeExe, []);
            Assert.Equal(1, r7.ExitCode);
            Assert.Equal("string index out of bounds", r7.StandardError.Trim());

            string rawPtrExe = CompileNative(scratch.Path, "raw_ptr_ok", """
                func main() : int
                {
                    let arr: [int; 4] = [10, 20, 30, 40]
                    let p: *int = &arr[0]
                    return p[3]
                }
                """);
            RunResult r8 = RunExecutable(rawPtrExe, []);
            Assert.Equal(40, r8.ExitCode);
            Assert.Equal(string.Empty, r8.StandardError);
        }

        [Fact]
        public void Finding02_CraftedBinaryReaders_RejectOutOfBoundsAndNegativeSizes()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("finding02_readers");

            // 1. 164-byte ELF32 claiming a 32 KB .text section
            byte[] elfOobText = BuildCraftedElf32(shoff: 64, textOff: 52, textSize: 32768);
            string elfOobPath = Path.Combine(scratch.Path, "elf32_oob_text.o");
            File.WriteAllBytes(elfOobPath, elfOobText);
            RunResult r1 = RunExecutable(_fixture.Stage2Exe, ["disasm", elfOobPath]);
            Assert.Equal(1, r1.ExitCode);
            Assert.Equal("prolangc disasm: ELF .text section out of file bounds", r1.StandardError.Trim());

            // 2. ELF32 with huge shoff (0x7FFFFFF0 -> out of file bounds)
            byte[] elfHugeShoff = BuildCraftedElf32(shoff: 0x7FFFFFF0u, textOff: 52, textSize: 4);
            string elfHugePath = Path.Combine(scratch.Path, "elf32_huge_shoff.o");
            File.WriteAllBytes(elfHugePath, elfHugeShoff);
            RunResult r2 = RunExecutable(_fixture.Stage2Exe, ["disasm", elfHugePath]);
            Assert.Equal(1, r2.ExitCode);
            Assert.Equal("prolangc disasm: ELF section header table out of file bounds", r2.StandardError.Trim());

            // 3. PE32+ with negative .text RawSize (0x80000000)
            byte[] peNegSize = BuildCraftedPe64(rawPtr: 0x200, rawSize: 0x80000000u, virtSize: 0x80000000u);
            string peNegPath = Path.Combine(scratch.Path, "pe_neg_size.exe");
            File.WriteAllBytes(peNegPath, peNegSize);
            RunResult r3 = RunExecutable(_fixture.Stage2Exe, ["disasm", peNegPath]);
            Assert.Equal(1, r3.ExitCode);
            Assert.Equal("prolangc disasm: PE .text section out of file bounds", r3.StandardError.Trim());

            // 4. COFF with negative .text RawSize (0x80000000)
            byte[] coffNegSize = BuildCraftedCoff64(rawPtr: 60, rawSize: 0x80000000u);
            string coffNegPath = Path.Combine(scratch.Path, "coff_neg_size.obj");
            File.WriteAllBytes(coffNegPath, coffNegSize);
            RunResult r4 = RunExecutable(_fixture.Stage2Exe, ["disasm", coffNegPath]);
            Assert.Equal(1, r4.ExitCode);
            Assert.Equal("prolangc disasm: COFF .text section out of file bounds", r4.StandardError.Trim());

            // 5. ELF64 with negative .text size (0x80000000)
            byte[] elf64NegSize = BuildCraftedElf64(shoff: 64, textOff: 64, textSize: 0x80000000u);
            string elf64NegPath = Path.Combine(scratch.Path, "elf64_neg_size.o");
            File.WriteAllBytes(elf64NegPath, elf64NegSize);
            RunResult r5 = RunExecutable(_fixture.Stage2Exe, ["disasm", elf64NegPath]);
            Assert.Equal(1, r5.ExitCode);
            Assert.Equal("prolangc disasm: ELF64 .text section out of file bounds", r5.StandardError.Trim());
        }

        [Fact]
        public void Finding03_CompoundAssignment_MatchesReferenceEvaluatesTargetOnceAndWorksOnMips()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("finding03_compound");

            const string diffSource = """
                import "io"

                class Box
                {
                    val: int;
                }

                func main()
                {
                    let a: [int; 3] = [10, 20, 30]
                    a[1] += 5
                    a[2] -= 7
                    let b: Box = Box { val: 100 }
                    b.val += 25
                    b.val -= 10
                    let p: *mut int = &mut a[0]
                    p.* += 4
                    p.* -= 1
                    print("a=" + string(a[0]) + "," + string(a[1]) + "," + string(a[2]) + " b=" + string(b.val))
                }
                """;

            const string expectedOutput = "a=13,25,23 b=115";
            string refOut = CompileAndRunReference(scratch.Path, "compound_ref", diffSource, []);
            Assert.Equal(expectedOutput, refOut);

            string nativeExe = CompileNative(scratch.Path, "compound_nat", diffSource);
            RunResult nativeRun = RunExecutable(nativeExe, []);
            Assert.Equal(0, nativeRun.ExitCode);
            Assert.Equal(expectedOutput, nativeRun.StandardOutput.Trim());

            // Verify target index expression is evaluated exactly once in both reference and native code
            const string onceSource = """
                import "io"

                class Counter
                {
                    calls: int;
                }

                func pick(c: Counter) : int
                {
                    c.calls += 1
                    return 1
                }

                func main()
                {
                    let a: [int; 3] = [10, 20, 30]
                    let c: Counter = Counter { calls: 0 }
                    a[pick(c)] += 7
                    print("v=" + string(a[1]) + " calls=" + string(c.calls))
                }
                """;
            string onceRefOut = CompileAndRunReference(scratch.Path, "compound_once_ref", onceSource, []);
            Assert.Equal("v=27 calls=1", onceRefOut);

            string onceExe = CompileNative(scratch.Path, "compound_once", onceSource);
            RunResult onceRun = RunExecutable(onceExe, []);
            Assert.Equal(0, onceRun.ExitCode);
            Assert.Equal("v=27 calls=1", onceRun.StandardOutput.Trim());

            // Verify MIPS backend compound assignment on index, field, and deref
            string mipsSrcPath = Path.Combine(scratch.Path, "compound_mips.prl");
            File.WriteAllText(mipsSrcPath, """
                struct Pair
                {
                    x: int;
                    y: int;
                }

                func main() : int
                {
                    let a: [int; 2] = [10, 20]
                    a[0] += 5
                    a[1] -= 3
                    let pr: Pair = Pair { x: 40, y: 50 }
                    pr.x += 2
                    pr.y -= 10
                    let ptr: *mut int = &mut a[0]
                    ptr.* += 6
                    return a[0] + a[1] + pr.x + pr.y
                }
                """);
            RunResult mipsRun = RunExecutable(_fixture.Stage2Exe, ["build", mipsSrcPath, "--target", "mips", "--run"]);
            Assert.True(mipsRun.Succeeded, mipsRun.Describe());
            string expectedMipsOut = string.Join(
                Environment.NewLine,
                [
                    $"compiled {mipsSrcPath}: 35 instructions (0 allegrex), 1 symbols, 0 relocs, 0 validation errors",
                    "vm result: $v0=120 (35 steps)",
                ]);
            Assert.Equal(expectedMipsOut, mipsRun.StandardOutput.Trim());
        }

        [Fact]
        public void Finding04_UnaryAndBinaryPrecedence_MatchesReferenceCompiler()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("finding04_prec");

            const string source = """
                import "io"

                func main()
                {
                    let a: int = 3
                    let b: int = 4
                    let r1: int = -a + b
                    let r2: int = -a * b
                    let r3: int = +a + b
                    let r4: bool = !false == true
                    let r5: bool = -3 < 0
                    let r6: bool = 1 < 2 == true
                    print(string(r1) + "," + string(r2) + "," + string(r3) + "," + string(r4) + "," + string(r5) + "," + string(r6))
                }
                """;

            const string expected = "-7,-12,7,True,True,True";
            string refOut = CompileAndRunReference(scratch.Path, "prec_ref", source, []);
            Assert.Equal(expected, refOut);

            string nativeExe = CompileNative(scratch.Path, "prec_nat", source);
            RunResult nativeRun = RunExecutable(nativeExe, []);
            Assert.Equal(0, nativeRun.ExitCode);
            Assert.Equal(expected, nativeRun.StandardOutput.Trim());
        }

        [Fact]
        public void Finding05_Int32AndUint32IntermediateArithmetic_MatchesReferenceCompiler()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("finding05_int32");

            const string source = """
                import "io"

                func main()
                {
                    let a: int = 100000
                    let r1: int = (a * a) / 1000
                    let imax: int = 2147483647
                    let r2: bool = imax + 1 > imax
                    let r3: int = imax + 1
                    let one: int = 1
                    let r4: int = one << 31
                    let r5: int = one << 32
                    let neg: int = -16
                    let r6: int = neg >> 2
                    let u: uint32 = 0x80000000
                    let r7: uint32 = u + u
                    let u0: uint32 = 0
                    let u1: uint32 = 1
                    let r8: uint32 = u0 - u1
                    print(string(r1) + "," + string(r2) + "," + string(r3) + "," + string(r4) + "," + string(r5) + "," + string(r6) + "," + string(r7) + "," + string(r8))
                }
                """;

            const string expected = "1410065,False,-2147483648,-2147483648,1,1073741820,0,4294967295";
            string refOut = CompileAndRunReference(scratch.Path, "int32_ref", source, []);
            Assert.Equal(expected, refOut);

            string nativeExe = CompileNative(scratch.Path, "int32_nat", source);
            RunResult nativeRun = RunExecutable(nativeExe, []);
            Assert.Equal(0, nativeRun.ExitCode);
            Assert.Equal(expected, nativeRun.StandardOutput.Trim());
        }

        [Fact]
        public void Finding06_FrontEndErrors_RejectsAllInvalidConstructsWithExactDiagnostics()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("finding06_frontend");

            AssertBuildRejected(scratch.Path, "undecl_assign", """
                func main() : int
                {
                    ghost = 7
                    return 0
                }
                """, "codegen error: cannot assign to undefined variable 'ghost'");

            AssertBuildRejected(scratch.Path, "unknown_field", """
                struct Acct
                {
                    limit: int;
                }
                func main() : int
                {
                    let acct: Acct = Acct { limit: 10 }
                    acct.limt = 7
                    return acct.limit
                }
                """, "codegen error: unknown field 'limt' on struct/class 'Acct'");

            AssertBuildRejected(scratch.Path, "wrong_argc_func", """
                func add(a: int, b: int) : int
                {
                    return a + b
                }
                func main() : int
                {
                    return add(1)
                }
                """, "codegen error: function 'add' expects 2 argument(s), got 1");

            AssertBuildRejected(scratch.Path, "wrong_argc_method", """
                class Box
                {
                    val: int;
                }
                imp Box
                {
                    func get(self: Box) : int
                    {
                        return self.val
                    }
                }
                func main() : int
                {
                    let b: Box = Box { val: 5 }
                    return b->get(1, 2)
                }
                """, "codegen error: function 'Box__get' expects 1 argument(s), got 3");

            AssertBuildRejected(scratch.Path, "dup_func", """
                func dup() : int { return 1 }
                func dup() : int { return 2 }
                func main() : int { return dup() }
                """, "parse error: line 2: duplicate function 'dup'");

            AssertBuildRejected(scratch.Path, "dup_struct", """
                struct S { x: int; }
                struct S { y: int; }
                func main() : int { return 0 }
                """, "parse error: line 2: duplicate struct/class 'S'");

            AssertBuildRejected(scratch.Path, "dup_enum", """
                enum E { A = 1 }
                enum E { B = 2 }
                func main() : int { return 0 }
                """, "parse error: line 2: duplicate enum 'E'");

            AssertBuildRejected(scratch.Path, "dup_global", """
                global g: int = 1
                global g: int = 2
                func main() : int { return g }
                """, "parse error: line 2: duplicate global 'g'");

            AssertBuildRejected(scratch.Path, "break_outside", """
                func main() : int
                {
                    break
                    return 0
                }
                """, "codegen error: 'break' statement outside of loop");

            AssertBuildRejected(scratch.Path, "continue_outside", """
                func main() : int
                {
                    continue
                    return 0
                }
                """, "codegen error: 'continue' statement outside of loop");

            AssertBuildRejected(scratch.Path, "unknown_asm", """
                func main() : int
                {
                    asm { "bogus_op" }
                    return 0
                }
                """, "codegen error: unsupported inline asm instruction 'bogus_op'");

            AssertBuildRejected(scratch.Path, "array_len_mismatch", """
                func main() : int
                {
                    let a: [int; 3] = [1, 2]
                    return a[0]
                }
                """, "codegen error: fixed array length mismatch: expected 3 element(s), got 2");

            AssertBuildRejected(scratch.Path, "non_assignable", """
                func main() : int
                {
                    (1 + 2) = 3
                    return 0
                }
                """, "parse error: line 3: invalid assignment target");

            AssertBuildRejected(scratch.Path, "unknown_char", """
                func main() : int
                {
                    let x: int = ~1
                    return x
                }
                """, "parse error: line 3: unexpected character '~'");

            AssertBuildRejected(scratch.Path, "unterminated_str", """
                func main() : int
                {
                    let s: string = "unterminated
                    return 0
                }
                """, "parse error: line 3: unterminated string literal");

            AssertBuildRejected(scratch.Path, "unterminated_comment", """
                func main() : int
                {
                    /* never closed
                    return 0
                }
                """, "parse error: line 3: unterminated block comment");

            AssertBuildRejected(scratch.Path, "int_overflow", """
                func main() : int
                {
                    let x: int = 4294967296
                    return x
                }
                """, "parse error: line 3: integer literal overflow '4294967296'");
        }

        [Fact]
        public void Finding07_StackProbes_Large240KbLocalArrayRunsWithoutAccessViolation()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("finding07_chkstk");

            string exePath = CompileNative(scratch.Path, "large_frame", """
                func main() : int
                {
                    let buf: [int; 60000] = [0; 60000]
                    buf[0] = 11
                    buf[30000] = 0
                    buf[59999] = 31
                    return buf[0] + buf[30000] + buf[59999]
                }
                """);

            RunResult run = RunExecutable(exePath, []);
            Assert.Equal(42, run.ExitCode);
            Assert.Equal(string.Empty, run.StandardError);
        }

        [Fact]
        public void Finding08_CommandLineParsing_MatchesReferenceOnWindowsQuotingAnd300Args()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("finding08_argv");

            const string source = """
                import "io"

                func main(args: [string])
                {
                    print("count=" + string(args.len))
                    let i: int = 0
                    while (i < args.len)
                    {
                        print(string(i) + ":[" + args[i] + "]")
                        i = i + 1
                    }
                }
                """;

            const string rawCmdLine = "quo\"te a\\\"b a\\\\\"b a\\\\\\\"b \"hello world\" \"a\"\"b\" \"\" x\\y x\\\\y \"trail\\\\\"";
            string expectedQuoted = string.Join(
                Environment.NewLine,
                [
                    "count=8",
                    "0:[quote a\"b a\\b]",
                    "1:[a\\\"b]",
                    "2:[hello world]",
                    "3:[a\"b]",
                    "4:[]",
                    "5:[x\\y]",
                    "6:[x\\\\y]",
                    "7:[trail\\]",
                ]);

            string refExe = CompileReferenceAppHost(scratch.Path, "argv_ref", source);
            RunResult refQuoted = RunExecutableRawArguments(refExe, rawCmdLine);
            Assert.Equal(0, refQuoted.ExitCode);
            Assert.Equal(expectedQuoted, refQuoted.StandardOutput.Trim());

            string nativeExe = CompileNative(scratch.Path, "argv_nat", source);
            RunResult natQuoted = RunExecutableRawArguments(nativeExe, rawCmdLine);
            Assert.Equal(0, natQuoted.ExitCode);
            Assert.Equal(expectedQuoted, natQuoted.StandardOutput.Trim());

            // 300 arguments (exceeds old hardcoded 128 cap)
            string[] manyArgs = new string[300];
            for (int i = 0; i < manyArgs.Length; i++)
            {
                manyArgs[i] = $"arg{i}";
            }

            string manySource = """
                import "io"

                func main(args: [string])
                {
                    print(string(args.len) + ":" + args[0] + ":" + args[200] + ":" + args[299])
                }
                """;
            const string expectedMany = "300:arg0:arg200:arg299";
            string refManyExe = CompileReferenceAppHost(scratch.Path, "argv_many_ref", manySource);
            RunResult refMany = RunExecutable(refManyExe, manyArgs);
            Assert.Equal(0, refMany.ExitCode);
            Assert.Equal(expectedMany, refMany.StandardOutput.Trim());

            string natManyExe = CompileNative(scratch.Path, "argv_many_nat", manySource);
            RunResult natMany = RunExecutable(natManyExe, manyArgs);
            Assert.Equal(0, natMany.ExitCode);
            Assert.Equal(expectedMany, natMany.StandardOutput.Trim());
        }

        [Fact]
        public void Finding09_IoFailures_ReportExactStderrAndNonZeroExit()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("finding09_io");

            // 1. prolangc-native writing to missing directory must fail non-zero
            string okSrc = Path.Combine(scratch.Path, "ok.prl");
            File.WriteAllText(okSrc, "func main() : int { return 0 }");
            string missingOut = Path.Combine(scratch.Path, "missing_dir_xyz", "out.exe");
            RunResult buildMissing = RunExecutable(_fixture.Stage2Exe, ["build", okSrc, "--target", "x86_64", "--std", _fixture.StdDir, "-o", missingOut]);
            Assert.Equal(1, buildMissing.ExitCode);
            Assert.Equal($"failed to write file: {missingOut}", buildMissing.StandardError.Trim());
            Assert.False(File.Exists(missingOut));

            string readFailExe = CompileNative(scratch.Path, "read_fail", """
                import "fs"
                func main() : int
                {
                    let s: string = readFile("does_not_exist_999.txt")
                    return s.length()
                }
                """);
            RunResult rRead = RunExecutable(readFailExe, []);
            Assert.Equal(1, rRead.ExitCode);
            Assert.Equal("failed to read file: does_not_exist_999.txt", rRead.StandardError.Trim());
        }

        [Fact]
        public void Finding10_NulByteInSource_RejectedIdenticallyInStage1AndStage2()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("finding10_nul");

            string nulSrc = Path.Combine(scratch.Path, "has_nul.prl");
            File.WriteAllBytes(nulSrc, Encoding.ASCII.GetBytes("func main() : int\n{\n    return 0\n}\n\0func extra() : int { return 1 }\n"));
            string out1 = Path.Combine(scratch.Path, "s1.exe");
            string out2 = Path.Combine(scratch.Path, "s2.exe");

            string normPath = nulSrc.Replace('\\', '/');
            string expectedDiag = $"parse error: source file contains NUL byte: {normPath}";

            RunResult r1 = RunExecutable(_fixture.Stage1Exe, ["build", nulSrc, "--target", "x86_64", "--std", _fixture.StdDir, "-o", out1]);
            Assert.Equal(unchecked((int)0xE0434352), r1.ExitCode);
            Assert.Equal(expectedDiag, r1.StandardOutput.Trim());
            Assert.False(File.Exists(out1));

            RunResult r2 = RunExecutable(_fixture.Stage2Exe, ["build", nulSrc, "--target", "x86_64", "--std", _fixture.StdDir, "-o", out2]);
            Assert.Equal(1, r2.ExitCode);
            Assert.Equal(expectedDiag, r2.StandardOutput.Trim());
            Assert.Equal("prolangc build: parsing failed with 1 error(s)", r2.StandardError.Trim());
            Assert.False(File.Exists(out2));
        }

        [Fact]
        public void Finding11_Allocator_RejectsNegativeCountAndSizeOverflow()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("finding11_alloc");

            string negExe = CompileNative(scratch.Path, "neg_alloc", """
                func main() : int
                {
                    let n: int = 0 - 1
                    let s: mut [int] = slice_alloc<int>(n)
                    return s.len
                }
                """);
            RunResult r1 = RunExecutable(negExe, []);
            Assert.Equal(1, r1.ExitCode);
            Assert.Equal("memory allocation failed", r1.StandardError.Trim());

            string ovfExe = CompileNative(scratch.Path, "ovf_alloc", """
                func main() : int
                {
                    let big: int64 = 1
                    big = big << 62
                    let s: mut [int] = slice_alloc<int>(big)
                    return s.len
                }
                """);
            RunResult r2 = RunExecutable(ovfExe, []);
            Assert.Equal(1, r2.ExitCode);
            Assert.Equal("memory allocation failed", r2.StandardError.Trim());
        }

        [Fact]
        public void Finding12_Division_ChecksZeroAndIntMinOverflowAndMatchesReference()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("finding12_div");

            string divZeroExe = CompileNative(scratch.Path, "div_zero", """
                func main() : int
                {
                    let a: int = 10
                    let b: int = 0
                    return a / b
                }
                """);
            RunResult r1 = RunExecutable(divZeroExe, []);
            Assert.Equal(1, r1.ExitCode);
            Assert.Equal("division by zero", r1.StandardError.Trim());

            string modZeroExe = CompileNative(scratch.Path, "mod_zero", """
                func main() : int
                {
                    let a: int = 10
                    let b: int = 0
                    return a % b
                }
                """);
            RunResult r2 = RunExecutable(modZeroExe, []);
            Assert.Equal(1, r2.ExitCode);
            Assert.Equal("division by zero", r2.StandardError.Trim());

            string intMinDivExe = CompileNative(scratch.Path, "intmin_div", """
                func main() : int
                {
                    let a: int = (-2147483647) - 1
                    let b: int = -1
                    return a / b
                }
                """);
            RunResult r3 = RunExecutable(intMinDivExe, []);
            Assert.Equal(1, r3.ExitCode);
            Assert.Equal("arithmetic overflow", r3.StandardError.Trim());

            string intMinModExe = CompileNative(scratch.Path, "intmin_mod", """
                func main() : int
                {
                    let a: int = (-2147483647) - 1
                    let b: int = -1
                    return a % b
                }
                """);
            RunResult r4 = RunExecutable(intMinModExe, []);
            Assert.Equal(1, r4.ExitCode);
            Assert.Equal("arithmetic overflow", r4.StandardError.Trim());

            const string diffSource = """
                import "io"

                func main()
                {
                    let u32a: uint32 = 0xFFFFFFFE
                    let u32b: uint32 = 2
                    let u64z: uint64 = 0
                    let u64o: uint64 = 1
                    let u64two: uint64 = 2
                    let u64max: uint64 = u64z - u64o
                    let u64m2: uint64 = u64z - u64two
                    print(string(u32a / u32b) + "," + string(u32a > u32b) + "," + string(u64max) + "," + string(u64m2 / u64two) + "," + string(u64max > u64o))
                }
                """;
            const string expected = "2147483647,True,18446744073709551615,9223372036854775807,True";
            string refOut = CompileAndRunReference(scratch.Path, "div_diff_ref", diffSource, []);
            Assert.Equal(expected, refOut);

            string natDiffExe = CompileNative(scratch.Path, "div_diff_nat", diffSource);
            RunResult natDiffRun = RunExecutable(natDiffExe, []);
            Assert.Equal(0, natDiffRun.ExitCode);
            Assert.Equal(expected, natDiffRun.StandardOutput.Trim());
        }

        [Fact]
        public void Finding13_PeHardening_SetsAslrHighEntropyNxAndBaseRelocDirectoryDeterministically()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("finding13_pe");

            string srcPath = Path.Combine(scratch.Path, "pe_test.prl");
            File.WriteAllText(srcPath, "global g: int = 42\nfunc main() : int { return g }\n");
            string exe1 = Path.Combine(scratch.Path, "pe1.exe");
            string exe2 = Path.Combine(scratch.Path, "pe2.exe");

            RunResult b1 = RunExecutable(_fixture.Stage2Exe, ["build", srcPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", exe1]);
            Assert.True(b1.Succeeded, b1.Describe());
            RunResult b2 = RunExecutable(_fixture.Stage2Exe, ["build", srcPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", exe2]);
            Assert.True(b2.Succeeded, b2.Describe());

            byte[] pe1 = File.ReadAllBytes(exe1);
            byte[] pe2 = File.ReadAllBytes(exe2);
            Assert.Equal(pe1, pe2);

            int peOff = BinaryPrimitives.ReadInt32LittleEndian(pe1.AsSpan(0x3C, 4));
            ushort coffChars = BinaryPrimitives.ReadUInt16LittleEndian(pe1.AsSpan(peOff + 22, 2));
            Assert.Equal((ushort)0, (ushort)(coffChars & 0x0001)); // RELOCS_STRIPPED must be clear

            int optOff = peOff + 24;
            ushort dllChars = BinaryPrimitives.ReadUInt16LittleEndian(pe1.AsSpan(optOff + 70, 2));
            Assert.Equal((ushort)0x0160, dllChars); // HIGH_ENTROPY_VA | DYNAMIC_BASE | NX_COMPAT

            int dataDirOff = optOff + 112;
            uint baseRelocRva = BinaryPrimitives.ReadUInt32LittleEndian(pe1.AsSpan(dataDirOff + (5 * 8), 4));
            uint baseRelocSize = BinaryPrimitives.ReadUInt32LittleEndian(pe1.AsSpan(dataDirOff + (5 * 8) + 4, 4));
            Assert.True(baseRelocRva > 0);
            Assert.Equal(12u, baseRelocSize);

            RunResult run = RunExecutable(exe1, []);
            Assert.Equal(42, run.ExitCode);
        }

        [Fact]
        public void Finding14_CompilerDos_RejectsDeepNestingAndEmitsCompactRepeatArrayLoop()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("finding14_dos");

            // 1. 20,000 nested parentheses must report nesting depth error instead of crashing
            StringBuilder deep = new StringBuilder();
            deep.AppendLine("func main() : int");
            deep.AppendLine("{");
            deep.Append("    return ");
            deep.Append('(', 20_000);
            deep.Append('1');
            deep.Append(')', 20_000);
            deep.AppendLine();
            deep.AppendLine("}");

            AssertBuildRejected(scratch.Path, "deep_parens", deep.ToString(), "parse error: line 3: maximum nesting depth exceeded");

            // 2. [0; 60000] must emit a compact loop rather than 60,000 inline stores (782 KB)
            string repExe = CompileNative(scratch.Path, "repeat_60k", """
                func main() : int
                {
                    let a: [int; 60000] = [7; 60000]
                    return a[0] + a[59999]
                }
                """);
            long exeSize = new FileInfo(repExe).Length;
            Assert.True(exeSize < 32_768, $"Expected compact PE (< 32 KB) with loop for [7; 60000], got {exeSize} bytes.");

            RunResult run = RunExecutable(repExe, []);
            Assert.Equal(14, run.ExitCode);
        }

        [Fact]
        public void Finding15_LoaderPathNormalization_DeduplicatesDotDotAndCaseAndNormalizesMissingPathError()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("finding15_loader");

            string subDir = Path.Combine(scratch.Path, "sub");
            Directory.CreateDirectory(subDir);

            string modPath = Path.Combine(scratch.Path, "helper_mod.prl");
            File.WriteAllText(modPath, """
                func helper_val() : int
                {
                    return 42
                }
                """);

            string mainPath = Path.Combine(scratch.Path, "main.prl");
            File.WriteAllText(mainPath, """
                import "helper_mod.prl"
                import "./helper_mod.prl"
                import "sub/../helper_mod.prl"
                import "HELPER_MOD.PRL"

                func main() : int
                {
                    return helper_val()
                }
                """);

            string exePath = Path.Combine(scratch.Path, "norm_dedup.exe");
            RunResult buildOk = RunExecutable(_fixture.Stage2Exe, ["build", mainPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", exePath]);
            Assert.True(buildOk.Succeeded, buildOk.Describe());
            RunResult runOk = RunExecutable(exePath, []);
            Assert.Equal(42, runOk.ExitCode);

            // Missing normalized import reports collapsed path and exits non-zero
            string missingMain = Path.Combine(scratch.Path, "missing_main.prl");
            File.WriteAllText(missingMain, """
                import "sub/../nope_mod.prl"
                func main() : int { return 0 }
                """);
            string expectedMissing = $"parse error: import file not found: {Path.Combine(scratch.Path, "nope_mod.prl").Replace('\\', '/')}";
            RunResult buildBad = RunExecutable(_fixture.Stage2Exe, ["build", missingMain, "--target", "x86_64", "--std", _fixture.StdDir, "-o", Path.Combine(scratch.Path, "bad.exe")]);
            Assert.Equal(1, buildBad.ExitCode);
            Assert.Equal(expectedMissing, buildBad.StandardOutput.Trim());
        }

        [Fact]
        public void Ir_MipsGlobalsAndSixtyFourBitIntegers_AreRejectedWithExactErrors()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("ir_mips_rejections");

            AssertMipsBuildRejectedExactSingleLine(scratch.Path, "mips_global", """
                global counter: int = 0

                func main() : int
                {
                    return counter
                }
                """, "codegen error: global variables are not supported on the mips target");

            // Two 64-bit declarations, one diagnostic: the target is reported once, not per use.
            AssertMipsBuildRejectedExactSingleLine(scratch.Path, "mips_wide", """
                func main() : int
                {
                    let big: uint64 = 5
                    let other: int64 = 6
                    return 1
                }
                """, "codegen error: 64-bit integer types are not supported on a 32-bit target");
        }

        [Fact]
        public void Ir_MipsRuntimeTraps_StopTheVmWithExactErrors()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("ir_mips_traps");

            string divPath = Path.Combine(scratch.Path, "trap_div.prl");
            File.WriteAllText(divPath, """
                func divide(a: int, b: int) : int
                {
                    return a / b
                }

                func main() : int
                {
                    return divide(10, 0)
                }
                """);
            RunResult divRun = RunExecutable(_fixture.Stage2Exe, ["build", divPath, "--target", "mips", "--run"]);
            Assert.Equal(1, divRun.ExitCode);
            Assert.Equal("prolangc run: VM error: division by zero", divRun.StandardError.Trim());

            string indexPath = Path.Combine(scratch.Path, "trap_index.prl");
            File.WriteAllText(indexPath, """
                func pick(i: int) : int
                {
                    let xs: [int; 4] = [1, 2, 3, 4]
                    return xs[i]
                }

                func main() : int
                {
                    return pick(4)
                }
                """);
            RunResult indexRun = RunExecutable(_fixture.Stage2Exe, ["build", indexPath, "--target", "mips", "--run"]);
            Assert.Equal(1, indexRun.ExitCode);
            Assert.Equal("prolangc run: VM error: index out of bounds", indexRun.StandardError.Trim());
        }

        [Fact]
        public void Ir_NonLiteralAllegrexExtAndIns_ComputeTheSameFieldsOnMipsAndX64()
        {
            // pos and size arrive as parameters, so neither backend can use the literal-operand
            // instruction form and both go through the shared shift-and-mask lowering.
            const string Source = """
                func field(v: uint32, pos: int, size: int) : uint32
                {
                    return allegrex_ext(v, pos, size)
                }

                func put(v: uint32, bits: uint32, pos: int, size: int) : uint32
                {
                    return allegrex_ins(v, bits, pos, size)
                }

                func main() : int
                {
                    let a: uint32 = field(0xABCD1234, 8, 8)
                    let b: uint32 = field(0xABCD1234, 0, 32)
                    let c: uint32 = put(0xFFFFFFFF, 0, 4, 8)
                    let ok: int = 0
                    if (a == 0x12) { ok = ok + 1 }
                    if (b == 0xABCD1234) { ok = ok + 10 }
                    if (c == 0xFFFFF00F) { ok = ok + 100 }
                    return ok
                }
                """;
            using ScratchDirectory scratch = ScratchDirectory.Create("ir_ext_ins_dynamic");

            string mipsPath = Path.Combine(scratch.Path, "ext_ins_mips.prl");
            File.WriteAllText(mipsPath, Source);
            RunResult mipsRun = RunExecutable(_fixture.Stage2Exe, ["build", mipsPath, "--target", "mips", "--run"]);
            Assert.True(mipsRun.Succeeded, mipsRun.Describe());
            string[] mipsLines = mipsRun.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Trim().Split('\n');
            Assert.Equal(2, mipsLines.Length);
            Assert.Matches(new Regex(@"^vm result: \$v0=111 \(\d+ steps\)$"), mipsLines[1]);

            string exePath = CompileNative(scratch.Path, "ext_ins_x64", Source);
            RunResult x64Run = RunExecutable(exePath, []);
            Assert.Equal(111, x64Run.ExitCode);
            Assert.Equal(string.Empty, x64Run.StandardError);
        }

        [Fact]
        public void PartA_StringLengthHeader_AllProducersReportExactLengthIndexLastCharAndFailOnePast()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("part_a_strings");

            string sampleFile = Path.Combine(scratch.Path, "sample.txt");
            File.WriteAllText(sampleFile, "Hello\nWorld!");
            string emptyFile = Path.Combine(scratch.Path, "empty.txt");
            File.WriteAllText(emptyFile, string.Empty);

            string producersSource = """
                import "io"
                import "fs"

                func main(args: [string])
                {
                    let lit: string = "hello"
                    let lit_empty: string = ""
                    let lit_esc: string = "a\nb\tc"
                    let cat: string = "foo" + "bar!"
                    let base_s: string = "abcdef"
                    let sub: string = base_s.substring(1, 5)
                    let base_s2: string = "abc"
                    let sub_empty: string = base_s2.substring(2, 2)
                    let si: string = string(-12345)
                    let u32z: uint32 = 0
                    let u32o: uint32 = 1
                    let u32v: uint32 = u32z - u32o
                    let su32: string = string(u32v)
                    let u64z: uint64 = 0
                    let u64o: uint64 = 1
                    let u64v: uint64 = u64z - u64o
                    let su64: string = string(u64v)
                    let sb1: string = string(true)
                    let sb2: string = string(false)
                    let sc: string = string('Z')
                    let rf: string = readFile(args[0])
                    let rfb: [uint8] = readFileBytes(args[0])
                    let rf_empty: string = readFile(args[1])
                    let av0: string = args[2]
                    let av_empty: string = args[3]

                    print("lit=" + string(lit.length()) + ":" + string(lit.charCode(lit.length() - 1)))
                    print("lit_empty=" + string(lit_empty.length()))
                    print("lit_esc=" + string(lit_esc.length()) + ":" + string(lit_esc.charCode(lit_esc.length() - 1)))
                    print("cat=" + string(cat.length()) + ":" + string(cat.charCode(cat.length() - 1)) + ":" + cat)
                    print("sub=" + string(sub.length()) + ":" + string(sub.charCode(sub.length() - 1)) + ":" + sub)
                    print("sub_empty=" + string(sub_empty.length()))
                    print("si=" + string(si.length()) + ":" + string(si.charCode(si.length() - 1)) + ":" + si)
                    print("su32=" + string(su32.length()) + ":" + string(su32.charCode(su32.length() - 1)) + ":" + su32)
                    print("su64=" + string(su64.length()) + ":" + string(su64.charCode(su64.length() - 1)) + ":" + su64)
                    print("sb=" + string(sb1.length()) + ":" + string(sb1.charCode(3)) + "," + string(sb2.length()) + ":" + string(sb2.charCode(4)))
                    print("sc=" + string(sc.length()) + ":" + string(sc.charCode(0)))
                    print("rf=" + string(rf.length()) + ":" + string(rfb.len) + ":" + string(rf.charCode(rf.length() - 1)))
                    print("rf_empty=" + string(rf_empty.length()))
                    print("av0=" + string(av0.length()) + ":" + string(av0.charCode(av0.length() - 1)) + ":" + av0)
                    print("av_empty=" + string(av_empty.length()))
                }
                """;

            string[] runArgs = [sampleFile, emptyFile, "hello world", ""];
            string expectedOut = string.Join(
                Environment.NewLine,
                [
                    "lit=5:111",
                    "lit_empty=0",
                    "lit_esc=5:99",
                    "cat=7:33:foobar!",
                    "sub=4:101:bcde",
                    "sub_empty=0",
                    "si=6:53:-12345",
                    "su32=10:53:4294967295",
                    "su64=20:53:18446744073709551615",
                    "sb=4:101,5:101",
                    "sc=1:90",
                    "rf=12:12:33",
                    "rf_empty=0",
                    "av0=11:100:hello world",
                    "av_empty=0",
                ]);

            string refOut = CompileAndRunReference(scratch.Path, "str_prod_ref", producersSource, runArgs);
            Assert.Equal(expectedOut, refOut);

            string natExe = CompileNative(scratch.Path, "str_prod_nat", producersSource);
            RunResult natRun = RunExecutable(natExe, runArgs);
            Assert.Equal(0, natRun.ExitCode);
            Assert.Equal(expectedOut, natRun.StandardOutput.Trim());
            Assert.Equal(string.Empty, natRun.StandardError);

            string oobSource = """
                import "fs"

                func main(args: [string]) : int
                {
                    let which: string = args[0]
                    if (which == "lit") { let s: string = "abc"; return s.charCode(3) }
                    if (which == "cat") { let s: string = "ab" + "cd"; return s.charCode(4) }
                    if (which == "sub") { let s: string = "abcdef".substring(1, 4); return s.charCode(3) }
                    if (which == "int") { let s: string = string(99); return s.charCode(2) }
                    if (which == "char") { let s: string = string('A'); return s.charCode(1) }
                    if (which == "bool") { let s: string = string(true); return s.charCode(4) }
                    if (which == "rf") { let s: string = readFile(args[1]); return s.charCode(12) }
                    if (which == "argv") { let s: string = args[2]; return s.charCode(5) }
                    if (which == "substr_oob") { let s: string = "ab" + "cd"; let t: string = s.substring(0, 5); return t.length() }
                    return 0
                }
                """;
            string oobExe = CompileNative(scratch.Path, "str_oob_nat", oobSource);
            foreach (string kind in new string[] { "lit", "cat", "sub", "int", "char", "bool", "rf", "argv" })
            {
                RunResult oobRun = RunExecutable(oobExe, [kind, sampleFile, "12345"]);
                Assert.Equal(1, oobRun.ExitCode);
                Assert.Equal("string index out of bounds", oobRun.StandardError.Trim());
            }

            RunResult subOobRun = RunExecutable(oobExe, ["substr_oob", sampleFile, "12345"]);
            Assert.Equal(1, subOobRun.ExitCode);
            Assert.Equal("substring bounds out of range", subOobRun.StandardError.Trim());

            string externStrExe = CompileNative(scratch.Path, "str_extern_nat", """
                import "io"

                @[extern(lib = "kernel32.dll", symbol = "GetCommandLineA")]
                extern func win_get_cmdline() : string

                func main(args: [string]) : int
                {
                    let cmd: string = win_get_cmdline()
                    let n: int = cmd.length()
                    let tag: string = args[0]
                    if (tag == "oob")
                    {
                        return cmd.charCode(n)
                    }
                    let tail: string = cmd.substring(n - tag.length(), n)
                    print(string(tail == tag) + ":" + string(cmd.charCode(n - 1)))
                    return 0
                }
                """);
            RunResult extOk = RunExecutable(externStrExe, ["MARKER_XYZ"]);
            Assert.Equal(0, extOk.ExitCode);
            Assert.Equal("True:90", extOk.StandardOutput.Trim());
            Assert.Equal(string.Empty, extOk.StandardError);

            RunResult extOob = RunExecutable(externStrExe, ["oob"]);
            Assert.Equal(1, extOob.ExitCode);
            Assert.Equal("string index out of bounds", extOob.StandardError.Trim());
        }

        [Fact]
        public void PartB_FlatOperatorChains_3000And100000TermsCompileAndRunInBothStages()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("part_b_flat_ops");

            foreach (int terms in new int[] { 3_000, 100_000 })
            {
                StringBuilder expr = new StringBuilder(terms * 4);
                for (int i = 0; i < terms; i++)
                {
                    if (i > 0)
                    {
                        expr.Append(" + ");
                    }

                    expr.Append('1');
                }

                string src = $$"""
                    import "io"

                    func main()
                    {
                        let x: int = {{expr}}
                        print(string(x))
                    }
                    """;
                string srcPath = Path.Combine(scratch.Path, $"flat_{terms}.prl");
                File.WriteAllText(srcPath, src);

                string exe1 = Path.Combine(scratch.Path, $"flat_{terms}_s1.exe");
                RunResult b1 = RunExecutable(_fixture.Stage1Exe, ["build", srcPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", exe1]);
                Assert.True(b1.Succeeded, b1.Describe());
                RunResult r1 = RunExecutable(exe1, []);
                Assert.Equal(0, r1.ExitCode);
                Assert.Equal(terms.ToString(), r1.StandardOutput.Trim());

                string exe2 = Path.Combine(scratch.Path, $"flat_{terms}_s2.exe");
                RunResult b2 = RunExecutable(_fixture.Stage2Exe, ["build", srcPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", exe2]);
                Assert.True(b2.Succeeded, b2.Describe());
                RunResult r2 = RunExecutable(exe2, []);
                Assert.Equal(0, r2.ExitCode);
                Assert.Equal(terms.ToString(), r2.StandardOutput.Trim());
            }
        }

        [Fact]
        public void PartB_HostileNesting_EmitsExactlyOneDiagnosticInBothStages()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("part_b_hostile");

            StringBuilder parens = new StringBuilder();
            parens.AppendLine("func main() : int");
            parens.AppendLine("{");
            parens.Append("    return ");
            parens.Append('(', 20_000);
            parens.Append('1');
            parens.Append(')', 20_000);
            parens.AppendLine();
            parens.AppendLine("}");

            AssertBuildRejectedBothStagesExactSingleLine(
                scratch.Path,
                "hostile_parens",
                parens.ToString(),
                "parse error: line 3: maximum nesting depth exceeded");

            StringBuilder braces = new StringBuilder();
            braces.AppendLine("func main() : int");
            braces.AppendLine("{");
            braces.Append('{', 20_000);
            braces.Append("return 1");
            braces.Append('}', 20_000);
            braces.AppendLine();
            braces.AppendLine("}");

            AssertBuildRejectedBothStagesExactSingleLine(
                scratch.Path,
                "hostile_braces",
                braces.ToString(),
                "parse error: line 3: maximum nesting depth exceeded");

            StringBuilder elif100k = new StringBuilder();
            elif100k.AppendLine("func main() : int");
            elif100k.AppendLine("{");
            elif100k.AppendLine("    let x: int = 0");
            elif100k.AppendLine("    if (x == 0) { return 0 }");
            for (int i = 1; i < 100_000; i++)
            {
                elif100k.Append("    else if (x == ");
                elif100k.Append(i);
                elif100k.Append(") { return ");
                elif100k.Append(i);
                elif100k.AppendLine(" }");
            }

            elif100k.AppendLine("    return 1");
            elif100k.AppendLine("}");

            AssertBuildRejectedBothStagesExactSingleLine(
                scratch.Path,
                "hostile_elif_100k",
                elif100k.ToString(),
                "parse error: line 4100: too many 'else if' arms (limit 4096)");
        }

        [Fact]
        public void PartB_ValidDeepPrograms_ElseIf500AndNestedIf40Parens60CompileAndRunInBothStages()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("part_b_valid");

            StringBuilder elif500 = new StringBuilder();
            elif500.AppendLine("import \"io\"");
            elif500.AppendLine("func pick(n: int) : int");
            elif500.AppendLine("{");
            elif500.AppendLine("    if (n == 0) { return 0 }");
            for (int i = 1; i < 500; i++)
            {
                elif500.Append("    else if (n == ");
                elif500.Append(i);
                elif500.Append(") { return ");
                elif500.Append(i);
                elif500.AppendLine(" }");
            }

            elif500.AppendLine("    return -1");
            elif500.AppendLine("}");
            elif500.AppendLine("func main()");
            elif500.AppendLine("{");
            elif500.AppendLine("    print(string(pick(0)) + \",\" + string(pick(124)) + \",\" + string(pick(499)))");
            elif500.AppendLine("}");

            const string expectedElif = "0,124,499";
            string elifSrc = elif500.ToString();
            Assert.Equal(expectedElif, CompileAndRunReference(scratch.Path, "elif500_ref", elifSrc, []));

            string elifPath = Path.Combine(scratch.Path, "elif500.prl");
            File.WriteAllText(elifPath, elifSrc);

            string elifS1 = Path.Combine(scratch.Path, "elif500_s1.exe");
            RunResult b1 = RunExecutable(_fixture.Stage1Exe, ["build", elifPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", elifS1]);
            Assert.True(b1.Succeeded, b1.Describe());
            RunResult r1 = RunExecutable(elifS1, []);
            Assert.Equal(0, r1.ExitCode);
            Assert.Equal(expectedElif, r1.StandardOutput.Trim());

            string elifS2 = Path.Combine(scratch.Path, "elif500_s2.exe");
            RunResult b2 = RunExecutable(_fixture.Stage2Exe, ["build", elifPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", elifS2]);
            Assert.True(b2.Succeeded, b2.Describe());
            RunResult r2 = RunExecutable(elifS2, []);
            Assert.Equal(0, r2.ExitCode);
            Assert.Equal(expectedElif, r2.StandardOutput.Trim());

            StringBuilder nested = new StringBuilder();
            nested.AppendLine("import \"io\"");
            nested.AppendLine("func main()");
            nested.AppendLine("{");
            nested.AppendLine("    let x: int = 1");
            for (int i = 0; i < 40; i++)
            {
                nested.AppendLine("    if (x > 0) {");
            }

            nested.Append("    x = ");
            nested.Append('(', 60);
            nested.Append("x + 41");
            nested.Append(')', 60);
            nested.AppendLine();
            for (int i = 0; i < 40; i++)
            {
                nested.AppendLine("    }");
            }

            nested.AppendLine("    print(string(x))");
            nested.AppendLine("}");

            string nestedSrc = nested.ToString();
            Assert.Equal("42", CompileAndRunReference(scratch.Path, "nested_ref", nestedSrc, []));

            string nestedPath = Path.Combine(scratch.Path, "nested_40_60.prl");
            File.WriteAllText(nestedPath, nestedSrc);

            string nestedS1 = Path.Combine(scratch.Path, "nested_s1.exe");
            RunResult nb1 = RunExecutable(_fixture.Stage1Exe, ["build", nestedPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", nestedS1]);
            Assert.True(nb1.Succeeded, nb1.Describe());
            RunResult nr1 = RunExecutable(nestedS1, []);
            Assert.Equal(0, nr1.ExitCode);
            Assert.Equal("42", nr1.StandardOutput.Trim());

            string nestedS2 = Path.Combine(scratch.Path, "nested_s2.exe");
            RunResult nb2 = RunExecutable(_fixture.Stage2Exe, ["build", nestedPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", nestedS2]);
            Assert.True(nb2.Succeeded, nb2.Describe());
            RunResult nr2 = RunExecutable(nestedS2, []);
            Assert.Equal(0, nr2.ExitCode);
            Assert.Equal("42", nr2.StandardOutput.Trim());
        }

        [Fact]
        public void PartC_Exact4096ByteFrame_ProbesStackWhileSmallFrameElidesChkstk()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("part_c_chkstk");

            // probe() keeps one callee-saved register (8 bytes) below the array, so a 4088-byte
            // array makes the frame exactly one page and a 4072-byte array stops 16 bytes short.
            (int probed4096, int unprobed4096) = BuildAndCountFramePrologues(scratch.Path, "chkstk_4096", 4088, 4096);
            Assert.Equal(1, probed4096);
            Assert.Equal(0, unprobed4096);

            (int probed4080, int unprobed4080) = BuildAndCountFramePrologues(scratch.Path, "chkstk_4080", 4072, 4080);
            Assert.Equal(0, probed4080);
            Assert.Equal(1, unprobed4080);
        }

        [Fact]
        public void PartD_ClassEquality_RejectedForEqAndNeqWhileNullComparisonMatchesReference()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("part_d_class_eq");

            AssertBuildRejectedExactSingleLine(scratch.Path, "class_eq", """
                class Node
                {
                    v: int;
                }
                func main() : int
                {
                    let a: Node = Node { v: 1 }
                    let b: Node = Node { v: 1 }
                    if (a == b) { return 1 }
                    return 0
                }
                """, "codegen error: Binary operator '==' is not defined for types Node and Node");

            AssertBuildRejectedExactSingleLine(scratch.Path, "class_neq", """
                class Node
                {
                    v: int;
                }
                func main() : int
                {
                    let a: Node = Node { v: 1 }
                    let b: Node = Node { v: 1 }
                    if (a != b) { return 1 }
                    return 0
                }
                """, "codegen error: Binary operator '!=' is not defined for types Node and Node");

            const string nullCmpSource = """
                import "io"

                class Node
                {
                    v: int;
                }

                func main()
                {
                    let a: Node = Node { v: 7 }
                    let b: Node = null
                    print(string(a != null) + "," + string(b == null))
                }
                """;
            Assert.Equal("True,True", CompileAndRunReference(scratch.Path, "class_null_ref", nullCmpSource, []));
            string natExe = CompileNative(scratch.Path, "class_null_nat", nullCmpSource);
            RunResult run = RunExecutable(natExe, []);
            Assert.Equal(0, run.ExitCode);
            Assert.Equal("True,True", run.StandardOutput.Trim());
        }

        [Fact]
        public void PartD_KindMismatches_RejectedInInitialisersAssignmentsCallsAndReturns()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("part_d_kinds");

            AssertBuildRejectedExactSingleLine(scratch.Path, "init_int_str", """
                func main() : int
                {
                    let a: int = "text"
                    return a
                }
                """, "codegen error: type mismatch in initializer: expected 'int', got 'string'");

            AssertBuildRejectedExactSingleLine(scratch.Path, "init_str_int", """
                func main() : int
                {
                    let s: string = 42
                    return s.length()
                }
                """, "codegen error: type mismatch in initializer: expected 'string', got 'int'");

            AssertBuildRejectedExactSingleLine(scratch.Path, "init_bool_str", """
                func main() : int
                {
                    let b: bool = "yes"
                    if (b) { return 1 }
                    return 0
                }
                """, "codegen error: type mismatch in initializer: expected 'bool', got 'string'");

            AssertBuildRejectedExactSingleLine(scratch.Path, "init_char_str", """
                func main() : int
                {
                    let c: char = "a"
                    return c
                }
                """, "codegen error: type mismatch in initializer: expected 'char', got 'string'");

            AssertBuildRejectedExactSingleLine(scratch.Path, "init_int_struct", """
                struct Pt { x: int; }
                func main() : int
                {
                    let p: Pt = Pt { x: 1 }
                    let a: int = p
                    return a
                }
                """, "codegen error: type mismatch in initializer: expected 'int', got 'Pt'");

            AssertBuildRejectedExactSingleLine(scratch.Path, "init_struct_int", """
                struct Pt { x: int; }
                func main() : int
                {
                    let p: Pt = 5
                    return p.x
                }
                """, "codegen error: type mismatch in initializer: expected 'Pt', got 'int'");

            AssertBuildRejectedExactSingleLine(scratch.Path, "init_diff_struct", """
                struct A { x: int; }
                struct B { x: int; }
                func main() : int
                {
                    let a: A = A { x: 1 }
                    let b: B = a
                    return b.x
                }
                """, "codegen error: type mismatch in initializer: expected 'B', got 'A'");

            AssertBuildRejectedExactSingleLine(scratch.Path, "assign_str_to_int", """
                func main() : int
                {
                    let a: int = 1
                    a = "nope"
                    return a
                }
                """, "codegen error: type mismatch in assignment: expected 'int', got 'string'");

            AssertBuildRejectedExactSingleLine(scratch.Path, "call_arg_str_for_int", """
                func take(x: int) : int { return x }
                func main() : int
                {
                    return take("hi")
                }
                """, "codegen error: type mismatch in call to 'take': expected 'int', got 'string'");

            AssertBuildRejectedExactSingleLine(scratch.Path, "call_arg_diff_class", """
                class A { x: int; }
                class B { x: int; }
                func take_b(b: B) : int { return b.x }
                func main() : int
                {
                    let a: A = A { x: 1 }
                    return take_b(a)
                }
                """, "codegen error: type mismatch in call to 'take_b': expected 'B', got 'A'");

            AssertBuildRejectedExactSingleLine(scratch.Path, "ret_str_for_int", """
                func f() : int
                {
                    return "hi"
                }
                func main() : int { return f() }
                """, "codegen error: type mismatch in return statement: expected 'int', got 'string'");

            AssertBuildRejectedExactSingleLine(scratch.Path, "ret_int_for_str", """
                func f() : string
                {
                    return 42
                }
                func main() : int { return f().length() }
                """, "codegen error: type mismatch in return statement: expected 'string', got 'int'");

            AssertBuildRejectedExactSingleLine(scratch.Path, "ret_val_in_void", """
                func f()
                {
                    return 1
                }
                func main() : int { f(); return 0 }
                """, "codegen error: cannot return a value from void function");
        }

        [Fact]
        public void PartD_MipsUnknownStructField_RejectedForReadAndWrite()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("part_d_mips_field");

            AssertMipsBuildRejectedExactSingleLine(scratch.Path, "mips_field_write", """
                struct Pair
                {
                    x: int;
                    y: int;
                }
                func main() : int
                {
                    let a: Pair = Pair { x: 1, y: 2 }
                    a.z = 7
                    return a.x
                }
                """, "codegen error: unknown field 'z' on struct/class 'Pair'");

            AssertMipsBuildRejectedExactSingleLine(scratch.Path, "mips_field_read", """
                struct Pair
                {
                    x: int;
                    y: int;
                }
                func main() : int
                {
                    let a: Pair = Pair { x: 1, y: 2 }
                    return a.z
                }
                """, "codegen error: unknown field 'z' on struct/class 'Pair'");
        }

        [Fact]
        public void PartD_UnknownTypeName_RejectedOnBothX64AndMips()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("part_d_unknown_type");

            const string letUnknown = """
                func main() : int
                {
                    let a: Widget = 1
                    return 0
                }
                """;
            AssertBuildRejectedExactSingleLine(scratch.Path, "unk_x64_let", letUnknown, "codegen error: unknown type 'Widget'");
            AssertMipsBuildRejectedExactSingleLine(scratch.Path, "unk_mips_let", letUnknown, "codegen error: unknown type 'Widget'");

            const string paramUnknown = """
                func f(w: Widget) : int { return 0 }
                func main() : int { return 0 }
                """;
            AssertBuildRejectedExactSingleLine(scratch.Path, "unk_x64_param", paramUnknown, "codegen error: unknown type 'Widget'");
            AssertMipsBuildRejectedExactSingleLine(scratch.Path, "unk_mips_param", paramUnknown, "codegen error: unknown type 'Widget'");

            const string retUnknown = """
                func f() : Widget { return 0 }
                func main() : int { return 0 }
                """;
            AssertBuildRejectedExactSingleLine(scratch.Path, "unk_x64_ret", retUnknown, "codegen error: unknown type 'Widget'");
            AssertMipsBuildRejectedExactSingleLine(scratch.Path, "unk_mips_ret", retUnknown, "codegen error: unknown type 'Widget'");

            const string fieldUnknown = """
                struct Holder { w: Widget; }
                func main() : int { return 0 }
                """;
            AssertBuildRejectedExactSingleLine(scratch.Path, "unk_x64_field", fieldUnknown, "codegen error: unknown type 'Widget'");
            AssertMipsBuildRejectedExactSingleLine(scratch.Path, "unk_mips_field", fieldUnknown, "codegen error: unknown type 'Widget'");
        }

        [Fact]
        public void RawString_MatchesReferenceOnLfAndCrLfSources_AndStage1EqualsStage2()
        {
            // The literal below is written with explicit line breaks so the same program can be
            // saved with LF and with CRLF endings: both must mean the same text.
            string[] lines =
            [
                "import \"io\"",
                "",
                "func main()",
                "{",
                "    let text: string = \"\"\"",
                "        one \"two\" \\n C:\\dir\\",
                "          indented",
                "",
                "        last",
                "        \"\"\"",
                "    print(text.length())",
                "    print(text)",
                "    let empty: string = \"\"\"",
                "        \"\"\"",
                "    print(empty.length())",
                "    print(\"\"\"",
                "        argument",
                "        \"\"\" + \"!\")",
                "}",
                "",
            ];
            string expected = string.Join("\n", "37", "one \"two\" \\n C:\\dir\\", "  indented", "", "last", "0", "argument!");

            using ScratchDirectory scratch = ScratchDirectory.Create("raw_string");
            foreach ((string name, string newline) in new[] { ("raw_lf", "\n"), ("raw_crlf", "\r\n") })
            {
                string source = string.Join(newline, lines);

                string refOut = CompileAndRunReference(scratch.Path, name + "_ref", source, []);
                Assert.Equal(expected, refOut.Replace("\r\n", "\n", StringComparison.Ordinal).Trim());

                string srcPath = Path.Combine(scratch.Path, name + ".prl");
                File.WriteAllText(srcPath, source);
                string stage1Out = Path.Combine(scratch.Path, name + "_s1.exe");
                string stage2Out = Path.Combine(scratch.Path, name + "_s2.exe");
                RunResult build1 = RunExecutable(_fixture.Stage1Exe, ["build", srcPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", stage1Out]);
                Assert.True(build1.Succeeded, build1.Describe());
                RunResult build2 = RunExecutable(_fixture.Stage2Exe, ["build", srcPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", stage2Out]);
                Assert.True(build2.Succeeded, build2.Describe());
                Assert.Equal(File.ReadAllBytes(stage2Out), File.ReadAllBytes(stage1Out));

                RunResult run = RunExecutable(stage2Out, []);
                Assert.True(run.Succeeded, run.Describe());
                Assert.Equal(expected, run.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Trim());
            }
        }

        [Fact]
        public void RawString_UnterminatedAndMisindented_RejectedWithExactErrorInBothStages()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("raw_string_errors");

            AssertBuildRejectedBothStagesExactSingleLine(scratch.Path, "raw_unterminated",
                "global text: string = \"\"\"\n    never closed\n",
                "parse error: line 1: unterminated raw string literal: '\"\"\"' has no closing '\"\"\"' at the start of a later line");

            AssertBuildRejectedBothStagesExactSingleLine(scratch.Path, "raw_misindented",
                "func main()\n{\n    let text: string = \"\"\"\n        ok\n      short\n        \"\"\"\n}\n",
                "parse error: line 5: raw string line does not start with the whitespace before the closing '\"\"\"'");
        }

        [Fact]
        public void Round3_B1_UnsignedArithmeticAndComparisons_MatchReferenceOnX64AndWorkOnMips()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("round3_b1_unsigned");

            const string source = """
                import "io"

                func main()
                {
                    let a: uint32 = 0xF0000000
                    let b: uint32 = 16
                    let e: uint8 = 200
                    let f: uint8 = 100
                    let u16a: uint16 = 50000
                    let u16b: uint16 = 10000
                    let hi: uint64 = 1000000000
                    let u64a: uint64 = hi * hi * 10
                    let u64b: uint64 = 16

                    print(string(a / b) + " " + string(a % 7) + " " + string(a > b) + " " + string(a < b) + " " + string(a >= b) + " " + string(a <= b) + " " + string(e > f))
                    print(string(u16a / u16b) + " " + string(u16a % 7) + " " + string(u16a > u16b) + " " + string(u16a < u16b) + " " + string(u16a >= u16b) + " " + string(u16a <= u16b))
                    print(string(u64a / u64b) + " " + string(u64a % 7) + " " + string(u64a > u64b) + " " + string(u64a < u64b) + " " + string(u64a >= u64b) + " " + string(u64a <= u64b))
                }
                """;

            string expected = string.Join("\n",
            [
                "251658240 2 True False True False True",
                "5 6 True False True False",
                "625000000000000000 3 True False True False",
            ]);

            string refOut = CompileAndRunReference(scratch.Path, "b1_ref", source, []).Replace("\r\n", "\n", StringComparison.Ordinal);
            Assert.Equal(expected, refOut);

            string nativeExe = CompileNative(scratch.Path, "b1_nat", source);
            RunResult nativeRun = RunExecutable(nativeExe, []);
            Assert.Equal(0, nativeRun.ExitCode);
            Assert.Equal(expected, nativeRun.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Trim());

            // Unsigned division by zero must still fail with exact stderr and exit 1
            string divZeroExe = CompileNative(scratch.Path, "b1_u32_div0", """
                func main() : int
                {
                    let a: uint32 = 0xF0000000
                    let z: uint32 = 0
                    let r: uint32 = a / z
                    return r
                }
                """);
            RunResult divZeroRun = RunExecutable(divZeroExe, []);
            Assert.Equal(1, divZeroRun.ExitCode);
            Assert.Equal("division by zero", divZeroRun.StandardError.Trim());

            // MIPS unsigned divu / sltu
            string mipsSrcPath = Path.Combine(scratch.Path, "b1_mips.prl");
            File.WriteAllText(mipsSrcPath, """
                func main() : int
                {
                    let a: uint32 = 0xF0000000
                    let b: uint32 = 16
                    let q: uint32 = a / b
                    let r: uint32 = a % 7
                    let gt: int = 0
                    if (a > b) { gt = 1 }
                    let lt: int = 0
                    if (a < b) { lt = 1 }
                    let ge: int = 0
                    if (a >= b) { ge = 1 }
                    let le: int = 0
                    if (a <= b) { le = 1 }
                    return q + r + gt * 10 + lt * 100 + ge * 1000 + le * 10000
                }
                """);
            RunResult mipsRun = RunExecutable(_fixture.Stage2Exe, ["build", mipsSrcPath, "--target", "mips", "--run"]);
            Assert.True(mipsRun.Succeeded, mipsRun.Describe());
            string[] mipsLines = mipsRun.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Trim().Split('\n');
            Assert.Equal(2, mipsLines.Length);
            Assert.Matches(new Regex(@"^vm result: \$v0=251659252 \(\d+ steps\)$"), mipsLines[1]);

            RunResult mipsDisasm = RunExecutable(_fixture.Stage2Exe, ["build", mipsSrcPath, "--target", "mips", "--disasm"]);
            Assert.True(mipsDisasm.Succeeded, mipsDisasm.Describe());
            Assert.Contains("divu ", mipsDisasm.StandardOutput, StringComparison.Ordinal);
            Assert.Contains("sltu ", mipsDisasm.StandardOutput, StringComparison.Ordinal);
        }

        [Fact]
        public void Round3_B2_StringConcatAndPlusEquals_MatchReferenceAndRejectUnsupportedScalars()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("round3_b2_strcat");

            const string validSource = """
                import "io"

                class Holder
                {
                    s: string;
                }

                func main()
                {
                    let n: int = 5
                    let neg: int = -12
                    let b: bool = true
                    let bf: bool = false
                    let c: char = 'z'
                    let s: string = "n"
                    s += 7
                    s += b
                    s += c
                    let h: Holder = Holder { s: "f:" }
                    h.s += 99
                    let arr: [string; 1] = ["i:"]
                    arr[0] += 'A'

                    print(("n=" + n) + "|" + (n + "=n") + "|" + ("neg=" + neg) + "|" + ("b=" + b) + "|" + (bf + "=bf") + "|" + ("c=" + c) + "|" + (c + "=c") + "|" + s + "|" + h.s + "|" + arr[0])
                }
                """;

            const string expected = "n=5|5=n|neg=-12|b=True|False=bf|c=z|z=c|n7Truez|f:99|i:A";
            string refOut = CompileAndRunReference(scratch.Path, "b2_ref", validSource, []);
            Assert.Equal(expected, refOut);

            string nativeExe = CompileNative(scratch.Path, "b2_nat", validSource);
            RunResult nativeRun = RunExecutable(nativeExe, []);
            Assert.Equal(0, nativeRun.ExitCode);
            Assert.Equal(expected, nativeRun.StandardOutput.Trim());

            string[] rejectedTypes = ["int8", "uint8", "int16", "uint16", "uint32", "int64", "uint64"];
            foreach (string ty in rejectedTypes)
            {
                AssertBuildRejectedExactSingleLine(scratch.Path, "b2_rej_r_" + ty, $$"""
                    func main() : int
                    {
                        let v: {{ty}} = 5
                        let s: string = "x=" + v
                        return s.length()
                    }
                    """, $"codegen error: binary operator '+' is not defined for types 'string' and '{ty}'");

                AssertBuildRejectedExactSingleLine(scratch.Path, "b2_rej_l_" + ty, $$"""
                    func main() : int
                    {
                        let v: {{ty}} = 5
                        let s: string = v + "=x"
                        return s.length()
                    }
                    """, $"codegen error: binary operator '+' is not defined for types '{ty}' and 'string'");

                AssertBuildRejectedExactSingleLine(scratch.Path, "b2_rej_pe_" + ty, $$"""
                    func main() : int
                    {
                        let v: {{ty}} = 5
                        let s: string = "x="
                        s += v
                        return s.length()
                    }
                    """, $"codegen error: binary operator '+=' is not defined for types 'string' and '{ty}'");
            }
        }

        [Fact]
        public void Round3_B3_MipsKindChecks_RejectMismatchesWithSameDiagnosticsAsX64()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("round3_b3_mips_kinds");

            AssertMipsBuildRejectedExactSingleLine(scratch.Path, "mips_let_str_for_int", """
                func main() : int
                {
                    let a: int = "text"
                    return a
                }
                """, "codegen error: type mismatch in initializer: expected 'int', got 'string'");

            AssertMipsBuildRejectedExactSingleLine(scratch.Path, "mips_assign_str_for_int", """
                func main() : int
                {
                    let a: int = 1
                    a = "nope"
                    return a
                }
                """, "codegen error: type mismatch in assignment: expected 'int', got 'string'");

            AssertMipsBuildRejectedExactSingleLine(scratch.Path, "mips_call_str_for_int", """
                func take(x: int) : int { return x }
                func main() : int
                {
                    return take("hi")
                }
                """, "codegen error: type mismatch in call to 'take': expected 'int', got 'string'");

            AssertMipsBuildRejectedExactSingleLine(scratch.Path, "mips_call_diff_struct", """
                struct A { x: int; }
                struct B { x: int; }
                func take_b(b: B) : int { return b.x }
                func main() : int
                {
                    let a: A = A { x: 1 }
                    return take_b(a)
                }
                """, "codegen error: type mismatch in call to 'take_b': expected 'B', got 'A'");

            AssertMipsBuildRejectedExactSingleLine(scratch.Path, "mips_ret_str_for_int", """
                func f() : int
                {
                    return "hi"
                }
                func main() : int { return f() }
                """, "codegen error: type mismatch in return statement: expected 'int', got 'string'");

            AssertMipsBuildRejectedExactSingleLine(scratch.Path, "mips_ret_int_for_str", """
                func f() : string
                {
                    return 42
                }
                func main() : int { return 0 }
                """, "codegen error: type mismatch in return statement: expected 'string', got 'int'");

            AssertMipsBuildRejectedExactSingleLine(scratch.Path, "mips_ret_val_in_void", """
                func f()
                {
                    return 1
                }
                func main() : int { f(); return 0 }
                """, "codegen error: cannot return a value from void function");
        }

        [Fact]
        public void Round3_B4_Int8ImplementedOnX64AndMips_AndUnsupportedReferenceTypesReportClearMessage()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("round3_b4_int8");

            const string int8Source = """
                import "io"

                struct Box8
                {
                    v: int8;
                }

                func wrap8(x: int8) : int8
                {
                    return x
                }

                func main()
                {
                    let a: int8 = 100
                    let b: int8 = 100
                    let c: int8 = a + b
                    let arr: [int8; 3] = [100, -56, -128]
                    let bx: Box8 = Box8 { v: -120 }
                    let p: *mut int8 = &mut arr[0]
                    p.* = 200
                    let w: int8 = wrap8(200)
                    print(string(c) + " " + string(arr[0]) + " " + string(arr[1]) + " " + string(arr[2]) + " " + string(bx.v) + " " + string(w))
                }
                """;

            const string expected = "-56 -56 -56 -128 -120 -56";
            string refOut = CompileAndRunReference(scratch.Path, "b4_ref", int8Source, []);
            Assert.Equal(expected, refOut);

            string nativeExe = CompileNative(scratch.Path, "b4_nat", int8Source);
            RunResult nativeRun = RunExecutable(nativeExe, []);
            Assert.Equal(0, nativeRun.ExitCode);
            Assert.Equal(expected, nativeRun.StandardOutput.Trim());

            string mipsSrcPath = Path.Combine(scratch.Path, "b4_mips.prl");
            File.WriteAllText(mipsSrcPath, """
                struct Box8
                {
                    v: int8;
                }

                func wrap8(x: int8) : int8
                {
                    return x
                }

                func main() : int
                {
                    let a: int8 = 100
                    let b: int8 = 100
                    let c: int8 = a + b
                    let arr: [int8; 2] = [100, -10]
                    let p: *mut int8 = &mut arr[0]
                    p.* = 200
                    let bx: Box8 = Box8 { v: -20 }
                    let w: int8 = wrap8(200)
                    return c + arr[0] + arr[1] + bx.v + w
                }
                """);
            RunResult mipsRun = RunExecutable(_fixture.Stage2Exe, ["build", mipsSrcPath, "--target", "mips", "--run"]);
            Assert.True(mipsRun.Succeeded, mipsRun.Describe());
            // -56 + -56 + -10 + -20 + -56 = -198 = 4294967098u (uint32 $v0)
            string[] mipsLines = mipsRun.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Trim().Split('\n');
            Assert.Equal(2, mipsLines.Length);
            Assert.Matches(new Regex(@"^vm result: \$v0=4294967098 \(\d+ steps\)$"), mipsLines[1]);

            string[] unsupportedTypes = ["float", "float32", "float64", "any", "array", "map"];
            foreach (string ty in unsupportedTypes)
            {
                string src = $$"""
                    func main() : int
                    {
                        let x: {{ty}} = 0
                        return 0
                    }
                    """;
                string expectedMsg = $"codegen error: type '{ty}' is not supported by prolangc";
                AssertBuildRejectedExactSingleLine(scratch.Path, "b4_unsup_x64_" + ty, src, expectedMsg);
                AssertMipsBuildRejectedExactSingleLine(scratch.Path, "b4_unsup_mips_" + ty, src, expectedMsg);
            }
        }

        [Fact]
        public void MemoryModule_RegionsAndGcCollect_MatchAcrossDotNetAndNativeWithBoundedRss()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("memory_regions_gc");

            const string source = """
                import "io"
                import "memory"

                class Box
                {
                    val: int;
                    tag: string;
                }

                func main()
                {
                    let outer_box: Box = Box { val: 777, tag: "gc_survivor" }
                    let acc: int64 = 0
                    let zero_ok: int = 1
                    let frame: int = 0
                    while (frame < 50000)
                    {
                        let m1: int = region_begin()
                        let scratch_buf: mut [int] = slice_alloc<int>(1024)
                        if (scratch_buf[0] != 0 || scratch_buf[512] != 0 || scratch_buf[1023] != 0)
                        {
                            zero_ok = 0
                        }
                        scratch_buf[0] = frame
                        scratch_buf[1023] = frame + 1
                        if (frame == 25000)
                        {
                            let m2: int = region_begin()
                            let hold: Box = Box { val: outer_box.val, tag: outer_box.tag }
                            gc_collect()
                            acc = acc + hold.val
                            region_end(m2)
                        }
                        acc = acc + scratch_buf[0] + scratch_buf[1023]
                        region_end(m1)
                        frame = frame + 1
                    }
                    gc_collect()
                    print("acc=" + string(acc) + " zero_ok=" + string(zero_ok) + " survivor=" + outer_box.tag + ":" + string(outer_box.val))
                }
                """;

            const string expected = "acc=2500000777 zero_ok=1 survivor=gc_survivor:777";
            string refOut = CompileAndRunReference(scratch.Path, "reg_ref", source, []);
            Assert.Equal(expected, refOut);

            string natExe = CompileNative(scratch.Path, "reg_nat", source);
            (RunResult natRun, long peakWs) = RunExecutableWithPeakWorkingSet(natExe, []);
            Assert.Equal(0, natRun.ExitCode);
            Assert.Equal(expected, natRun.StandardOutput.Trim());
            Assert.Equal(string.Empty, natRun.StandardError.Trim());
            Assert.True(peakWs < 32L * 1024L * 1024L, $"Region peak working set exceeded 32 MB: {peakWs} bytes.");
        }

        [Fact]
        public void NativeGc_CollectsSmallAndLargeChurnAndPreservesDeepGraphsRootsAndZeroing()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("native_gc_stress");

            const string graphSource = """
                import "io"
                import "collections/list"

                class Node
                {
                    val: int;
                    label: string;
                    next: Node;
                }

                struct Entry
                {
                    tag: string;
                    flag: bool;
                    id: int;
                }

                global g_keep: Node = null

                func churn_garbage(rounds: int) : int
                {
                    let acc: int = 0
                    let i: int = 0
                    while (i < rounds)
                    {
                        let tmp: mut [int] = slice_alloc<int>(4096)
                        tmp[0] = 0x55555555
                        tmp[4095] = i
                        acc = acc + tmp[4095]
                        i = i + 1
                    }
                    return acc
                }

                func make_subslice() : [int]
                {
                    let arr: mut [int] = slice_alloc<int>(2000)
                    let i: int = 0
                    while (i < 2000)
                    {
                        arr[i] = i * 3 + 7
                        i = i + 1
                    }
                    return arr[500..510]
                }

                func main()
                {
                    let head: Node = null
                    let i: int = 0
                    while (i < 20000)
                    {
                        let n: Node = Node { val: i, label: "n" + string(i), next: head }
                        head = n
                        i = i + 1
                    }

                    g_keep = Node { val: 98765, label: "global_alive", next: null }
                    let sub: [int] = make_subslice()

                    let entries: List<Entry> = List<Entry>->new()
                    let ei: int = 0
                    while (ei < 500)
                    {
                        entries->push(Entry { tag: "entry_" + string(ei), flag: (ei & 1) == 0, id: ei * 10 })
                        ei = ei + 1
                    }

                    let csum: int = churn_garbage(5000)

                    let zero_ok: int = 1
                    let zi: int = 0
                    while (zi < 100)
                    {
                        let zbuf: mut [int] = slice_alloc<int>(4096)
                        if (zbuf[0] != 0 || zbuf[2048] != 0 || zbuf[4095] != 0)
                        {
                            zero_ok = 0
                        }
                        zi = zi + 1
                    }

                    let count: int = 0
                    let sum: int64 = 0
                    let ok_labels: int = 1
                    let cur: Node = head
                    while (cur != null)
                    {
                        let expected: int = 19999 - count
                        if (cur.val != expected) { ok_labels = 0 }
                        if (count == 0 && cur.label != "n19999") { ok_labels = 0 }
                        if (count == 19999 && cur.label != "n0") { ok_labels = 0 }
                        sum = sum + cur.val
                        count = count + 1
                        cur = cur.next
                    }

                    let sub_sum: int = 0
                    let si: int = 0
                    while (si < sub.len)
                    {
                        sub_sum = sub_sum + sub[si]
                        si = si + 1
                    }

                    let ent_ok: int = 1
                    if (entries->get(0).tag != "entry_0" || entries->get(499).tag != "entry_499" || entries->get(499).id != 4990)
                    {
                        ent_ok = 0
                    }

                    print("count=" + string(count) + " sum=" + string(sum) + " ok_labels=" + string(ok_labels) + " zero_ok=" + string(zero_ok) + " sub_sum=" + string(sub_sum) + " g=" + g_keep.label + ":" + string(g_keep.val) + " ent_ok=" + string(ent_ok) + " csum=" + string(csum))
                }
                """;

            const string expectedGraph = "count=20000 sum=199990000 ok_labels=1 zero_ok=1 sub_sum=15205 g=global_alive:98765 ent_ok=1 csum=12497500";
            string graphExe = CompileNative(scratch.Path, "gc_graph", graphSource);
            (RunResult graphRun, long graphPeakWs) = RunExecutableWithPeakWorkingSet(graphExe, []);
            Assert.Equal(0, graphRun.ExitCode);
            Assert.Equal(expectedGraph, graphRun.StandardOutput.Trim());
            Assert.Equal(string.Empty, graphRun.StandardError.Trim());
            Assert.True(graphPeakWs < 64L * 1024L * 1024L, $"Graph GC peak working set exceeded 64 MB: {graphPeakWs} bytes.");

            const string largeSource = """
                import "io"

                func touch_large(k: int) : int
                {
                    let buf: mut [int] = slice_alloc<int>(262144)
                    buf[0] = k
                    buf[262143] = k + 1
                    return buf[0] + buf[262143]
                }

                func main()
                {
                    let acc: int64 = 0
                    let i: int = 0
                    while (i < 200)
                    {
                        acc = acc + touch_large(i)
                        i = i + 1
                    }
                    print(acc)
                }
                """;

            string largeExe = CompileNative(scratch.Path, "gc_large", largeSource);
            (RunResult largeRun, long largePeakWs) = RunExecutableWithPeakWorkingSet(largeExe, []);
            Assert.Equal(0, largeRun.ExitCode);
            Assert.Equal("40000", largeRun.StandardOutput.Trim());
            Assert.Equal(string.Empty, largeRun.StandardError.Trim());
            Assert.True(largePeakWs < 32L * 1024L * 1024L, $"Large-chunk GC peak working set exceeded 32 MB: {largePeakWs} bytes.");
        }

        [Fact]
        public void Runtime_ImportedExplicitlyAndFirst_IsUsableAndLeavesProgramGlobalsAsGcRoots()
        {
            // The program imports the runtime before it declares its own global. The loader still
            // places the runtime's globals last, so `kept` is scanned as a root and the string it
            // alone refers to survives the collections the churn forces.
            const string source = """
                import "io"
                import "memory"
                import "runtime/string"

                global kept: string = ""

                func main()
                {
                    kept = "kept " + string(12345)
                    let i: int = 0
                    let total: int = 0
                    while (i < 200000)
                    {
                        let junk: string = "junk " + string(i)
                        total = total + junk.length()
                        i = i + 1
                    }
                    gc_collect()
                    print(string(__prl_str_hash("hello" as uint64)))
                    print(string(__prl_str_index_of("hello" as uint64, "llo" as uint64)))
                    print(kept + " after " + string(total))
                }
                """;

            using ScratchDirectory scratch = ScratchDirectory.Create("runtime_import");
            string exePath = CompileNative(scratch.Path, "runtime_import", source);
            RunResult run = RunExecutable(exePath, []);
            Assert.True(run.Succeeded, run.Describe());
            Assert.Equal(
                string.Join("\n", "1335831723", "2", "kept 12345 after 2088890"),
                run.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Trim());
        }

        [Fact]
        public void Runtime_StandardLibrary_IsRequiredForExecutablesAndFoundBesideTheCompiler()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("runtime_std_lookup");
            string toolDir = Path.Combine(scratch.Path, "tool");
            string workDir = Path.Combine(scratch.Path, "work");
            Directory.CreateDirectory(toolDir);
            Directory.CreateDirectory(workDir);
            string compiler = Path.Combine(toolDir, "prolangc.exe");
            File.Copy(_fixture.Stage2Exe, compiler);

            string srcPath = Path.Combine(workDir, "hello.prl");
            File.WriteAllText(srcPath, """
                import "io"

                func main()
                {
                    print("hello " + string(42))
                }
                """);
            string exePath = Path.Combine(workDir, "hello.exe");

            // No std beside the compiler, the working directory or the source: an executable cannot be built.
            RunResult missing = RunExecutable(compiler, ["build", srcPath, "--target", "x86_64", "-o", exePath]);
            Assert.Equal(1, missing.ExitCode);
            Assert.Equal(
                "parse error: standard library not found: the runtime modules 'runtime/gc' and 'runtime/string' are not in 'std' (pass --std <dir>)",
                missing.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Trim());
            Assert.Equal("prolangc build: parsing failed with 1 error(s)", missing.StandardError.Trim());
            Assert.False(File.Exists(exePath));

            // An object file carries no runtime, so it needs no standard library.
            string libPath = Path.Combine(workDir, "lib.prl");
            File.WriteAllText(libPath, """
                func add(a: int, b: int) : int
                {
                    return a + b
                }
                """);
            string objPath = Path.Combine(workDir, "lib.obj");
            RunResult objBuild = RunExecutable(compiler, ["build", libPath, "--target", "x86_64", "-o", objPath]);
            Assert.True(objBuild.Succeeded, objBuild.Describe());
            Assert.True(File.Exists(objPath));

            // With std/ shipped beside the compiler, the same command finds it without --std.
            string shippedStd = Path.Combine(toolDir, "std");
            foreach (string file in Directory.EnumerateFiles(_fixture.StdDir, "*.prl", SearchOption.AllDirectories))
            {
                string target = Path.Combine(shippedStd, Path.GetRelativePath(_fixture.StdDir, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }

            RunResult found = RunExecutable(compiler, ["build", srcPath, "--target", "x86_64", "-o", exePath]);
            Assert.True(found.Succeeded, found.Describe());
            RunResult run = RunExecutable(exePath, []);
            Assert.True(run.Succeeded, run.Describe());
            Assert.Equal("hello 42", run.StandardOutput.Trim());
        }

        [Fact]
        public void PrintBuiltin_WorksAcrossMipsVmX64PeCharCoffElfAndChecksArity()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("print_all_targets");

            const string printSource = """
                import "io"

                func main()
                {
                    print("hello")
                    print(42)
                    print(true)
                    let c: char = 'A'
                    print(c)
                    let u: uint32 = 0xB2D05E00
                    print(u)
                }
                """;

            const string expectedLines = "hello\n42\nTrue\nA\n3000000000";

            string refOut = CompileAndRunReference(scratch.Path, "print_ref", printSource, []).Replace("\r\n", "\n", StringComparison.Ordinal);
            Assert.Equal(expectedLines, refOut);

            string x64Exe = CompileNative(scratch.Path, "print_x64", printSource);
            RunResult x64Run = RunExecutable(x64Exe, []);
            Assert.Equal(0, x64Run.ExitCode);
            Assert.Equal(expectedLines, x64Run.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Trim());
            Assert.Equal(string.Empty, x64Run.StandardError.Trim());

            string srcPath = Path.Combine(scratch.Path, "print_targets.prl");
            File.WriteAllText(srcPath, printSource);

            string mipsElfPath = Path.Combine(scratch.Path, "print_mips.o");
            RunResult mipsRun = RunExecutable(_fixture.Stage2Exe, ["build", srcPath, "-o", mipsElfPath, "--run"]);
            Assert.True(mipsRun.Succeeded, mipsRun.Describe());
            Assert.True(File.Exists(mipsElfPath));
            string[] mipsOutLines = mipsRun.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Trim().Split('\n');
            Assert.Equal(8, mipsOutLines.Length);
            Assert.Equal("hello", mipsOutLines[2]);
            Assert.Equal("42", mipsOutLines[3]);
            Assert.Equal("True", mipsOutLines[4]);
            Assert.Equal("A", mipsOutLines[5]);
            Assert.Equal("3000000000", mipsOutLines[6]);

            string coffPath = Path.Combine(scratch.Path, "print_x64.obj");
            RunResult coffBuild = RunExecutable(_fixture.Stage2Exe, ["build", srcPath, "--target", "x86_64", "-o", coffPath]);
            Assert.True(coffBuild.Succeeded, coffBuild.Describe());
            Assert.True(File.Exists(coffPath));

            string elf64Path = Path.Combine(scratch.Path, "print_x64.o");
            RunResult elf64Build = RunExecutable(_fixture.Stage2Exe, ["build", srcPath, "--target", "x86_64-linux", "-o", elf64Path]);
            Assert.True(elf64Build.Succeeded, elf64Build.Describe());
            Assert.True(File.Exists(elf64Path));

            const string badAritySource = """
                import "io"

                func main()
                {
                    print()
                }
                """;
            const string expectedArityMsg = "codegen error: builtin 'print' expects 1 argument, got 0";
            AssertBuildRejectedExactSingleLine(scratch.Path, "print_arity_x64", badAritySource, expectedArityMsg);
            AssertMipsBuildRejectedExactSingleLine(scratch.Path, "print_arity_mips", badAritySource, expectedArityMsg);
        }

        #endregion

        #region Private Methods

        private void AssertBuildRejected(string scratchDir, string name, string source, string expectedDiagnosticLine)
        {
            string srcPath = Path.Combine(scratchDir, name + ".prl");
            string exePath = Path.Combine(scratchDir, name + ".exe");
            File.WriteAllText(srcPath, source);

            RunResult build = RunExecutable(_fixture.Stage2Exe, ["build", srcPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", exePath]);
            Assert.Equal(1, build.ExitCode);
            Assert.False(File.Exists(exePath));

            string[] lines = build.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Trim().Split('\n');
            Assert.Contains(expectedDiagnosticLine, lines);
        }

        private void AssertBuildRejectedBothStagesExactSingleLine(string scratchDir, string name, string source, string expectedDiagnosticLine)
        {
            string srcPath = Path.Combine(scratchDir, name + ".prl");
            string exe1 = Path.Combine(scratchDir, name + "_s1.exe");
            string exe2 = Path.Combine(scratchDir, name + "_s2.exe");
            File.WriteAllText(srcPath, source);

            RunResult b1 = RunExecutable(_fixture.Stage1Exe, ["build", srcPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", exe1]);
            Assert.Equal(unchecked((int)0xE0434352), b1.ExitCode);
            Assert.False(File.Exists(exe1));
            Assert.Equal(expectedDiagnosticLine, b1.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Trim());

            RunResult b2 = RunExecutable(_fixture.Stage2Exe, ["build", srcPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", exe2]);
            Assert.Equal(1, b2.ExitCode);
            Assert.False(File.Exists(exe2));
            Assert.Equal(expectedDiagnosticLine, b2.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Trim());
        }

        private void AssertBuildRejectedExactSingleLine(string scratchDir, string name, string source, string expectedDiagnosticLine)
        {
            string srcPath = Path.Combine(scratchDir, name + ".prl");
            string exePath = Path.Combine(scratchDir, name + ".exe");
            File.WriteAllText(srcPath, source);

            RunResult build = RunExecutable(_fixture.Stage2Exe, ["build", srcPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", exePath]);
            Assert.Equal(1, build.ExitCode);
            Assert.False(File.Exists(exePath));
            Assert.Equal(expectedDiagnosticLine, build.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Trim());
        }

        private void AssertMipsBuildRejectedExactSingleLine(string scratchDir, string name, string source, string expectedDiagnosticLine)
        {
            string srcPath = Path.Combine(scratchDir, name + ".prl");
            string outPath = Path.Combine(scratchDir, name + ".o");
            File.WriteAllText(srcPath, source);

            RunResult build = RunExecutable(_fixture.Stage2Exe, ["build", srcPath, "--target", "mips", "--std", _fixture.StdDir, "-o", outPath]);
            Assert.Equal(1, build.ExitCode);
            Assert.False(File.Exists(outPath));
            Assert.Equal(expectedDiagnosticLine, build.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Trim());
        }

        private static void AssertExactX64PeBuildOutput(string stdout, string srcPath, string exePath)
        {
            string[] lines = stdout.Replace("\r\n", "\n", StringComparison.Ordinal).Trim().Split('\n');
            Assert.Equal(2, lines.Length);
            long exeBytes = new FileInfo(exePath).Length;
            Assert.Equal($"wrote {exeBytes} bytes (PE32+ x86_64 .exe) -> {exePath}", lines[0]);
            Assert.Matches(
                new Regex($"^compiled {Regex.Escape(srcPath)}: \\d+ x86_64 instructions \\(\\d+ bytes\\), \\d+ symbols, \\d+ imports, 0 validation errors$"),
                lines[1]);
        }

        private (int Probed, int Unprobed) BuildAndCountFramePrologues(string scratchDir, string name, int arrayBytes, int frameBytes)
        {
            string srcPath = Path.Combine(scratchDir, name + ".prl");
            string exePath = Path.Combine(scratchDir, name + ".exe");
            File.WriteAllText(srcPath, $$"""
                func probe() : int
                {
                    let buf: [uint8; {{arrayBytes}}] = [0; {{arrayBytes}}]
                    buf[0] = 17
                    return buf[0]
                }

                func small_fn() : int
                {
                    let x: int = 25
                    return x
                }

                func main() : int
                {
                    return probe() + small_fn()
                }
                """);

            RunResult build = RunExecutable(_fixture.Stage2Exe, ["build", srcPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", exePath, "--disasm"]);
            Assert.True(build.Succeeded, build.Describe());

            string[] lines = build.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            int probed = 0;
            int unprobed = 0;
            for (int i = 0; i < lines.Length - 3; i++)
            {
                if (lines[i].EndsWith("  push rbp", StringComparison.Ordinal)
                    && lines[i + 1].EndsWith("  mov rbp, rsp", StringComparison.Ordinal))
                {
                    if (lines[i + 2].EndsWith($"  mov rax, {frameBytes}", StringComparison.Ordinal)
                        && lines[i + 3].Contains("  call 0x", StringComparison.Ordinal))
                    {
                        probed++;
                    }
                    else if (lines[i + 2].EndsWith($"  sub rsp, {frameBytes}", StringComparison.Ordinal))
                    {
                        unprobed++;
                    }
                }
            }

            RunResult run = RunExecutable(exePath, []);
            Assert.Equal(42, run.ExitCode);
            Assert.Equal(string.Empty, run.StandardError);

            return (probed, unprobed);
        }

        private static byte[] BuildCraftedCoff64(uint rawPtr, uint rawSize)
        {
            byte[] coff = new byte[64];
            BinaryPrimitives.WriteUInt16LittleEndian(coff.AsSpan(0, 2), 0x8664); // Machine: AMD64
            BinaryPrimitives.WriteUInt16LittleEndian(coff.AsSpan(2, 2), 1);      // NumberOfSections
            BinaryPrimitives.WriteUInt16LittleEndian(coff.AsSpan(16, 2), 0);     // SizeOfOptionalHeader
            Encoding.ASCII.GetBytes(".text").CopyTo(coff, 20);
            BinaryPrimitives.WriteUInt32LittleEndian(coff.AsSpan(20 + 16, 4), rawSize);
            BinaryPrimitives.WriteUInt32LittleEndian(coff.AsSpan(20 + 20, 4), rawPtr);
            return coff;
        }

        private static byte[] BuildCraftedElf32(uint shoff, uint textOff, uint textSize)
        {
            byte[] elf = new byte[164];
            elf[0] = 0x7F;
            elf[1] = (byte)'E';
            elf[2] = (byte)'L';
            elf[3] = (byte)'F';
            elf[4] = 1; // ELFCLASS32
            elf[5] = 1; // ELFDATA2LSB
            BinaryPrimitives.WriteUInt16LittleEndian(elf.AsSpan(16, 2), 1); // ET_REL
            BinaryPrimitives.WriteUInt16LittleEndian(elf.AsSpan(18, 2), 8); // EM_MIPS
            BinaryPrimitives.WriteUInt32LittleEndian(elf.AsSpan(32, 4), shoff);
            BinaryPrimitives.WriteUInt16LittleEndian(elf.AsSpan(46, 2), 40); // e_shentsize
            BinaryPrimitives.WriteUInt16LittleEndian(elf.AsSpan(48, 2), 2);  // e_shnum
            BinaryPrimitives.WriteUInt16LittleEndian(elf.AsSpan(50, 2), 1);  // e_shstrndx

            if (shoff == 64)
            {
                // Section 0: .text (name at shstrtab offset 1)
                BinaryPrimitives.WriteUInt32LittleEndian(elf.AsSpan(64 + 0, 4), 1);
                BinaryPrimitives.WriteUInt32LittleEndian(elf.AsSpan(64 + 16, 4), textOff);
                BinaryPrimitives.WriteUInt32LittleEndian(elf.AsSpan(64 + 20, 4), textSize);

                // Section 1: .shstrtab at offset 144, size 20
                BinaryPrimitives.WriteUInt32LittleEndian(elf.AsSpan(104 + 0, 4), 7);
                BinaryPrimitives.WriteUInt32LittleEndian(elf.AsSpan(104 + 16, 4), 144);
                BinaryPrimitives.WriteUInt32LittleEndian(elf.AsSpan(104 + 20, 4), 20);

                Encoding.ASCII.GetBytes("\0.text\0.shstrtab\0").CopyTo(elf, 144);
            }

            return elf;
        }

        private static byte[] BuildCraftedElf64(uint shoff, uint textOff, uint textSize)
        {
            byte[] elf = new byte[224];
            elf[0] = 0x7F;
            elf[1] = (byte)'E';
            elf[2] = (byte)'L';
            elf[3] = (byte)'F';
            elf[4] = 2; // ELFCLASS64
            elf[5] = 1; // ELFDATA2LSB
            BinaryPrimitives.WriteUInt16LittleEndian(elf.AsSpan(16, 2), 1);  // ET_REL
            BinaryPrimitives.WriteUInt16LittleEndian(elf.AsSpan(18, 2), 62); // EM_X86_64
            BinaryPrimitives.WriteUInt32LittleEndian(elf.AsSpan(40, 4), shoff);
            BinaryPrimitives.WriteUInt16LittleEndian(elf.AsSpan(58, 2), 64); // e_shentsize
            BinaryPrimitives.WriteUInt16LittleEndian(elf.AsSpan(60, 2), 2);  // e_shnum
            BinaryPrimitives.WriteUInt16LittleEndian(elf.AsSpan(62, 2), 1);  // e_shstrndx

            // Section 0: .text
            BinaryPrimitives.WriteUInt32LittleEndian(elf.AsSpan(64 + 0, 4), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(elf.AsSpan(64 + 24, 4), textOff);
            BinaryPrimitives.WriteUInt32LittleEndian(elf.AsSpan(64 + 32, 4), textSize);

            // Section 1: .shstrtab at offset 192, size 32
            BinaryPrimitives.WriteUInt32LittleEndian(elf.AsSpan(128 + 0, 4), 7);
            BinaryPrimitives.WriteUInt32LittleEndian(elf.AsSpan(128 + 24, 4), 192);
            BinaryPrimitives.WriteUInt32LittleEndian(elf.AsSpan(128 + 32, 4), 32);

            Encoding.ASCII.GetBytes("\0.text\0.shstrtab\0").CopyTo(elf, 192);
            return elf;
        }

        private static byte[] BuildCraftedPe64(uint rawPtr, uint rawSize, uint virtSize)
        {
            byte[] pe = new byte[0x200];
            pe[0] = (byte)'M';
            pe[1] = (byte)'Z';
            BinaryPrimitives.WriteInt32LittleEndian(pe.AsSpan(0x3C, 4), 0x80);
            pe[0x80] = (byte)'P';
            pe[0x81] = (byte)'E';
            BinaryPrimitives.WriteUInt16LittleEndian(pe.AsSpan(0x84, 2), 0x8664); // AMD64
            BinaryPrimitives.WriteUInt16LittleEndian(pe.AsSpan(0x86, 2), 1);      // 1 section
            BinaryPrimitives.WriteUInt16LittleEndian(pe.AsSpan(0x94, 2), 240);    // OptionalHeader size
            BinaryPrimitives.WriteUInt16LittleEndian(pe.AsSpan(0x98, 2), 0x020B); // PE32+

            int secOff = 0x98 + 240;
            Encoding.ASCII.GetBytes(".text").CopyTo(pe, secOff);
            BinaryPrimitives.WriteUInt32LittleEndian(pe.AsSpan(secOff + 8, 4), virtSize);
            BinaryPrimitives.WriteUInt32LittleEndian(pe.AsSpan(secOff + 12, 4), 0x1000);
            BinaryPrimitives.WriteUInt32LittleEndian(pe.AsSpan(secOff + 16, 4), rawSize);
            BinaryPrimitives.WriteUInt32LittleEndian(pe.AsSpan(secOff + 20, 4), rawPtr);
            return pe;
        }

        private static string CompileAndRunReference(string scratchDir, string name, string source, string[] args)
        {
            string exePath = CompileReferenceAppHost(scratchDir, name, source);
            RunResult run = RunExecutable(exePath, args);
            Assert.Equal(0, run.ExitCode);
            return run.StandardOutput.Trim();
        }

        private string CompileNative(string scratchDir, string name, string source)
        {
            string srcPath = Path.Combine(scratchDir, name + ".prl");
            string exePath = Path.Combine(scratchDir, name + ".exe");
            File.WriteAllText(srcPath, source);

            RunResult build = RunExecutable(_fixture.Stage2Exe, ["build", srcPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", exePath]);
            Assert.True(build.Succeeded, build.Describe());
            Assert.True(File.Exists(exePath));
            AssertExactX64PeBuildOutput(build.StandardOutput, srcPath, exePath);

            return exePath;
        }

        private static string CompileReferenceAppHost(string scratchDir, string name, string source)
        {
            string binDir = Path.Combine(scratchDir, name + "_refbin");
            Directory.CreateDirectory(binDir);
            string srcPath = Path.Combine(scratchDir, name + "_ref.prl");
            File.WriteAllText(srcPath, source);

            CompileResult build = CompilerHarness.CompileToFile(binDir, srcPath);
            Assert.True(build.Succeeded, build.DiagnosticText);

            bool ok = AppHost.TryCreate(build.AssemblyPath!, windowsGui: false, out string? exePath, out string? err);
            Assert.True(ok, err);
            Assert.True(File.Exists(exePath!));

            return exePath!;
        }

        private static RunResult ExecuteProcess(ProcessStartInfo startInfo, string executablePath)
        {
            using Process process = Process.Start(startInfo)
                ?? throw new InvalidOperationException($"Failed to start '{executablePath}'.");

            StringBuilder stdout = new StringBuilder();
            StringBuilder stderr = new StringBuilder();
            process.OutputDataReceived += (_, e) => { if (e.Data is not null) { stdout.AppendLine(e.Data); } };
            process.ErrorDataReceived += (_, e) => { if (e.Data is not null) { stderr.AppendLine(e.Data); } };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            process.StandardInput.Close();

            if (!process.WaitForExit(60_000))
            {
                process.Kill(entireProcessTree: true);
                return new RunResult(-1, stdout.ToString(), stderr.ToString(), TimedOut: true);
            }

            process.WaitForExit();
            return new RunResult(process.ExitCode, stdout.ToString(), stderr.ToString(), TimedOut: false);
        }

        private static RunResult RunExecutable(string executablePath, string[] arguments)
        {
            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = executablePath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(executablePath)!,
            };
            foreach (string arg in arguments)
            {
                startInfo.ArgumentList.Add(arg);
            }

            return ExecuteProcess(startInfo, executablePath);
        }

        private static RunResult RunExecutableRawArguments(string executablePath, string rawArguments)
        {
            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = executablePath,
                Arguments = rawArguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(executablePath)!,
            };

            return ExecuteProcess(startInfo, executablePath);
        }

        private static (RunResult Result, long PeakWorkingSetBytes) RunExecutableWithPeakWorkingSet(string executablePath, string[] arguments)
        {
            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = executablePath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(executablePath)!,
            };
            foreach (string arg in arguments)
            {
                startInfo.ArgumentList.Add(arg);
            }

            using Process process = Process.Start(startInfo)
                ?? throw new InvalidOperationException($"Failed to start '{executablePath}'.");

            StringBuilder stdout = new StringBuilder();
            StringBuilder stderr = new StringBuilder();
            process.OutputDataReceived += (_, e) => { if (e.Data is not null) { stdout.AppendLine(e.Data); } };
            process.ErrorDataReceived += (_, e) => { if (e.Data is not null) { stderr.AppendLine(e.Data); } };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            process.StandardInput.Close();

            long peakWs = 0L;
            DateTime deadline = DateTime.UtcNow.AddSeconds(60);
            while (!process.HasExited && DateTime.UtcNow < deadline)
            {
                try
                {
                    process.Refresh();
                    if (process.PeakWorkingSet64 > peakWs)
                    {
                        peakWs = process.PeakWorkingSet64;
                    }
                }
                catch (InvalidOperationException)
                {
                    break;
                }

                Thread.Sleep(10);
            }

            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                return (new RunResult(-1, stdout.ToString(), stderr.ToString(), TimedOut: true), peakWs);
            }

            try
            {
                process.Refresh();
                if (process.PeakWorkingSet64 > peakWs)
                {
                    peakWs = process.PeakWorkingSet64;
                }
            }
            catch (InvalidOperationException)
            {
            }

            process.WaitForExit();
            return (new RunResult(process.ExitCode, stdout.ToString(), stderr.ToString(), TimedOut: false), peakWs);
        }

        #endregion

        public sealed class Stage2CompilerFixture : IDisposable
        {

            #region Fields

            private readonly ScratchDirectory _scratch;

            #endregion

            #region Properties

            public string Stage1Exe { get; }

            public string Stage2Exe { get; }

            public string StdDir { get; }

            #endregion

            #region Constructors

            public Stage2CompilerFixture()
            {
                _scratch = ScratchDirectory.Create("prolangc_sec_fixture");
                StdDir = Path.Combine(TestPaths.RepoRoot, "std");

                string binDir = Path.Combine(_scratch.Path, "stage1");
                Directory.CreateDirectory(binDir);

                string cliSource = Path.Combine(TestPaths.RepoRoot, "compiler", "cli.prl");
                CompileResult cliBuild = CompilerHarness.CompileToFile(binDir, cliSource);
                Assert.True(cliBuild.Succeeded, cliBuild.DiagnosticText);

                bool ok = AppHost.TryCreate(cliBuild.AssemblyPath!, windowsGui: false, out string? stage1Exe, out string? err);
                Assert.True(ok, err);
                Assert.True(File.Exists(stage1Exe!));
                Stage1Exe = stage1Exe!;

                Stage2Exe = Path.Combine(_scratch.Path, "prolangc_stage2.exe");
                RunResult build2 = RunExecutable(Stage1Exe, ["build", cliSource, "--target", "x86_64", "--std", StdDir, "-o", Stage2Exe]);
                Assert.True(build2.Succeeded, build2.Describe());
                Assert.True(File.Exists(Stage2Exe));
                AssertExactX64PeBuildOutput(build2.StandardOutput, cliSource, Stage2Exe);
            }

            #endregion

            #region Public Methods

            public void Dispose()
            {
                _scratch.Dispose();
            }

            #endregion

        }

    }
}
