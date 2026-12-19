using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

using ProLang.Compiler;
using ProLang.Tests.Infrastructure;

namespace ProLang.Tests.Compiler
{
    public sealed class X64SelfHostingBootstrapTests
    {

        #region Public Methods

        [Fact]
        public void NativeStage2Compiler_CompilesAndRunsCollectionsMipsDisasmAndSelfHostedExamplesNatively()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("x64_stage2_examples");
            string stage1Exe = BuildStage1ProLangC(scratch.Path);
            string stage2Exe = BootstrapStage2(stage1Exe, scratch.Path);
            string stdDir = Path.Combine(TestPaths.RepoRoot, "std");

            // 1. examples/26-collections/collections_demo.prl -> native PE32+ .exe
            string ex26Src = Path.Combine(TestPaths.RepoRoot, "examples", "26-collections", "collections_demo.prl");
            string ex26Exe = Path.Combine(scratch.Path, "ex26_native.exe");
            RunResult build26 = RunExecutable(stage2Exe, ["build", ex26Src, "--target", "x86_64", "--std", stdDir, "-o", ex26Exe]);
            Assert.True(build26.Succeeded, build26.Describe());
            RunResult run26 = RunExecutable(ex26Exe, []);
            Assert.Equal(0, run26.ExitCode);
            string[] lines26 = run26.StandardOutput.Trim().Split(Environment.NewLine);
            Assert.Equal("list=4:40,10,has20=True", lines26[0]);

            // 2. examples/27-mips-disasm/mips_disasm_demo.prl -> native PE32+ .exe
            string ex27Src = Path.Combine(TestPaths.RepoRoot, "examples", "27-mips-disasm", "mips_disasm_demo.prl");
            string ex27Exe = Path.Combine(scratch.Path, "ex27_native.exe");
            RunResult build27 = RunExecutable(stage2Exe, ["build", ex27Src, "--target", "x86_64", "--std", stdDir, "-o", ex27Exe]);
            Assert.True(build27.Succeeded, build27.Describe());
            RunResult run27 = RunExecutable(ex27Exe, []);
            Assert.Equal(0, run27.ExitCode);
            Assert.Contains("08900000: 27bdfff0  addiu $sp, $sp, -16", run27.StandardOutput, StringComparison.Ordinal);

            // 3. examples/28-self-hosted-mips-compiler/self_hosted_mips_demo.prl -> native PE32+ .exe
            string ex28Src = Path.Combine(TestPaths.RepoRoot, "examples", "28-self-hosted-mips-compiler", "self_hosted_mips_demo.prl");
            string ex28Exe = Path.Combine(scratch.Path, "ex28_native.exe");
            RunResult build28 = RunExecutable(stage2Exe, ["build", ex28Src, "--target", "x86_64", "--std", stdDir, "-o", ex28Exe]);
            Assert.True(build28.Succeeded, build28.Describe());
            RunResult run28 = RunExecutable(ex28Exe, []);
            Assert.Equal(0, run28.ExitCode);
            Assert.Contains("parse_errors=0 codegen_errors=0 validate_errors=0", run28.StandardOutput, StringComparison.Ordinal);
        }

        [Fact]
        public void NativeStage2Compiler_CompilesAndRunsSnakeExampleWithGlobalsCharElifAndConsole()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("x64_stage2_snake");
            string stage1Exe = BuildStage1ProLangC(scratch.Path);
            string stage2Exe = BootstrapStage2(stage1Exe, scratch.Path);
            string stdDir = Path.Combine(TestPaths.RepoRoot, "std");

            string snakeSrc = Path.Combine(TestPaths.RepoRoot, "examples", "12-snake", "snake.prl");
            string snakeExe = Path.Combine(scratch.Path, "snake_native.exe");

            RunResult buildSnake = RunExecutable(stage2Exe, ["build", snakeSrc, "--target", "x86_64", "--std", stdDir, "-o", snakeExe]);
            Assert.True(buildSnake.Succeeded, buildSnake.Describe());
            Assert.True(File.Exists(snakeExe));
            Assert.Contains("0 validation errors", buildSnake.StandardOutput, StringComparison.Ordinal);

            RunResult disasmSnake = RunExecutable(stage2Exe, ["disasm", snakeExe, "--validate"]);
            Assert.True(disasmSnake.Succeeded, disasmSnake.Describe());
            Assert.Contains("OK: 0 validation errors", disasmSnake.StandardOutput, StringComparison.Ordinal);

            // Launch native snake.exe briefly to verify frames render & snake advances deterministically
            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = snakeExe,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = scratch.Path,
            };
            using Process proc = Process.Start(psi)
                ?? throw new InvalidOperationException($"Failed to launch '{snakeExe}'.");
            Thread.Sleep(450);
            bool stillRunning = !proc.HasExited;
            if (stillRunning)
            {
                proc.Kill(entireProcessTree: true);
            }
            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(5_000);

            Assert.True(stillRunning, $"snake.exe exited unexpectedly with code {proc.ExitCode}; stderr={stderr}");
            Assert.Equal(string.Empty, stderr);
            Assert.True(stdout.Length >= 1600, $"Expected at least 2 rendered 40x20 frames, got {stdout.Length} chars.");

            string frame1 = stdout.Substring(0, 800);
            string frame2 = stdout.Substring(800, 800);
            int head1 = frame1.IndexOf('@');
            int food1 = frame1.IndexOf('*');
            int head2 = frame2.IndexOf('@');
            Assert.Equal((28, 8), (head1 % 40, head1 / 40));
            Assert.Equal((31, 14), (food1 % 40, food1 / 40));
            Assert.Equal((28, 9), (head2 % 40, head2 / 40));
        }

        [Fact]
        public void NativeStage2Compiler_CompilesPhaseCCollectionsArgsAndFsProgramNatively()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("x64_phase_c_features");
            string stage1Exe = BuildStage1ProLangC(scratch.Path);
            string stage2Exe = BootstrapStage2(stage1Exe, scratch.Path);
            string stdDir = Path.Combine(TestPaths.RepoRoot, "std");

            string srcPath = Path.Combine(scratch.Path, "phase_c_app.prl");
            const string source = """
                import "io"
                import "fs"
                import "collections/list"
                import "collections/hashmap"
                import "collections/bytebuf"

                enum Color
                {
                    RED = 10,
                    GREEN = 20,
                    BLUE = 30
                }

                struct Pair
                {
                    key: string;
                    val: int;
                }

                func main(args: [string]) : int
                {
                    let items: List<Pair> = List<Pair>->new()
                    items->push(Pair { key: "r", val: Color.RED })
                    items->push(Pair { key: "g", val: Color.GREEN })
                    items->push(Pair { key: "b", val: Color.BLUE })

                    let map: HashMap<string, int> = HashMap<string, int>->new()
                    let i: int = 0
                    while (i < items->len())
                    {
                        let p: Pair = items->get(i)
                        map->set(p.key, p.val)
                        i = i + 1
                    }

                    let sum: int = map->get_or("r", 0) + map->get_or("g", 0) + map->get_or("b", 0)
                    print("sum=" + string(sum) + " argc=" + string(args.len))
                    if (args.len >= 2)
                    {
                        print("args=" + args[0] + ":" + args[1])
                    }

                    // Write & read back bytes using native Win32 CreateFileA/WriteFile/ReadFile
                    let out_file: string = args[2]
                    let bb: ByteBuffer = ByteBuffer->new()
                    bb->push_ascii("NATIVE-FS-OK")
                    writeFileBytes(out_file, bb->as_slice())
                    let roundtrip: string = readFile(out_file)
                    print("fs=" + roundtrip + " exists=" + string(fileExists(out_file)))
                    return sum
                }
                """;
            File.WriteAllText(srcPath, source);

            string appExe = Path.Combine(scratch.Path, "phase_c_app.exe");
            RunResult buildApp = RunExecutable(stage2Exe, ["build", srcPath, "--target", "x86_64", "--std", stdDir, "-o", appExe]);
            Assert.True(buildApp.Succeeded, buildApp.Describe());
            Assert.Contains("0 validation errors", buildApp.StandardOutput, StringComparison.Ordinal);

            string fsProbeFile = Path.Combine(scratch.Path, "probe.txt");
            RunResult runApp = RunExecutable(appExe, ["alpha", "beta", fsProbeFile]);
            Assert.Equal(60, runApp.ExitCode);
            string[] lines = runApp.StandardOutput.Trim().Split(Environment.NewLine);
            Assert.Equal(
                [
                    "sum=60 argc=3",
                    "args=alpha:beta",
                    "fs=NATIVE-FS-OK exists=True",
                ],
                lines);
        }

        [Fact]
        public void SelfHostingBootstrap_Stage2CompilesItselfIntoByteIdenticalStage3AndRunsAllTargets()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("x64_bootstrap_fixpoint");
            string stage1Exe = BuildStage1ProLangC(scratch.Path);
            string stage2Exe = BootstrapStage2(stage1Exe, scratch.Path);

            string cliPath = Path.Combine(TestPaths.RepoRoot, "compiler", "cli.prl");
            string stdDir = Path.Combine(TestPaths.RepoRoot, "std");
            string stage3Exe = Path.Combine(scratch.Path, "prolangc_stage3.exe");

            // 1. Native Stage-2 (zero .NET, zero CRT) compiles compiler/cli.prl -> Stage-3
            RunResult buildStage3 = RunExecutable(stage2Exe, ["build", cliPath, "--target", "x86_64", "--std", stdDir, "-o", stage3Exe]);
            Assert.True(buildStage3.Succeeded, buildStage3.Describe());
            Assert.True(File.Exists(stage3Exe));
            Assert.Contains("0 validation errors", buildStage3.StandardOutput, StringComparison.Ordinal);

            // 2. Verify Stage-2 === Stage-3 BYTE-FOR-BYTE (exact SHA-256 fixpoint!)
            byte[] stage2Bytes = File.ReadAllBytes(stage2Exe);
            byte[] stage3Bytes = File.ReadAllBytes(stage3Exe);
            Assert.Equal(stage2Bytes.Length, stage3Bytes.Length);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(stage2Bytes)), Convert.ToHexString(SHA256.HashData(stage3Bytes)));

            // 3. Verify Stage-3 natively executes `version`, builds & runs hello_x64.prl, builds & runs hello_mips.prl in VM,
            //    and emits + validates COFF `.obj` and ELF64 `.o`!
            RunResult versionRun = RunExecutable(stage3Exe, ["version"]);
            Assert.True(versionRun.Succeeded, versionRun.Describe());
            Assert.Equal("prolangc 0.2.0 (targets: mipsel-allegrex, x86_64-windows-pe)", versionRun.StandardOutput.Trim());

            string helloX64 = Path.Combine(TestPaths.RepoRoot, "compiler", "samples", "hello_x64.prl");
            string helloX64Out = Path.Combine(scratch.Path, "hello_s3.exe");
            RunResult buildX64 = RunExecutable(stage3Exe, ["build", helloX64, "--target", "x86_64", "-o", helloX64Out]);
            Assert.True(buildX64.Succeeded, buildX64.Describe());
            RunResult runHello = RunExecutable(helloX64Out, []);
            Assert.Equal(42, runHello.ExitCode);

            string helloMips = Path.Combine(TestPaths.RepoRoot, "compiler", "samples", "hello_mips.prl");
            RunResult runMips = RunExecutable(stage3Exe, ["build", helloMips, "--target", "mips", "--run"]);
            Assert.True(runMips.Succeeded, runMips.Describe());
            Assert.Contains("vm result: $v0=222 (1631 steps)", runMips.StandardOutput, StringComparison.Ordinal);

            string cInterop = Path.Combine(TestPaths.RepoRoot, "compiler", "samples", "c_interop_lib.prl");
            string coffOut = Path.Combine(scratch.Path, "c_interop_s3.obj");
            string elfOut = Path.Combine(scratch.Path, "c_interop_s3.o");
            Assert.True(RunExecutable(stage3Exe, ["build", cInterop, "--target", "x86_64", "--format", "coff", "-o", coffOut]).Succeeded);
            Assert.True(RunExecutable(stage3Exe, ["build", cInterop, "--target", "x86_64-linux", "--format", "elf", "-o", elfOut]).Succeeded);
            Assert.Contains("OK: 0 validation errors", RunExecutable(stage3Exe, ["disasm", coffOut, "--validate"]).StandardOutput, StringComparison.Ordinal);
            Assert.Contains("OK: 0 validation errors", RunExecutable(stage3Exe, ["disasm", elfOut, "--validate"]).StandardOutput, StringComparison.Ordinal);
        }

        #endregion

        #region Private Methods

        private static string BootstrapStage2(string stage1Exe, string scratchRoot)
        {
            string cliPath = Path.Combine(TestPaths.RepoRoot, "compiler", "cli.prl");
            string stdDir = Path.Combine(TestPaths.RepoRoot, "std");
            string stage2Exe = Path.Combine(scratchRoot, "prolangc_stage2.exe");

            RunResult build = RunExecutable(stage1Exe, ["build", cliPath, "--target", "x86_64", "--std", stdDir, "-o", stage2Exe]);
            Assert.True(build.Succeeded, build.Describe());
            Assert.True(File.Exists(stage2Exe));
            Assert.Contains("0 validation errors", build.StandardOutput, StringComparison.Ordinal);

            return stage2Exe;
        }

        private static string BuildStage1ProLangC(string scratchRoot)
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

            if (!process.WaitForExit(60_000))
            {
                process.Kill(entireProcessTree: true);
                return new RunResult(-1, stdout.ToString(), stderr.ToString(), TimedOut: true);
            }

            process.WaitForExit();
            return new RunResult(process.ExitCode, stdout.ToString(), stderr.ToString(), TimedOut: false);
        }

        #endregion

    }
}
