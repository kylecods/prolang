using System.Collections.Immutable;
using System.Diagnostics;
using System.Text;

using ProLang.CodeGen.ZeroPsp;
using ProLang.Compiler;
using ProLang.Intermediate;
using ProLang.Parse;
using ProLang.Syntax;
using ProLang.Tests.Infrastructure;
using ProLang.Text;

namespace ProLang.Tests.Compiler
{
    /// <summary>
    /// <c>std/text</c> (<c>StringBuilder</c>, <c>TextReader</c>) and the <c>string_from_chars</c>
    /// builtin it rests on, executed for real on every backend that implements them.
    /// </summary>
    /// <remarks>
    /// One program is compiled three ways — .NET MSIL, native x86-64 through the self-hosted
    /// <c>prolangc</c>, and <c>--emit-c</c> built with zig — and each must print the same complete
    /// output. The backends disagree on what a <c>char</c> is (a UTF-16 code unit on .NET, a byte
    /// natively and in C), so agreement over ASCII text is the contract being held, not an
    /// accident of one implementation. The targets that do not implement the builtin are checked
    /// to refuse it with an exact message rather than emit an unresolved call.
    /// </remarks>
    public sealed class TextStdlibTests : IClassFixture<TextStdlibTests.ProLangCFixture>
    {

        #region Fields

        private const string DemoSource = """
            import "io"
            import "text"

            func show(label: string, value: string)
            {
                print(label + "=[" + value + "]")
            }

            func main()
            {
                let sb: StringBuilder = StringBuilder->new()
                show("empty", sb->to_string())
                print(sb->len())
                print(sb->cap())
                sb->append("x = ")
                sb->append_int(42)
                sb->append_char(';')
                show("basic", sb->to_string())
                sb->clear()
                sb->append_int(0)
                sb->append_char(' ')
                sb->append_int(0 - 7)
                sb->append_char(' ')
                sb->append_int(2147483647)
                sb->append_char(' ')
                sb->append_int(0 - 2147483647 - 1)
                sb->append_char(' ')
                sb->append_int(1000000)
                show("ints", sb->to_string())

                let big: StringBuilder = StringBuilder->with_capacity(4)
                let i: int = 0
                while (i < 100)
                {
                    big->append_int(i % 10)
                    i = i + 1
                }
                print(big->len())
                print(big->cap())
                show("big-head", big->substring(0, 12))
                show("big-tail", big->substring(95, 100))

                let ed: StringBuilder = StringBuilder->from_string("a,b,c,")
                ed->truncate(ed->len() - 1)
                ed->set_char_at(0, 'A')
                show("edit", ed->to_string())
                print(ed->char_at(2))
                ed->append_repeat('-', 3)
                ed->append_repeat('!', 0)
                let tail: [char; 2] = ['o', 'k']
                ed->append_chars(tail)
                ed->append_line("")
                ed->append("end")
                show("more", ed->to_string())

                let r: TextReader = TextReader->from_string("first\r\nsecond\n\nfourth\rfifth")
                while (!r->at_end())
                {
                    let ln: int = r->line_number()
                    show("line" + string(ln), r->read_line())
                }
                print(r->line_number())
                print(r->peek())
                print(r->read())

                let r2: TextReader = TextReader->from_string("  ab\n c")
                r2->skip_whitespace()
                print(r2->position())
                print(r2->peek())
                print(r2->read())
                show("chars", r2->read_chars(1))
                r2->skip_whitespace()
                print(r2->line_number())
                show("rest", r2->read_to_end())
                print(r2->at_end())
                show("after", r2->read_chars(5))

                let r3: TextReader = TextReader->from_string("")
                print(r3->at_end())
                show("emptyline", r3->read_line())

                let r4: TextReader = TextReader->from_string("x\r")
                print(r4->read())
                print(r4->read())
                print(r4->line_number())
            }
            """;

        private static readonly string DemoExpected = string.Join("\n",
            "empty=[]",
            "0",
            "16",
            "basic=[x = 42;]",
            "ints=[0 -7 2147483647 -2147483648 1000000]",
            "100",
            "128",
            "big-head=[012345678901]",
            "big-tail=[56789]",
            "edit=[A,b,c]",
            "b",
            "more=[A,b,c---ok",
            "end]",
            "line1=[first]",
            "line2=[second]",
            "line3=[]",
            "line4=[fourth]",
            "line5=[fifth]",
            "5",
            "-1",
            "-1",
            "2",
            "97",
            "97",
            "chars=[b]",
            "2",
            "rest=[c]",
            "True",
            "after=[]",
            "True",
            "emptyline=[]",
            "120",
            "13",
            "2");

        private readonly ProLangCFixture _fixture;

        #endregion

        #region Constructors

        public TextStdlibTests(ProLangCFixture fixture)
        {
            _fixture = fixture;
        }

        #endregion

        #region Public Methods

        [Fact]
        public void CharLiteral_NonAscii_IsRejectedWithTheSameExactErrorByStage1AndStage2()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("char_literal_non_ascii");
            string srcPath = scratch.File("wide_char.prl");
            File.WriteAllText(srcPath, """
                import "io"

                func main()
                {
                    let c: char = 'é'
                    print(string(c))
                }
                """);
            const string Expected = "parse error: line 5: character literal is not a single byte; a char is one UTF-8 code unit, use a string for non-ASCII text";

            string stage2Out = scratch.File("wide_char_s2.exe");
            RunResult stage2 = RunExecutable(_fixture.Stage2Exe, ["build", srcPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", stage2Out]);
            Assert.Equal(1, stage2.ExitCode);
            Assert.Equal(Expected, Normalize(stage2.StandardOutput));
            Assert.Equal("prolangc build: parsing failed with 1 error(s)", Normalize(stage2.StandardError));
            Assert.False(File.Exists(stage2Out));

            // Stage-1 reports failure by an unhandled .NET exception, so only its stdout is the compiler's.
            string stage1Out = scratch.File("wide_char_s1.exe");
            RunResult stage1 = RunExecutable(_fixture.Stage1Exe, ["build", srcPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", stage1Out]);
            Assert.NotEqual(0, stage1.ExitCode);
            Assert.Equal(Expected, Normalize(stage1.StandardOutput));
            Assert.False(File.Exists(stage1Out));
        }

        [Fact]
        public void StringFromChars_DotNet_CopiesSlicesSubSlicesFixedArraysAndEmpty()
        {
            const string source = """
                import "io"
                import "string"

                func main()
                {
                    let buf: mut [char] = slice_alloc<char>(5)
                    buf[0] = 'h'
                    buf[1] = 'e'
                    buf[2] = 'l'
                    buf[3] = 'l'
                    buf[4] = 'o'
                    let s: string = string_from_chars(buf)
                    buf[0] = 'J'
                    print(s)
                    print(s.length())
                    print(string_from_chars(buf[1..4]))
                    let e: string = string_from_chars(buf[2..2])
                    print("[" + e + "]")
                    print(e.length())
                    let fixed: [char; 3] = ['x', 'y', 'z']
                    print(string_from_chars(fixed))
                }
                """;

            using ScratchDirectory scratch = ScratchDirectory.Create("sfc_dotnet");
            CompileResult compiled = CompilerHarness.CompileSource(scratch.Path, source, "sfc_dotnet");
            Assert.True(compiled.Succeeded, compiled.DiagnosticText);

            RunResult run = ProgramRunner.Run(compiled.AssemblyPath!);
            Assert.True(run.Succeeded, run.Describe());
            Assert.Equal(string.Join("\n", "hello", "5", "ell", "[]", "0", "xyz"), Normalize(run.StandardOutput));
        }

        [Fact]
        public void StringFromChars_NonCharArgument_ReportsExactDiagnosticOnDotNetAndNative()
        {
            const string source = """
                import "io"
                import "string"

                func main()
                {
                    let n: int = 3
                    print(string_from_chars(n))
                }
                """;

            using ScratchDirectory scratch = ScratchDirectory.Create("sfc_bad_arg");
            CompileResult compiled = CompilerHarness.CompileSource(scratch.Path, source, "sfc_bad_arg");
            Diagnostic diagnostic = Assert.Single(compiled.Diagnostics);
            Assert.Equal("Cannot convert type 'int' to '[char]'.", diagnostic.Message);

            string exePath = scratch.File("sfc_bad_arg.exe");
            RunResult build = RunExecutable(_fixture.Stage2Exe, ["build", scratch.File("sfc_bad_arg.prl"), "--target", "x86_64", "--std", _fixture.StdDir, "-o", exePath]);
            Assert.Equal(1, build.ExitCode);
            Assert.Equal("codegen error: builtin 'string_from_chars' expects a [char] argument, got 'int'", Normalize(build.StandardOutput));
            Assert.Equal("prolangc build: x86_64 codegen failed with 1 error(s)", Normalize(build.StandardError));
            Assert.False(File.Exists(exePath));
        }

        [Fact]
        public void StringFromChars_WithoutStringImport_IsAnUndefinedFunction()
        {
            const string source = """
                import "io"

                func main()
                {
                    let buf: mut [char] = slice_alloc<char>(1)
                    print(string_from_chars(buf))
                }
                """;

            using ScratchDirectory scratch = ScratchDirectory.Create("sfc_no_import");
            CompileResult compiled = CompilerHarness.CompileSource(scratch.Path, source, "sfc_no_import");
            Diagnostic diagnostic = Assert.Single(compiled.Diagnostics);
            Assert.Equal("Function 'string_from_chars' doesn't exist.", diagnostic.Message);
        }

        [Fact]
        public void StringFromChars_ZeroPspTarget_IsRejectedWithExactDiagnostic()
        {
            const string source = """
                import "string"

                func main()
                {
                    let fixed: [char; 2] = ['o', 'k']
                    let s: string = string_from_chars(fixed)
                }
                """;

            ProLangCompilation compilation = ProLangCompilation.Create(SyntaxTree.Parse(SourceText.From(source, "sfc_psp.prl")));
            Assert.Empty(compilation.GetDiagnostics());
            BoundProgram bound = compilation.GetBoundProgram();

            using ScratchDirectory scratch = ScratchDirectory.Create("sfc_psp");
            ImmutableArray<Diagnostic> diagnostics = ZeroPspBackend.Emit(bound, "sfc_psp", scratch.File("sfc_psp.cs"));

            Diagnostic diagnostic = Assert.Single(diagnostics);
            Assert.Equal("Built-in function 'string_from_chars' is not supported on the ZeroPsp target.", diagnostic.Message);
        }

        [Fact]
        public void StringFromChars_MipsTarget_IsRejectedWithExactError()
        {
            const string source = """
                import "string"

                func main() : int
                {
                    let fixed: [char; 2] = ['o', 'k']
                    let s: string = string_from_chars(fixed)
                    return 0
                }
                """;

            using ScratchDirectory scratch = ScratchDirectory.Create("sfc_mips");
            string srcPath = scratch.File("sfc_mips.prl");
            File.WriteAllText(srcPath, source);
            string objPath = scratch.File("sfc_mips.o");

            RunResult build = RunExecutable(_fixture.Stage2Exe, ["build", srcPath, "--target", "mips", "--std", _fixture.StdDir, "-o", objPath]);
            Assert.Equal(1, build.ExitCode);
            Assert.Equal("codegen error: builtin 'string_from_chars' is not supported on the mips target", Normalize(build.StandardOutput));
            Assert.Equal("prolangc build: codegen failed with 1 error(s)", Normalize(build.StandardError));
            Assert.False(File.Exists(objPath));
        }

        [Fact]
        public void StringIndexOf_NativeX64_ProducesTheSameExactOutputAsDotNet()
        {
            const string Source = """
                import "io"

                func main()
                {
                    let hay: string = "one, two, three, two"
                    print(hay.indexOf("one"))
                    print(hay.indexOf("two"))
                    print(hay.indexOf("three"))
                    print(hay.indexOf(", two"))
                    print(hay.indexOf("o"))
                    print(hay.indexOf("four"))
                    print(hay.indexOf("two!"))
                    print(hay.indexOf(hay))
                    print(hay.indexOf(hay + "x"))
                    print(hay.indexOf(""))
                    let empty: string = ""
                    print(empty.indexOf(""))
                    print(empty.indexOf("a"))
                    let run: string = "aaab"
                    print(run.indexOf("aab"))
                    print(run.indexOf("ab"))
                    print(run.indexOf("b"))
                    print(run.indexOf("ba"))
                }
                """;
            string expected = string.Join("\n", "0", "5", "10", "3", "0", "-1", "-1", "0", "-1", "0", "0", "-1", "1", "2", "3", "-1");

            using ScratchDirectory scratch = ScratchDirectory.Create("string_index_of");
            CompileResult compiled = CompilerHarness.CompileSource(scratch.File("dotnet"), Source, "index_of");
            Assert.True(compiled.Succeeded, compiled.DiagnosticText);
            RunResult dotnetRun = ProgramRunner.Run(compiled.AssemblyPath!);
            Assert.True(dotnetRun.Succeeded, dotnetRun.Describe());
            Assert.Equal(expected, Normalize(dotnetRun.StandardOutput));

            string srcPath = scratch.File("index_of.prl");
            File.WriteAllText(srcPath, Source);
            string exePath = scratch.File("index_of.exe");
            RunResult build = RunExecutable(_fixture.Stage2Exe, ["build", srcPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", exePath]);
            Assert.True(build.Succeeded, build.Describe() + Environment.NewLine + build.StandardOutput);
            RunResult nativeRun = RunExecutable(exePath, []);
            Assert.True(nativeRun.Succeeded, nativeRun.Describe());
            Assert.Equal(expected, Normalize(nativeRun.StandardOutput));
        }

        [Fact]
        public void StringLiteral_NonAscii_IsUtf8BytesAndByteIdenticalFromStage1AndStage2()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("string_literal_utf8");
            string srcPath = scratch.File("utf8_literal.prl");
            // U+00E9, U+20AC and U+1F600: a two-, a three- and a four-byte sequence (the last a
            // surrogate pair to the UTF-16 host that Stage-1 runs on).
            File.WriteAllText(srcPath, """
                import "io"

                func main()
                {
                    let s: string = "hé € 😀!"
                    print(s.length())
                    let i: int = 0
                    while (i < s.length())
                    {
                        print(s.charCode(i))
                        i = i + 1
                    }
                    print(s.indexOf("€"))
                    print(s.indexOf("!"))
                    print(s == "h" + "é" + " € 😀!")
                }
                """, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            string expected = string.Join("\n",
                "13",
                "104", "195", "169", "32", "226", "130", "172", "32", "240", "159", "152", "128", "33",
                "4", "12", "True");

            string stage1Exe = scratch.File("utf8_literal_s1.exe");
            RunResult build1 = RunExecutable(_fixture.Stage1Exe, ["build", srcPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", stage1Exe]);
            Assert.True(build1.Succeeded, build1.Describe() + Environment.NewLine + build1.StandardOutput);
            string stage2Exe = scratch.File("utf8_literal_s2.exe");
            RunResult build2 = RunExecutable(_fixture.Stage2Exe, ["build", srcPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", stage2Exe]);
            Assert.True(build2.Succeeded, build2.Describe() + Environment.NewLine + build2.StandardOutput);

            Assert.Equal(File.ReadAllBytes(stage2Exe), File.ReadAllBytes(stage1Exe));

            RunResult run = RunExecutable(stage2Exe, []);
            Assert.True(run.Succeeded, run.Describe());
            Assert.Equal(expected, Normalize(run.StandardOutput));
        }

        [Fact]
        public void TextLibrary_DotNet_ProducesExactOutput()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("text_demo_dotnet");
            CompileResult compiled = CompilerHarness.CompileSource(scratch.Path, DemoSource, "text_demo");
            Assert.True(compiled.Succeeded, compiled.DiagnosticText);

            RunResult run = ProgramRunner.Run(compiled.AssemblyPath!);
            Assert.True(run.Succeeded, run.Describe());
            Assert.Equal(DemoExpected, Normalize(run.StandardOutput));
        }

        [Fact]
        public void TextLibrary_NativeX64_ProducesTheSameExactOutputAsDotNet()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("text_demo_x64");
            string srcPath = scratch.File("text_demo.prl");
            File.WriteAllText(srcPath, DemoSource);
            string exePath = scratch.File("text_demo.exe");

            RunResult build = RunExecutable(_fixture.Stage2Exe, ["build", srcPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", exePath]);
            Assert.True(build.Succeeded, build.Describe() + Environment.NewLine + build.StandardOutput);

            RunResult run = RunExecutable(exePath, []);
            Assert.True(run.Succeeded, run.Describe());
            Assert.Equal(DemoExpected, Normalize(run.StandardOutput));
        }

        [Fact]
        public void TextLibrary_EmitC_BuiltWithZig_ProducesTheSameExactOutputAsDotNet()
        {
            // xunit 2 has no runtime skip, and a missing compiler must not read as a pass.
            string? zigPath = FindTool("zig");
            Assert.True(zigPath is not null, "zig was not found on PATH; this test builds the --emit-c output with `zig cc` and cannot run without it.");

            ProLangCompilation compilation = CreateCompilation(DemoSource, "text_demo_c.prl");
            Assert.Empty(compilation.GetDiagnostics());
            BoundProgram bound = compilation.GetBoundProgram();

            using ScratchDirectory scratch = ScratchDirectory.Create("text_demo_c");
            string cPath = scratch.File("text_demo.c");
            ImmutableArray<Diagnostic> emitDiagnostics = CEmitter.Emit(bound, "text_demo", cPath);
            Assert.Empty(emitDiagnostics);
            CRuntimeHeader.WriteAll(scratch.Path);

            string exePath = scratch.File("text_demo_c.exe");
            // A cold zig cache builds libc first, which takes minutes on its own.
            RunResult cc = RunExecutable(zigPath!, ["cc", "-std=gnu99", "-O2", "-w", cPath, "-o", exePath, "-lm"], TimeSpan.FromMinutes(10));
            Assert.True(cc.ExitCode == 0, $"zig cc failed:{Environment.NewLine}{cc.StandardOutput}{cc.StandardError}");

            RunResult run = RunExecutable(exePath, []);
            Assert.True(run.Succeeded, run.Describe());
            Assert.Equal(DemoExpected, Normalize(run.StandardOutput));
        }

        [Fact]
        public void TextReaderOpen_BomAndCrLfFile_ReadsIdenticallyOnDotNetAndNative()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("text_reader_open");
            string dataPath = scratch.File("input.txt");
            byte[] bom = [0xEF, 0xBB, 0xBF];
            File.WriteAllBytes(dataPath, [.. bom, .. Encoding.ASCII.GetBytes("alpha\r\nbeta\r\n\r\nomega")]);

            string source = $$"""
                import "io"
                import "text/reader"

                func main()
                {
                    let r: TextReader = TextReader->open("{{dataPath.Replace('\\', '/')}}")
                    while (!r->at_end())
                    {
                        let n: int = r->line_number()
                        print(string(n) + ":[" + r->read_line() + "]")
                    }
                    print(r->line_number())
                }
                """;
            string expected = string.Join("\n", "1:[alpha]", "2:[beta]", "3:[]", "4:[omega]", "4");

            CompileResult compiled = CompilerHarness.CompileSource(scratch.File("dotnet"), source, "reader_open");
            Assert.True(compiled.Succeeded, compiled.DiagnosticText);
            RunResult dotnetRun = ProgramRunner.Run(compiled.AssemblyPath!);
            Assert.True(dotnetRun.Succeeded, dotnetRun.Describe());
            Assert.Equal(expected, Normalize(dotnetRun.StandardOutput));

            string srcPath = scratch.File("reader_open.prl");
            File.WriteAllText(srcPath, source);
            string exePath = scratch.File("reader_open.exe");
            RunResult build = RunExecutable(_fixture.Stage2Exe, ["build", srcPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", exePath]);
            Assert.True(build.Succeeded, build.Describe() + Environment.NewLine + build.StandardOutput);
            RunResult nativeRun = RunExecutable(exePath, []);
            Assert.True(nativeRun.Succeeded, nativeRun.Describe());
            Assert.Equal(expected, Normalize(nativeRun.StandardOutput));
        }

        [Fact]
        public void TextStdTestModule_NativeX64_PassesEveryCheck()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("text_std_suite_x64");
            File.Copy(Path.Combine(TestPaths.RepoRoot, "tests", "std", "test_text.prl"), scratch.File("test_text.prl"));
            File.Copy(Path.Combine(TestPaths.RepoRoot, "tests", "std", "test_utf8.prl"), scratch.File("test_utf8.prl"));
            string runnerPath = scratch.File("run_text.prl");
            File.WriteAllText(runnerPath, """
                import "io"
                import "testing"
                import "test_text.prl"
                import "test_utf8.prl"

                func main()
                {
                    t_reset()
                    t_begin_module()
                    test_text_builder_run()
                    t_end_module("text/builder")
                    t_begin_module()
                    test_text_reader_run()
                    t_end_module("text/reader")
                    t_begin_module()
                    test_text_utf8_run()
                    t_end_module("text/utf8")
                    t_report()
                }
                """);
            string exePath = scratch.File("run_text.exe");

            RunResult build = RunExecutable(_fixture.Stage2Exe, ["build", runnerPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", exePath]);
            Assert.True(build.Succeeded, build.Describe() + Environment.NewLine + build.StandardOutput);

            RunResult run = RunExecutable(exePath, []);
            Assert.True(run.Succeeded, run.Describe() + Environment.NewLine + run.StandardOutput);
            Assert.Equal(
                string.Join("\n", "    35 ok   text/builder", "    41 ok   text/reader", "   125 ok   text/utf8", "", "passed 201 of 201"),
                Normalize(run.StandardOutput));
        }

        #endregion

        #region Private Methods

        private static ProLangCompilation CreateCompilation(string source, string fileName)
        {
            SyntaxTree tree = SyntaxTree.Parse(SourceText.From(source, fileName));

            return ProLangCompilation.Create(tree);
        }

        private static string? FindTool(string toolName)
        {
            string? pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (string.IsNullOrWhiteSpace(pathEnv))
            {
                return null;
            }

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

        /// <summary>One line ending, no trailing newline: the backends differ only in how they end lines.</summary>
        private static string Normalize(string text)
        {
            return text.ReplaceLineEndings("\n").TrimEnd('\n');
        }

        private static RunResult RunExecutable(string executablePath, string[] arguments, TimeSpan? timeout = null)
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

            if (!process.WaitForExit((int)(timeout ?? TimeSpan.FromMinutes(2)).TotalMilliseconds))
            {
                process.Kill(entireProcessTree: true);
                return new RunResult(-1, stdout.ToString(), stderr.ToString(), TimedOut: true);
            }

            process.WaitForExit();
            return new RunResult(process.ExitCode, stdout.ToString(), stderr.ToString(), TimedOut: false);
        }

        #endregion

        #region Nested Types

        /// <summary>
        /// Builds the native Stage-2 <c>prolangc</c> once for the whole class: Stage-1 (the
        /// self-hosted compiler, compiled by this checkout's .NET compiler) compiles itself to x86-64.
        /// </summary>
        /// <remarks>
        /// Tests build with Stage-2 rather than Stage-1 because it is the compiler that ships, and because
        /// <c>prolangc build</c> reports failure through <c>assert</c>: natively that is a clean exit
        /// code 1, while under the .NET host it is an unhandled exception, which would make every
        /// error-path assertion here about the host rather than the compiler.
        /// </remarks>
        public sealed class ProLangCFixture : IDisposable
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

            public ProLangCFixture()
            {
                _scratch = ScratchDirectory.Create("text_prolangc_fixture");
                StdDir = Path.Combine(TestPaths.RepoRoot, "std");

                string binDir = Path.Combine(_scratch.Path, "stage1");
                string cliSource = Path.Combine(TestPaths.RepoRoot, "compiler", "cli.prl");
                CompileResult cliBuild = CompilerHarness.CompileToFile(binDir, cliSource);
                Assert.True(cliBuild.Succeeded, cliBuild.DiagnosticText);

                bool ok = AppHost.TryCreate(cliBuild.AssemblyPath!, windowsGui: false, out string? stage1Exe, out string? err);
                Assert.True(ok, err);
                Assert.True(File.Exists(stage1Exe!), $"Missing launcher: {stage1Exe}");
                Stage1Exe = stage1Exe!;

                Stage2Exe = Path.Combine(_scratch.Path, "prolangc_stage2.exe");
                RunResult build2 = RunExecutable(stage1Exe!, ["build", cliSource, "--target", "x86_64", "--std", StdDir, "-o", Stage2Exe]);
                Assert.True(build2.Succeeded, build2.Describe() + Environment.NewLine + build2.StandardOutput);
                Assert.True(File.Exists(Stage2Exe), $"Missing Stage-2 compiler: {Stage2Exe}");
            }

            #endregion

            #region Public Methods

            public void Dispose()
            {
                _scratch.Dispose();
            }

            #endregion

        }

        #endregion

    }
}
