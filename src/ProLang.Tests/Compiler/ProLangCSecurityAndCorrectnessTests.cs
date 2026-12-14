using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;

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

            // Verify target index expression is evaluated exactly once in native code
            string onceExe = CompileNative(scratch.Path, "compound_once", """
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
                """);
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
            // 21 + 17 + 42 + 40 = 120
            Assert.Contains("vm result: $v0=120", mipsRun.StandardOutput, StringComparison.Ordinal);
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
            RunResult buildMissing = RunExecutable(_fixture.Stage2Exe, ["build", okSrc, "--target", "x86_64", "-o", missingOut]);
            Assert.Equal(1, buildMissing.ExitCode);
            Assert.Equal("failed to write file", buildMissing.StandardError.Trim());
            Assert.False(File.Exists(missingOut));

            // 2. Native program calling readFile on missing file must fail non-zero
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
            Assert.Equal("failed to read file", rRead.StandardError.Trim());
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

            RunResult r1 = RunExecutable(_fixture.Stage1Exe, ["build", nulSrc, "--target", "x86_64", "-o", out1]);
            Assert.NotEqual(0, r1.ExitCode);
            Assert.Equal(expectedDiag, r1.StandardOutput.Trim());
            Assert.False(File.Exists(out1));

            RunResult r2 = RunExecutable(_fixture.Stage2Exe, ["build", nulSrc, "--target", "x86_64", "-o", out2]);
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
            const string expected = "4294967295,False,18446744073709551615,18446744073709551615,False";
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

            RunResult b1 = RunExecutable(_fixture.Stage2Exe, ["build", srcPath, "--target", "x86_64", "-o", exe1]);
            Assert.True(b1.Succeeded, b1.Describe());
            RunResult b2 = RunExecutable(_fixture.Stage2Exe, ["build", srcPath, "--target", "x86_64", "-o", exe2]);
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
            RunResult buildOk = RunExecutable(_fixture.Stage2Exe, ["build", mainPath, "--target", "x86_64", "-o", exePath]);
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
            RunResult buildBad = RunExecutable(_fixture.Stage2Exe, ["build", missingMain, "--target", "x86_64", "-o", Path.Combine(scratch.Path, "bad.exe")]);
            Assert.Equal(1, buildBad.ExitCode);
            Assert.Equal(expectedMissing, buildBad.StandardOutput.Trim());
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
            Assert.Contains("0 validation errors", build.StandardOutput, StringComparison.Ordinal);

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
                Assert.Contains("0 validation errors", build2.StandardOutput, StringComparison.Ordinal);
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
