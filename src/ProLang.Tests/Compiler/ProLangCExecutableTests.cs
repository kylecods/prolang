using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;

using ProLang.Compiler;
using ProLang.Tests.Infrastructure;

namespace ProLang.Tests.Compiler
{
    public sealed class ProLangCExecutableTests
    {

        #region Public Methods

        [Fact]
        public void ProLangCAndMipsDisasmExecutables_BuildDisasmValidateAndRunElfAndBinEndToEnd()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("prolangc_exe_e2e");
            string binDir = Path.Combine(scratch.Path, "bin");
            Directory.CreateDirectory(binDir);

            // 1. Compile unified self-hosted compiler executable (`prolangc.exe`) and standalone `mips-disasm.exe`
            string cliSource = Path.Combine(TestPaths.RepoRoot, "compiler", "cli.prl");
            string disasmSource = Path.Combine(TestPaths.RepoRoot, "tools", "mips-disasm", "main.prl");

            CompileResult cliBuild = CompilerHarness.CompileToFile(binDir, cliSource);
            Assert.True(cliBuild.Succeeded, cliBuild.DiagnosticText);
            bool cliLauncherOk = AppHost.TryCreate(cliBuild.AssemblyPath!, windowsGui: false, out string? prolangcExe, out string? cliErr);
            Assert.True(cliLauncherOk, cliErr);
            Assert.True(File.Exists(prolangcExe!), $"Missing launcher: {prolangcExe}");

            CompileResult disasmBuild = CompilerHarness.CompileToFile(binDir, disasmSource);
            Assert.True(disasmBuild.Succeeded, disasmBuild.DiagnosticText);
            bool disasmLauncherOk = AppHost.TryCreate(disasmBuild.AssemblyPath!, windowsGui: false, out string? disasmExe, out string? disasmErr);
            Assert.True(disasmLauncherOk, disasmErr);
            Assert.True(File.Exists(disasmExe!), $"Missing launcher: {disasmExe}");

            // 2. Write a real ProLang guest program to disk
            string guestPath = Path.Combine(scratch.Path, "sample.prl");
            const string guestSource = """
                @[psp_import(module = "sceDisplay", nid = 0x984C27E7)]
                extern func sceDisplayWaitVblankStart() : int

                func pick_max<T>(a: T, b: T) : T
                {
                    if (a > b)
                    {
                        return a
                    }
                    return b
                }

                func sum_slice(xs: [int]) : int
                {
                    let acc: int = 0
                    let i: int = 0
                    while (i < xs.len)
                    {
                        acc = acc + xs[i]
                        i = i + 1
                    }
                    return acc
                }

                func main() : int
                {
                    let nums: [int; 4] = [10, 20, 30, 40]
                    let p: *mut int = &mut nums[1]
                    p.* = 25
                    let total: int = sum_slice(nums)
                    let packed: uint32 = allegrex_ins(0x12340000, 0x00AB, 0, 8)
                    let low: uint32 = allegrex_ext(packed, 0, 8)
                    let best: int = pick_max<int>(total, 100)
                    asm { "sync", "nop" }
                    return best + low
                }
                """;
            File.WriteAllText(guestPath, guestSource);

            // 3. Verify `prolangc version`
            RunResult versionRun = RunExecutable(prolangcExe!, ["version"]);
            Assert.True(versionRun.Succeeded, versionRun.Describe());
            Assert.Equal("prolangc 0.2.0 (targets: mipsel-allegrex, x86_64-windows-pe)", versionRun.StandardOutput.Trim());

            // 4. `prolangc build sample.prl -o sample.o --disasm --run`
            string elfPath = Path.Combine(scratch.Path, "sample.o");
            RunResult buildElf = RunExecutable(prolangcExe!, ["build", guestPath, "-o", elfPath, "--disasm", "--run"]);
            Assert.True(buildElf.Succeeded, buildElf.Describe());
            Assert.True(File.Exists(elfPath));
            Assert.Contains("  ins ", buildElf.StandardOutput, StringComparison.Ordinal);
            Assert.Contains("  ext ", buildElf.StandardOutput, StringComparison.Ordinal);
            Assert.Contains("  sync", buildElf.StandardOutput, StringComparison.Ordinal);
            Assert.Contains("0 validation errors", buildElf.StandardOutput, StringComparison.Ordinal);
            Assert.Contains("vm result: $v0=276", buildElf.StandardOutput, StringComparison.Ordinal);

            // Verify real ELF32-LE MIPS header on disk
            byte[] elfBytes = File.ReadAllBytes(elfPath);
            Assert.Equal((byte)0x7F, elfBytes[0]);
            Assert.Equal((byte)'E', elfBytes[1]);
            Assert.Equal((byte)'L', elfBytes[2]);
            Assert.Equal((byte)'F', elfBytes[3]);
            Assert.Equal((ushort)1, BinaryPrimitives.ReadUInt16LittleEndian(elfBytes.AsSpan(16, 2))); // ET_REL
            Assert.Equal((ushort)8, BinaryPrimitives.ReadUInt16LittleEndian(elfBytes.AsSpan(18, 2))); // EM_MIPS

            // 5. `prolangc disasm sample.o --validate --base 08900000`
            RunResult disasmElf = RunExecutable(prolangcExe!, ["disasm", elfPath, "--validate", "--base", "08900000"]);
            Assert.True(disasmElf.Succeeded, disasmElf.Describe());
            Assert.Contains("  ins ", disasmElf.StandardOutput, StringComparison.Ordinal);
            Assert.Contains("  ext ", disasmElf.StandardOutput, StringComparison.Ordinal);
            Assert.Contains("OK: 0 validation errors", disasmElf.StandardOutput, StringComparison.Ordinal);

            // 6. `prolangc run sample.o` (executes the ELF32 .o directly from disk!)
            RunResult runElf = RunExecutable(prolangcExe!, ["run", elfPath]);
            Assert.True(runElf.Succeeded, runElf.Describe());
            Assert.Contains("vm result: $v0=276", runElf.StandardOutput, StringComparison.Ordinal);

            // 7. `prolangc build sample.prl --format bin -o sample.bin` + standalone `mips-disasm.exe` on both `.o` and `.bin`
            string binPath = Path.Combine(scratch.Path, "sample.bin");
            RunResult buildBin = RunExecutable(prolangcExe!, ["build", guestPath, "--format", "bin", "-o", binPath]);
            Assert.True(buildBin.Succeeded, buildBin.Describe());
            Assert.True(File.Exists(binPath));
            Assert.Equal(0, new FileInfo(binPath).Length % 4);

            RunResult toolElf = RunExecutable(disasmExe!, ["--validate", "--base", "08900000", elfPath]);
            Assert.True(toolElf.Succeeded, toolElf.Describe());
            Assert.Contains("OK: 0 validation errors", toolElf.StandardOutput, StringComparison.Ordinal);

            RunResult toolBin = RunExecutable(disasmExe!, ["--validate", "--base", "08900000", binPath]);
            Assert.True(toolBin.Succeeded, toolBin.Describe());
            Assert.Contains("OK: 0 validation errors", toolBin.StandardOutput, StringComparison.Ordinal);

            // 8. Verify `--target x86_64` emits a standalone native Windows PE32+ .exe that exits with 276 (matching MIPS VM!)
            string nativeExePath = Path.Combine(scratch.Path, "sample_x64.exe");
            RunResult buildX64 = RunExecutable(prolangcExe!, ["build", guestPath, "--target", "x86_64", "--std", Path.Combine(TestPaths.RepoRoot, "std"), "-o", nativeExePath]);
            Assert.True(buildX64.Succeeded, buildX64.Describe());
            Assert.True(File.Exists(nativeExePath));
            Assert.Contains("0 validation errors", buildX64.StandardOutput, StringComparison.Ordinal);

            RunResult nativeRun = RunExecutable(nativeExePath, []);
            Assert.Equal(276, nativeRun.ExitCode);

            RunResult disasmPe = RunExecutable(prolangcExe!, ["disasm", nativeExePath, "--validate"]);
            Assert.True(disasmPe.Succeeded, disasmPe.Describe());
            Assert.Contains("OK: 0 validation errors", disasmPe.StandardOutput, StringComparison.Ordinal);
        }

        #endregion

        #region Private Methods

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

        #endregion

    }
}
