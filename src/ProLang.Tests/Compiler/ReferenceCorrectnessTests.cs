using System.Collections.Immutable;
using System.Diagnostics;
using System.Text;

using ProLang.Compiler;
using ProLang.Parse;
using ProLang.Syntax;
using ProLang.Tests.Infrastructure;

namespace ProLang.Tests.Compiler
{
    /// <summary>
    /// End-to-end correctness tests for reference compiler fixes (unsigned arithmetic, single-evaluation
    /// compound assignment, return type checking, and deep-input stack-overflow protection).
    /// </summary>
    public sealed class ReferenceCorrectnessTests
    {

        #region Public Methods

        [Fact]
        public void A1_UnsignedArithmeticAndComparisons_ProduceUnsignedResultsAcrossAllWidths()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("ref_a1_unsigned");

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

                    let mut32: uint32 = 0xF0000000
                    mut32 /= 16
                    let mut64: uint64 = hi * hi * 10
                    mut64 /= 16

                    print(string(a / b) + " " + string(a % 7) + " " + string(a > b) + " " + string(a < b) + " " + string(a >= b) + " " + string(a <= b) + " " + string(e > f))
                    print(string(u16a / u16b) + " " + string(u16a % 7) + " " + string(u16a > u16b) + " " + string(u16a < u16b) + " " + string(u16a >= u16b) + " " + string(u16a <= u16b))
                    print(string(u64a / u64b) + " " + string(u64a % 7) + " " + string(u64a > u64b) + " " + string(u64a < u64b) + " " + string(u64a >= u64b) + " " + string(u64a <= u64b))
                    print(string(mut32) + " " + string(mut64))
                }
                """;

            string expected = string.Join("\n",
            [
                "251658240 2 True False True False True",
                "5 6 True False True False",
                "625000000000000000 3 True False True False",
                "251658240 625000000000000000",
            ]);

            string actual = CompileAndRun(scratch.Path, "a1_unsigned", source);
            Assert.Equal(expected, actual);
        }

        [Fact]
        public void A2_CompoundAssignment_EvaluatesTargetSubexpressionsOnceLeftToRight()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("ref_a2_compound");

            const string source = """
                import "io"

                class Counter
                {
                    calls: int;
                }

                class Box
                {
                    val: int;
                    text: string;
                }

                struct Cell
                {
                    x: int;
                }

                func pick(c: Counter) : int
                {
                    c.calls += 1
                    return 1
                }

                func get_box(c: Counter, b: Box) : Box
                {
                    c.calls += 1
                    return b
                }

                func get_ptr(c: Counter, p: *mut int) : *mut int
                {
                    c.calls += 1
                    return p
                }

                func main()
                {
                    let a: [int; 3] = [10, 20, 30]
                    let c1: Counter = Counter { calls: 0 }
                    a[pick(c1)] += 7

                    let c2: Counter = Counter { calls: 0 }
                    let b: Box = Box { val: 50, text: "hi" }
                    get_box(c2, b).val -= 8

                    let c3: Counter = Counter { calls: 0 }
                    get_box(c3, b).text += "!"

                    let c4: Counter = Counter { calls: 0 }
                    let cells: [Cell; 2] = [Cell { x: 1 }, Cell { x: 2 }]
                    cells[pick(c4)].x += 9

                    let c5: Counter = Counter { calls: 0 }
                    let ptr: *mut int = &mut a[0]
                    get_ptr(c5, ptr).* += 4

                    print("a1=" + string(a[1]) + " c1=" + string(c1.calls)
                        + " val=" + string(b.val) + " c2=" + string(c2.calls)
                        + " text=" + b.text + " c3=" + string(c3.calls)
                        + " cell=" + string(cells[1].x) + " c4=" + string(c4.calls)
                        + " a0=" + string(a[0]) + " c5=" + string(c5.calls))
                }
                """;

            string actual = CompileAndRun(scratch.Path, "a2_compound", source);
            Assert.Equal("a1=27 c1=1 val=42 c2=1 text=hi! c3=1 cell=11 c4=1 a0=14 c5=1", actual);
        }

        [Fact]
        public void A3_ReturnStatement_ChecksExpressionTypeWithExactDiagnosticAndAllowsImplicitConversions()
        {
            const string badSource = """
                func f() : int
                {
                    return "hi"
                }

                func main()
                {
                    let x: int = f()
                }
                """;

            ProLangCompilation badComp = CompileInMemory(badSource);
            ImmutableArray<Diagnostic> badDiags = badComp.GetDiagnostics();
            Diagnostic diag = Assert.Single(badDiags);
            Assert.Equal("Cannot convert type 'string' to 'int'.", diag.Message);
            Assert.Equal(2, diag.Location.StartLine);
            Assert.Equal(11, diag.Location.StartCharacter);
            Assert.Equal(2, diag.Location.EndLine);
            Assert.Equal(15, diag.Location.EndCharacter);

            const string explicitOnlySource = """
                func f() : int
                {
                    let d: float64 = 1.5
                    return d
                }

                func main()
                {
                    let x: int = f()
                }
                """;

            ProLangCompilation expComp = CompileInMemory(explicitOnlySource);
            Diagnostic expDiag = Assert.Single(expComp.GetDiagnostics());
            Assert.Equal("Cannot convert type 'float64' to 'int'.An explicit conversion exists (are you missing a cast?)", expDiag.Message);
            Assert.Equal(3, expDiag.Location.StartLine);
            Assert.Equal(11, expDiag.Location.StartCharacter);

            const string missingExprSource = """
                func f() : int
                {
                    return
                }

                func main()
                {
                    let x: int = f()
                }
                """;

            ProLangCompilation missComp = CompileInMemory(missingExprSource);
            Diagnostic missDiag = Assert.Single(missComp.GetDiagnostics());
            Assert.Equal("An expression of type 'int' expected.", missDiag.Message);
            Assert.Equal(2, missDiag.Location.StartLine);
            Assert.Equal(4, missDiag.Location.StartCharacter);

            using ScratchDirectory scratch = ScratchDirectory.Create("ref_a3_implicit");
            const string okSource = """
                import "io"

                class Node
                {
                    id: int;
                }

                func ret_int_widen(x: int8) : int64 { return x }
                func ret_uint_widen(x: uint8) : uint64 { return x }
                func ret_int_narrow(x: int64) : int16 { return x }
                func ret_int_to_float(x: int) : float64 { return x }
                func ret_f32_to_f64(x: float32) : float64 { return x }
                func ret_fixed_to_slice() : [int]
                {
                    let a: [int; 2] = [3, 4]
                    return a
                }
                func ret_mut_slice_to_ro(s: mut [int]) : [int] { return s }
                func ret_mut_ptr_to_ro(p: *mut int) : *int { return p }
                func ret_null_class() : Node { return null }
                func ret_null_ptr() : *int { return null }
                func ret_to_any(x: int) : any { return x }
                func ret_from_any(x: any) : int { return x }

                func main()
                {
                    let s8: int8 = -5
                    let u8: uint8 = 200
                    let i64: int64 = 123
                    let f32: float32 = 2.5
                    let ms: mut [int] = slice_alloc<int>(2)
                    ms[0] = 9
                    let x: int = 42
                    let mp: *mut int = &mut x

                    let r1: int64 = ret_int_widen(s8)
                    let r2: uint64 = ret_uint_widen(u8)
                    let r3: int16 = ret_int_narrow(i64)
                    let r4: float64 = ret_int_to_float(7)
                    let r5: float64 = ret_f32_to_f64(f32)
                    let r6: [int] = ret_fixed_to_slice()
                    let r7: [int] = ret_mut_slice_to_ro(ms)
                    let r8: *int = ret_mut_ptr_to_ro(mp)
                    let r9: Node = ret_null_class()
                    let r10: *int = ret_null_ptr()
                    let r11: any = ret_to_any(77)
                    let r12: int = ret_from_any(r11)

                    print(string(r1) + " " + string(r2) + " " + string(r3) + " " + string(r4 == 7.0) + " " + string(r5 == 2.5)
                        + " " + string(r6[1]) + " " + string(r7[0]) + " " + string(r8.*)
                        + " " + string(r9 == null) + " " + string(r10 == null) + " " + string(r12))
                }
                """;

            string actual = CompileAndRun(scratch.Path, "a3_implicit", okSource);
            Assert.Equal("-5 200 123 True True 4 9 42 True True 77", actual);
        }

        [Fact]
        public void A4_DeepInputs_CompileFlatChainsAndRejectExcessiveNestingWithoutCrashing()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("ref_a4_deep");

            StringBuilder elifSb = new StringBuilder();
            elifSb.AppendLine("import \"io\"");
            elifSb.AppendLine("func classify(n: int) : int");
            elifSb.AppendLine("{");
            elifSb.AppendLine("    if (n == 0) { return 0 }");
            for (int i = 1; i < 1000; i++)
            {
                elifSb.AppendLine($"    else if (n == {i}) {{ return {i} }}");
            }
            elifSb.AppendLine("    else { return -1 }");
            elifSb.AppendLine("}");
            elifSb.AppendLine("func main() { print(string(classify(999))) }");

            string elifPath = Path.Combine(scratch.Path, "elif1000.prl");
            string elifDll = Path.Combine(scratch.Path, "elif1000.dll");
            File.WriteAllText(elifPath, elifSb.ToString());
            ProcessResult elifBuild = RunReferenceCli([elifPath, "-o", elifDll, "--apphost"]);
            Assert.Equal(0, elifBuild.ExitCode);
            ProcessResult elifRun = RunProcess(Path.Combine(scratch.Path, "elif1000.exe"), []);
            Assert.Equal(0, elifRun.ExitCode);
            Assert.Equal("999", elifRun.StandardOutput.Trim());

            StringBuilder addSb = new StringBuilder();
            addSb.AppendLine("import \"io\"");
            addSb.Append("func main() { let x: int = 1");
            for (int i = 1; i < 3000; i++)
            {
                addSb.Append(" + 1");
            }
            addSb.AppendLine();
            addSb.AppendLine("print(string(x)) }");

            string addPath = Path.Combine(scratch.Path, "add3000.prl");
            string addDll = Path.Combine(scratch.Path, "add3000.dll");
            File.WriteAllText(addPath, addSb.ToString());
            ProcessResult addBuild = RunReferenceCli([addPath, "-o", addDll, "--apphost"]);
            Assert.Equal(0, addBuild.ExitCode);
            ProcessResult addRun = RunProcess(Path.Combine(scratch.Path, "add3000.exe"), []);
            Assert.Equal(0, addRun.ExitCode);
            Assert.Equal("3000", addRun.StandardOutput.Trim());

            string parensSrc = "func main() { let x: int = " + new string('(', 20000) + "1" + new string(')', 20000) + " }";
            string parensPath = Path.Combine(scratch.Path, "parens20000.prl");
            string parensDll = Path.Combine(scratch.Path, "parens20000.dll");
            File.WriteAllText(parensPath, parensSrc);
            ProcessResult parensBuild = RunReferenceCli([parensPath, "-o", parensDll]);
            Assert.Equal(1, parensBuild.ExitCode);
            string[] parensDiagLines = ExtractDiagnosticHeaderLines(parensBuild.StandardError, parensPath);
            string parensHeader = Assert.Single(parensDiagLines);
            Assert.Equal($"{parensPath}(1,283,1,284): Maximum nesting depth exceeded (limit 256).", parensHeader);

            string blocksSrc = "func main() " + new string('{', 20000) + "let x: int = 1" + new string('}', 20000);
            string blocksPath = Path.Combine(scratch.Path, "blocks20000.prl");
            string blocksDll = Path.Combine(scratch.Path, "blocks20000.dll");
            File.WriteAllText(blocksPath, blocksSrc);
            ProcessResult blocksBuild = RunReferenceCli([blocksPath, "-o", blocksDll]);
            Assert.Equal(1, blocksBuild.ExitCode);
            string[] blocksDiagLines = ExtractDiagnosticHeaderLines(blocksBuild.StandardError, blocksPath);
            string blocksHeader = Assert.Single(blocksDiagLines);
            Assert.Equal($"{blocksPath}(1,270,1,271): Maximum nesting depth exceeded (limit 256).", blocksHeader);
        }

        #endregion

        #region Private Methods

        private static string CompileAndRun(string scratchDir, string name, string source)
        {
            string binDir = Path.Combine(scratchDir, name + "_bin");
            Directory.CreateDirectory(binDir);
            string srcPath = Path.Combine(scratchDir, name + ".prl");
            File.WriteAllText(srcPath, source);

            CompileResult build = CompilerHarness.CompileToFile(binDir, srcPath);
            Assert.True(build.Succeeded, build.DiagnosticText);

            bool ok = AppHost.TryCreate(build.AssemblyPath!, windowsGui: false, out string? exePath, out string? err);
            Assert.True(ok, err);

            ProcessResult run = RunProcess(exePath!, []);
            Assert.Equal(0, run.ExitCode);
            Assert.Equal(string.Empty, run.StandardError);
            return run.StandardOutput.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        }

        private static ProLangCompilation CompileInMemory(string source)
        {
            SyntaxTree tree = SyntaxTree.Parse(source);
            return ProLangCompilation.Create(tree);
        }

        private static string[] ExtractDiagnosticHeaderLines(string stderr, string sourcePath)
        {
            string prefix = sourcePath + "(";
            return stderr
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n')
                .Where(line => line.StartsWith(prefix, StringComparison.Ordinal))
                .ToArray();
        }

        private static ProcessResult RunProcess(string fileName, string[] arguments)
        {
            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = fileName,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(fileName)!,
            };
            foreach (string arg in arguments)
            {
                psi.ArgumentList.Add(arg);
            }

            using Process process = Process.Start(psi)
                ?? throw new InvalidOperationException($"Failed to start '{fileName}'.");
            StringBuilder stdout = new StringBuilder();
            StringBuilder stderr = new StringBuilder();
            process.OutputDataReceived += (_, e) => { if (e.Data is not null) { stdout.AppendLine(e.Data); } };
            process.ErrorDataReceived += (_, e) => { if (e.Data is not null) { stderr.AppendLine(e.Data); } };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            process.StandardInput.Close();

            bool exited = process.WaitForExit(60_000);
            if (!exited)
            {
                process.Kill(entireProcessTree: true);
                return new ProcessResult(-1, stdout.ToString(), stderr.ToString());
            }

            process.WaitForExit();
            return new ProcessResult(process.ExitCode, stdout.ToString(), stderr.ToString());
        }

        private static ProcessResult RunReferenceCli(string[] arguments)
        {
            string compilerDll = typeof(ProLangCompilation).Assembly.Location;
            string[] fullArgs = new string[arguments.Length + 1];
            fullArgs[0] = compilerDll;
            Array.Copy(arguments, 0, fullArgs, 1, arguments.Length);

            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = "dotnet",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = TestPaths.RepoRoot,
            };
            foreach (string arg in fullArgs)
            {
                psi.ArgumentList.Add(arg);
            }

            using Process process = Process.Start(psi)
                ?? throw new InvalidOperationException("Failed to start dotnet.");
            StringBuilder stdout = new StringBuilder();
            StringBuilder stderr = new StringBuilder();
            process.OutputDataReceived += (_, e) => { if (e.Data is not null) { stdout.AppendLine(e.Data); } };
            process.ErrorDataReceived += (_, e) => { if (e.Data is not null) { stderr.AppendLine(e.Data); } };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            process.StandardInput.Close();

            bool exited = process.WaitForExit(60_000);
            if (!exited)
            {
                process.Kill(entireProcessTree: true);
                return new ProcessResult(-1, stdout.ToString(), stderr.ToString());
            }

            process.WaitForExit();
            return new ProcessResult(process.ExitCode, stdout.ToString(), stderr.ToString());
        }

        #endregion

        private sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);

    }
}
