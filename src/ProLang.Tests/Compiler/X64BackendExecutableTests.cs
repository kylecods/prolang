using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;

using ProLang.Compiler;
using ProLang.Tests.Infrastructure;

namespace ProLang.Tests.Compiler
{
    public sealed class X64BackendExecutableTests
    {

        #region Public Methods

        [Fact]
        public void NativeX64_All14AllegrexIntrinsics_ExecuteNativelyWithExactResults()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("x64_native_allegrex");
            string prolangcExe = BuildProLangC(scratch.Path);

            string srcPath = Path.Combine(scratch.Path, "allegrex_x64.prl");
            const string source = """
                func main() : int
                {
                    let passed: int = 0

                    if (allegrex_ext(0xABCD1234, 8, 8) == 0x12) { passed = passed + 1 }
                    if (allegrex_ins(0x12340000, 0x00AB, 0, 8) == 0x123400AB) { passed = passed + 1 }
                    if (allegrex_rotr(0x12345678, 8) == 0x78123456) { passed = passed + 1 }
                    let shift: uint32 = 16
                    if (allegrex_rotr(0x12345678, shift) == 0x56781234) { passed = passed + 1 }
                    if (allegrex_wsbw(0x12345678) == 0x78563412) { passed = passed + 1 }
                    if (allegrex_wsbh(0x12345678) == 0x34127856) { passed = passed + 1 }
                    if (allegrex_seb(0x000000FF) == (0 - 1)) { passed = passed + 1 }
                    if (allegrex_seh(0x0000FFFE) == (0 - 2)) { passed = passed + 1 }
                    if (allegrex_min(10, 0 - 5) == (0 - 5)) { passed = passed + 1 }
                    if (allegrex_max(10, 0 - 5) == 10) { passed = passed + 1 }
                    if (allegrex_clz(0x00010000) == 15) { passed = passed + 1 }
                    if (allegrex_clo(0xFFF00000) == 12) { passed = passed + 1 }
                    if (allegrex_bitrev(0x80000001) == 0x80000001 && allegrex_bitrev(0x00000001) == 0x80000000) { passed = passed + 1 }
                    let acc: int = allegrex_madd(100, 7, 6)
                    let acc2: int = allegrex_msub(acc, 5, 4)
                    if (acc == 142 && acc2 == 122) { passed = passed + 1 }

                    return passed
                }
                """;
            File.WriteAllText(srcPath, source);

            string exePath = Path.Combine(scratch.Path, "allegrex_x64.exe");
            RunResult build = RunExecutable(prolangcExe, ["build", srcPath, "--target", "x86_64", "--std", Path.Combine(TestPaths.RepoRoot, "std"), "-o", exePath]);
            Assert.True(build.Succeeded, build.Describe());
            Assert.Contains("0 validation errors", build.StandardOutput, StringComparison.Ordinal);

            RunResult run = RunExecutable(exePath, []);
            Assert.Equal(14, run.ExitCode);
        }

        [Fact]
        public void NativeX64_ExternDllFfiAndPrint_RunsHelloX64SampleNatively()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("x64_native_hello");
            string prolangcExe = BuildProLangC(scratch.Path);

            string samplePath = Path.Combine(TestPaths.RepoRoot, "compiler", "samples", "hello_x64.prl");
            string exePath = Path.Combine(scratch.Path, "hello_x64.exe");

            RunResult build = RunExecutable(prolangcExe, ["build", samplePath, "--target", "x86_64", "-o", exePath]);
            Assert.True(build.Succeeded, build.Describe());
            Assert.True(File.Exists(exePath));
            Assert.Contains("0 validation errors", build.StandardOutput, StringComparison.Ordinal);

            VerifyPe32PlusHeader(File.ReadAllBytes(exePath));

            RunResult run = RunExecutable(exePath, []);
            Assert.Equal(42, run.ExitCode);
            string[] lines = run.StandardOutput.Trim().Split(Environment.NewLine);
            Assert.Equal(
                [
                    "Hello from native x86-64 ProLang!",
                    "100",
                    "-12345",
                    "42",
                    "Win32 GetCurrentProcessId OK",
                    "1",
                ],
                lines);

            RunResult disasm = RunExecutable(prolangcExe, ["disasm", exePath, "--validate"]);
            Assert.True(disasm.Succeeded, disasm.Describe());
            Assert.Contains("OK: 0 validation errors", disasm.StandardOutput, StringComparison.Ordinal);
        }

        [Fact]
        public void NativeX64_HelloMipsSample_MatchesMipsVmExitCode222()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("x64_native_hello_mips");
            string prolangcExe = BuildProLangC(scratch.Path);

            string samplePath = Path.Combine(TestPaths.RepoRoot, "compiler", "samples", "hello_mips.prl");
            string exePath = Path.Combine(scratch.Path, "hello_mips_x64.exe");

            RunResult build = RunExecutable(prolangcExe, ["build", samplePath, "--target", "x86_64", "-o", exePath]);
            Assert.True(build.Succeeded, build.Describe());
            Assert.Contains("0 validation errors", build.StandardOutput, StringComparison.Ordinal);

            VerifyPe32PlusHeader(File.ReadAllBytes(exePath));

            RunResult run = RunExecutable(exePath, []);
            Assert.Equal(222, run.ExitCode);
        }

        [Fact]
        public void NativeX64_MinimalPrint_ZeroNegativeAndPositiveIntegersAndStrings()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("x64_native_print");
            string prolangcExe = BuildProLangC(scratch.Path);

            string srcPath = Path.Combine(scratch.Path, "print_test.prl");
            const string source = """
                func main() : int
                {
                    print("alpha")
                    print(0)
                    print(7)
                    print(0 - 987654321)
                    print("omega")
                    return 0
                }
                """;
            File.WriteAllText(srcPath, source);

            string exePath = Path.Combine(scratch.Path, "print_test.exe");
            RunResult build = RunExecutable(prolangcExe, ["build", srcPath, "--target", "x86_64", "--std", Path.Combine(TestPaths.RepoRoot, "std"), "-o", exePath]);
            Assert.True(build.Succeeded, build.Describe());

            RunResult run = RunExecutable(exePath, []);
            Assert.Equal(0, run.ExitCode);
            string[] lines = run.StandardOutput.Trim().Split(Environment.NewLine);
            Assert.Equal(["alpha", "0", "7", "-987654321", "omega"], lines);
        }

        #endregion

        #region Private Methods

        private static string BuildProLangC(string scratchRoot)
        {
            string binDir = Path.Combine(scratchRoot, "bin");
            Directory.CreateDirectory(binDir);

            string cliSource = Path.Combine(TestPaths.RepoRoot, "compiler", "cli.prl");
            CompileResult cliBuild = CompilerHarness.CompileToFile(binDir, cliSource);
            Assert.True(cliBuild.Succeeded, cliBuild.DiagnosticText);

            bool ok = AppHost.TryCreate(cliBuild.AssemblyPath!, windowsGui: false, out string? exePath, out string? err);
            Assert.True(ok, err);
            Assert.True(File.Exists(exePath!), $"Missing launcher: {exePath}");

            return exePath!;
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

            using Process process = Process.Start(startInfo)
                ?? throw new InvalidOperationException($"Failed to start '{executablePath}'.");

            StringBuilder stdout = new StringBuilder();
            StringBuilder stderr = new StringBuilder();
            process.OutputDataReceived += (_, e) => { if (e.Data is not null) { stdout.AppendLine(e.Data); } };
            process.ErrorDataReceived += (_, e) => { if (e.Data is not null) { stderr.AppendLine(e.Data); } };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            process.StandardInput.Close();

            if (!process.WaitForExit(30_000))
            {
                process.Kill(entireProcessTree: true);
                return new RunResult(-1, stdout.ToString(), stderr.ToString(), TimedOut: true);
            }

            process.WaitForExit();
            return new RunResult(process.ExitCode, stdout.ToString(), stderr.ToString(), TimedOut: false);
        }

        private static void VerifyPe32PlusHeader(byte[] pe)
        {
            Assert.True(pe.Length >= 0x200);
            Assert.Equal((byte)'M', pe[0]);
            Assert.Equal((byte)'Z', pe[1]);

            int peOff = BinaryPrimitives.ReadInt32LittleEndian(pe.AsSpan(0x3C, 4));
            Assert.Equal((byte)'P', pe[peOff]);
            Assert.Equal((byte)'E', pe[peOff + 1]);
            Assert.Equal((byte)0, pe[peOff + 2]);
            Assert.Equal((byte)0, pe[peOff + 3]);

            ushort machine = BinaryPrimitives.ReadUInt16LittleEndian(pe.AsSpan(peOff + 4, 2));
            Assert.Equal((ushort)0x8664, machine);

            ushort magic = BinaryPrimitives.ReadUInt16LittleEndian(pe.AsSpan(peOff + 24, 2));
            Assert.Equal((ushort)0x020B, magic);
        }

        #endregion

    }
}
