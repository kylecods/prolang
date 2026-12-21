using ProLang.Cli;
using ProLang.Tests.Compiler;
using ProLang.Tests.Infrastructure;

namespace ProLang.Tests.Cli
{
    /// <summary>
    /// End-to-end and direct tests for the <c>prolang format</c> and <c>prolangc format</c> CLI commands.
    /// </summary>
    /// <remarks>
    /// Exercises both the .NET compiler's <see cref="FormatCommand"/> and the self-hosted Stage-1 /
    /// Stage-2 <c>prolangc format</c> commands against real files and directories on disk, asserting
    /// exact formatted text, exit codes, option handling, and byte-for-byte parity across all three
    /// executables.
    /// </remarks>
    public sealed class FormatCommandTests : IClassFixture<PackageBuildTests.CompilerFixture>
    {

        #region Fields

        private readonly PackageBuildTests.CompilerFixture _fixture;

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="FormatCommandTests"/> class.
        /// </summary>
        /// <param name="fixture">Shared fixture that builds the Stage-1 and Stage-2 <c>prolangc</c> compilers.</param>
        public FormatCommandTests(PackageBuildTests.CompilerFixture fixture)
        {
            ArgumentNullException.ThrowIfNull(fixture);
            _fixture = fixture;
        }

        #endregion

        #region Public Methods

        [Fact]
        public void FormatCommand_CheckMode_ReportsUnformattedWithoutModifying()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("fmt_check");
            string file = scratch.File("dirty.prl");
            const string Dirty = "func main()\n{\nlet x: int = 1  \n}\n";
            const string Clean = "func main()\n{\n    let x: int = 1\n}\n";
            File.WriteAllText(file, Dirty);

            StringWriter stdout = new StringWriter();
            StringWriter stderr = new StringWriter();

            int checkExit = FormatCommand.Run(["--check", file], TextReader.Null, stdout, stderr);

            Assert.Equal(1, checkExit);
            Assert.Equal($"needs formatting: {file}", PackageBuildTests.Normalize(stdout.ToString()));
            Assert.Equal(string.Empty, stderr.ToString());
            Assert.Equal(Dirty, File.ReadAllText(file));

            stdout = new StringWriter();
            stderr = new StringWriter();

            int formatExit = FormatCommand.Run([file], TextReader.Null, stdout, stderr);

            Assert.Equal(0, formatExit);
            Assert.Equal($"formatted {file}", PackageBuildTests.Normalize(stdout.ToString()));
            Assert.Equal(string.Empty, stderr.ToString());
            Assert.Equal(Clean, File.ReadAllText(file));

            stdout = new StringWriter();
            stderr = new StringWriter();

            int recheckExit = FormatCommand.Run(["--check", file], TextReader.Null, stdout, stderr);

            Assert.Equal(0, recheckExit);
            Assert.Equal(string.Empty, stdout.ToString());
            Assert.Equal(string.Empty, stderr.ToString());
        }

        [Fact]
        public void FormatCommand_DirectoryTraversal_FormatsNestedPrlAndSkipsBuildDirs()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("fmt_dir");
            string subDir = Path.Combine(scratch.Path, "src");
            string binDir = Path.Combine(scratch.Path, "bin");
            string objDir = Path.Combine(scratch.Path, "obj");
            Directory.CreateDirectory(subDir);
            Directory.CreateDirectory(binDir);
            Directory.CreateDirectory(objDir);

            string aFile = Path.Combine(scratch.Path, "a.prl");
            string bFile = Path.Combine(subDir, "b.prl");
            string noteFile = Path.Combine(scratch.Path, "readme.txt");
            string binFile = Path.Combine(binDir, "generated.prl");
            string objFile = Path.Combine(objDir, "temp.prl");

            const string Dirty = "func f()\n{\nreturn\n}\n";
            const string Clean = "func f()\n{\n    return\n}\n";
            File.WriteAllText(aFile, Dirty);
            File.WriteAllText(bFile, Dirty);
            File.WriteAllText(noteFile, Dirty);
            File.WriteAllText(binFile, Dirty);
            File.WriteAllText(objFile, Dirty);

            StringWriter stdout = new StringWriter();
            StringWriter stderr = new StringWriter();

            int exit = FormatCommand.Run([scratch.Path], TextReader.Null, stdout, stderr);

            Assert.Equal(0, exit);
            Assert.Equal(string.Empty, stderr.ToString());
            Assert.Equal(string.Join("\n", $"formatted {aFile}", $"formatted {bFile}"), PackageBuildTests.Normalize(stdout.ToString()));
            Assert.Equal(Clean, File.ReadAllText(aFile));
            Assert.Equal(Clean, File.ReadAllText(bFile));
            Assert.Equal(Dirty, File.ReadAllText(noteFile));
            Assert.Equal(Dirty, File.ReadAllText(binFile));
            Assert.Equal(Dirty, File.ReadAllText(objFile));
        }

        [Fact]
        public void FormatCommand_IndentAndTabOptions_AreHonored()
        {
            const string Source = "func main()\n{\nif (true)\n{\nreturn\n}\n}\n";

            StringWriter outTwo = new StringWriter();
            StringWriter errTwo = new StringWriter();
            int exitTwo = FormatCommand.Run(["--indent=2", "--stdin"], new StringReader(Source), outTwo, errTwo);

            Assert.Equal(0, exitTwo);
            Assert.Equal(string.Empty, errTwo.ToString());
            Assert.Equal("func main()\n{\n  if (true)\n  {\n    return\n  }\n}\n", outTwo.ToString());

            StringWriter outTabs = new StringWriter();
            StringWriter errTabs = new StringWriter();
            int exitTabs = FormatCommand.Run(["--tabs", "-"], new StringReader(Source), outTabs, errTabs);

            Assert.Equal(0, exitTabs);
            Assert.Equal(string.Empty, errTabs.ToString());
            Assert.Equal("func main()\n{\n\tif (true)\n\t{\n\t\treturn\n\t}\n}\n", outTabs.ToString());
        }

        [Fact]
        public void FormatCommand_InvalidArguments_FailWithNonZeroExit()
        {
            StringWriter stdout = new StringWriter();
            StringWriter stderr = new StringWriter();
            Assert.Equal(1, FormatCommand.Run([], TextReader.Null, stdout, stderr));
            Assert.Contains("need at least one file or directory path", stderr.ToString(), StringComparison.Ordinal);

            stdout = new StringWriter();
            stderr = new StringWriter();
            Assert.Equal(1, FormatCommand.Run(["--unknown-flag"], TextReader.Null, stdout, stderr));
            Assert.Contains("unrecognised option '--unknown-flag'", stderr.ToString(), StringComparison.Ordinal);

            stdout = new StringWriter();
            stderr = new StringWriter();
            Assert.Equal(1, FormatCommand.Run(["--indent=0", "--stdin"], new StringReader(string.Empty), stdout, stderr));
            Assert.Contains("invalid indent size '0'", stderr.ToString(), StringComparison.Ordinal);

            stdout = new StringWriter();
            stderr = new StringWriter();
            Assert.Equal(1, FormatCommand.Run(["no_such_file_12345.prl"], TextReader.Null, stdout, stderr));
            Assert.Contains("does not exist", stderr.ToString(), StringComparison.Ordinal);
        }

        [Fact]
        public void FormatCommand_PreservesUtf8BomRawStringsAndBlockComments()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("fmt_bom");
            string file = scratch.File("sample.prl");
            const string Input =
                "// em-dash \u2014 comment  \r\n"
                + "func main()\r\n"
                + "{\r\n"
                + "/*\r\n"
                + "  keep  block  comment\r\n"
                + "*/\r\n"
                + "let raw: string = \"\"\"\r\n"
                + "  keep  raw\r\n"
                + "    indented\r\n"
                + "\"\"\"\r\n"
                + "if (true) {\r\n"
                + "print(raw)\r\n"
                + "} else {\r\n"
                + "print(\"no\")\r\n"
                + "}\r\n"
                + "}\r\n";
            const string Expected =
                "// em-dash \u2014 comment\r\n"
                + "func main()\r\n"
                + "{\r\n"
                + "    /*\r\n"
                + "  keep  block  comment\r\n"
                + "*/\r\n"
                + "    let raw: string = \"\"\"\r\n"
                + "  keep  raw\r\n"
                + "    indented\r\n"
                + "\"\"\"\r\n"
                + "    if (true) {\r\n"
                + "        print(raw)\r\n"
                + "    } else {\r\n"
                + "        print(\"no\")\r\n"
                + "    }\r\n"
                + "}\r\n";

            byte[] bom = [0xEF, 0xBB, 0xBF];
            byte[] inputBytes = [.. bom, .. System.Text.Encoding.UTF8.GetBytes(Input)];
            File.WriteAllBytes(file, inputBytes);

            StringWriter stdout = new StringWriter();
            StringWriter stderr = new StringWriter();
            int exit = FormatCommand.Run([file], TextReader.Null, stdout, stderr);

            Assert.Equal(0, exit);
            byte[] actualBytes = File.ReadAllBytes(file);
            byte[] expectedBytes = [.. bom, .. System.Text.Encoding.UTF8.GetBytes(Expected)];
            Assert.Equal(expectedBytes, actualBytes);
        }

        [Fact]
        public void FormatCommand_StdoutMode_PrintsFormattedWithoutWritingFile()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("fmt_stdout");
            string file = scratch.File("demo.prl");
            const string Dirty = "func main()\n{\nlet x: int = 1\n}";
            const string Clean = "func main()\n{\n    let x: int = 1\n}";
            File.WriteAllText(file, Dirty);

            StringWriter stdout = new StringWriter();
            StringWriter stderr = new StringWriter();
            int exit = FormatCommand.Run(["--stdout", file], TextReader.Null, stdout, stderr);

            Assert.Equal(0, exit);
            Assert.Equal(string.Empty, stderr.ToString());
            Assert.Equal(Clean, stdout.ToString());
            Assert.Equal(Dirty, File.ReadAllText(file));
        }

        [Fact]
        public void ProLangAndProLangCFormat_ProduceByteIdenticalOutputAcrossAllStages()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("fmt_cli_parity");
            string srcDir = Path.Combine(scratch.Path, "pkg");
            string nestedDir = Path.Combine(srcDir, "sub");
            string ignoredDir = Path.Combine(srcDir, "obj");
            Directory.CreateDirectory(nestedDir);
            Directory.CreateDirectory(ignoredDir);

            const string Dirty =
                "// header \u2014 unicode  \r\n"
                + "extern func win32_demo(\r\n"
                + "a: int,\r\n"
                + "b: int) : int\r\n"
                + "\r\n"
                + "func demo(xs: List<Point>) : bool\r\n"
                + "{\r\n"
                + "xs->push(Point {\r\n"
                + "x: 1,\r\n"
                + "y: 2\r\n"
                + "})\r\n"
                + "let ok: bool = a == 1\r\n"
                + "&& b == 2\r\n"
                + "|| c == 3\r\n"
                + "if (ok) {\r\n"
                + "/*\r\n"
                + "  keep comment\r\n"
                + "*/\r\n"
                + "let s: string = \"\"\"\r\n"
                + "  keep raw\r\n"
                + "\"\"\"\r\n"
                + "return true\r\n"
                + "} else {\r\n"
                + "return false\r\n"
                + "}\r\n"
                + "}\r\n";

            const string Expected =
                "// header \u2014 unicode\r\n"
                + "extern func win32_demo(\r\n"
                + "    a: int,\r\n"
                + "    b: int) : int\r\n"
                + "\r\n"
                + "func demo(xs: List<Point>) : bool\r\n"
                + "{\r\n"
                + "    xs->push(Point {\r\n"
                + "        x: 1,\r\n"
                + "        y: 2\r\n"
                + "    })\r\n"
                + "    let ok: bool = a == 1\r\n"
                + "        && b == 2\r\n"
                + "        || c == 3\r\n"
                + "    if (ok) {\r\n"
                + "        /*\r\n"
                + "  keep comment\r\n"
                + "*/\r\n"
                + "        let s: string = \"\"\"\r\n"
                + "  keep raw\r\n"
                + "\"\"\"\r\n"
                + "        return true\r\n"
                + "    } else {\r\n"
                + "        return false\r\n"
                + "    }\r\n"
                + "}\r\n";

            string fileCSharp = Path.Combine(scratch.Path, "cs.prl");
            string fileStage1 = Path.Combine(scratch.Path, "s1.prl");
            string fileStage2 = Path.Combine(srcDir, "s2.prl");
            string fileNested = Path.Combine(nestedDir, "nested.prl");
            string fileIgnored = Path.Combine(ignoredDir, "skip.prl");

            byte[] dirtyBytes = System.Text.Encoding.UTF8.GetBytes(Dirty);
            File.WriteAllBytes(fileCSharp, dirtyBytes);
            File.WriteAllBytes(fileStage1, dirtyBytes);
            File.WriteAllBytes(fileStage2, dirtyBytes);
            File.WriteAllBytes(fileNested, dirtyBytes);
            File.WriteAllBytes(fileIgnored, dirtyBytes);

            // 1. C# `prolang format` via dotnet
            string prolangDll = Path.Combine(Path.GetDirectoryName(typeof(Program).Assembly.Location)!, "ProLang.dll");
            RunResult csRun = PackageBuildTests.Run("dotnet", [prolangDll, "format", fileCSharp]);
            Assert.True(csRun.Succeeded, csRun.Describe());

            // 2. Stage-1 `prolangc format`
            RunResult s1Check = PackageBuildTests.Run(_fixture.Stage1Exe, ["format", "--check", fileStage1]);
            Assert.NotEqual(0, s1Check.ExitCode);
            Assert.Equal($"needs formatting: {fileStage1}", PackageBuildTests.Normalize(s1Check.StandardOutput));
            Assert.Equal(dirtyBytes, File.ReadAllBytes(fileStage1));

            RunResult s1Format = PackageBuildTests.Run(_fixture.Stage1Exe, ["format", fileStage1]);
            Assert.True(s1Format.Succeeded, s1Format.Describe());

            // 3. Stage-2 native `prolangc format` on a directory (recursive, skips obj/)
            RunResult s2CheckBefore = PackageBuildTests.Run(_fixture.Stage2Exe, ["format", "--check", srcDir]);
            Assert.Equal(1, s2CheckBefore.ExitCode);

            RunResult s2Format = PackageBuildTests.Run(_fixture.Stage2Exe, ["format", srcDir]);
            Assert.True(s2Format.Succeeded, s2Format.Describe());

            RunResult s2CheckAfter = PackageBuildTests.Run(_fixture.Stage2Exe, ["format", "--check", srcDir]);
            Assert.True(s2CheckAfter.Succeeded, s2CheckAfter.Describe());

            byte[] expectedBytes = System.Text.Encoding.UTF8.GetBytes(Expected);
            Assert.Equal(expectedBytes, File.ReadAllBytes(fileCSharp));
            Assert.Equal(expectedBytes, File.ReadAllBytes(fileStage1));
            Assert.Equal(expectedBytes, File.ReadAllBytes(fileStage2));
            Assert.Equal(expectedBytes, File.ReadAllBytes(fileNested));
            Assert.Equal(dirtyBytes, File.ReadAllBytes(fileIgnored));

            // 4. Verify `--stdout` and `--indent 2` on native Stage-2 `prolangc format`
            RunResult s2Stdout = PackageBuildTests.Run(_fixture.Stage2Exe, ["format", "--stdout", "--indent", "2", fileStage2]);
            Assert.True(s2Stdout.Succeeded, s2Stdout.Describe());
            Assert.Contains("\n  xs->push(Point {\n    x: 1,", s2Stdout.StandardOutput.Replace("\r\n", "\n"), StringComparison.Ordinal);
        }

        #endregion

    }
}
