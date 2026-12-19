using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;

using ProLang.Compiler;
using ProLang.Tests.Infrastructure;

namespace ProLang.Tests.Compiler
{
    public sealed class X64ObjectAndFfiTests
    {

        #region Public Methods

        [Fact]
        public void CoffObj_LinksWithRealCProgramViaZigCcAndExecutesBidirectionalFfiNatively()
        {
            string? zigPath = FindTool("zig");
            if (zigPath is null)
            {
                return;
            }

            using ScratchDirectory scratch = ScratchDirectory.Create("x64_coff_c_interop");
            string prolangcExe = BuildProLangC(scratch.Path);

            string libPrlPath = Path.Combine(TestPaths.RepoRoot, "compiler", "samples", "c_interop_lib.prl");
            string objPath = Path.Combine(scratch.Path, "c_interop_lib.obj");

            RunResult buildObj = RunExecutable(prolangcExe, ["build", libPrlPath, "--target", "x86_64", "--format", "coff", "-o", objPath]);
            Assert.True(buildObj.Succeeded, buildObj.Describe());
            Assert.True(File.Exists(objPath));
            Assert.Contains("COFF x86_64 .obj", buildObj.StandardOutput, StringComparison.Ordinal);
            Assert.Contains("0 validation errors", buildObj.StandardOutput, StringComparison.Ordinal);

            // Verify COFF AMD64 header bytes
            byte[] coff = File.ReadAllBytes(objPath);
            Assert.Equal((ushort)0x8664, BinaryPrimitives.ReadUInt16LittleEndian(coff.AsSpan(0, 2)));
            Assert.Equal((ushort)2, BinaryPrimitives.ReadUInt16LittleEndian(coff.AsSpan(2, 2)));
            Assert.Equal((ushort)0, BinaryPrimitives.ReadUInt16LittleEndian(coff.AsSpan(16, 2)));

            // Verify `prolangc disasm` auto-detects and validates COFF `.obj`
            RunResult disasmObj = RunExecutable(prolangcExe, ["disasm", objPath, "--validate"]);
            Assert.True(disasmObj.Succeeded, disasmObj.Describe());
            Assert.Contains("OK: 0 validation errors", disasmObj.StandardOutput, StringComparison.Ordinal);

            // Write real C host that calls ProLang functions AND provides 6-arg + string C callbacks
            string hostCPath = Path.Combine(scratch.Path, "host.c");
            const string hostC = """
                #include <stdint.h>
                #include <stdio.h>
                #include <string.h>

                extern int64_t prolang_compute_with_c(int64_t x, int64_t y, int64_t z, int64_t w, int64_t u, int64_t v);
                extern int64_t prolang_sum8(int64_t a, int64_t b, int64_t c, int64_t d, int64_t e, int64_t f, int64_t g, int64_t h);
                extern uint32_t prolang_allegrex_mix(uint32_t v);

                int64_t c_weighted_sum6(int64_t a, int64_t b, int64_t c, int64_t d, int64_t e, int64_t f)
                {
                    return (a * 1) + (b * 2) + (c * 3) + (d * 4) + (e * 5) + (f * 6);
                }

                int64_t c_str_len(const char* s)
                {
                    return (int64_t)strlen(s);
                }

                int main(void)
                {
                    int64_t r1 = prolang_compute_with_c(1, 2, 3, 4, 5, 6);
                    int64_t r2 = prolang_sum8(10, 20, 30, 40, 50, 60, 70, 80);
                    uint32_t r3 = prolang_allegrex_mix(0x12345678u);
                    printf("compute=%lld sum8=%lld mix=%08X\n", (long long)r1, (long long)r2, r3);
                    return (r1 == 102 && r2 == 360 && r3 == 0x56341278u) ? 0 : 1;
                }
                """;
            File.WriteAllText(hostCPath, hostC);

            string linkedExe = Path.Combine(scratch.Path, "linked_interop.exe");
            RunResult linkRun = RunExecutable(zigPath, ["cc", "-target", "x86_64-windows-gnu", hostCPath, objPath, "-o", linkedExe]);
            Assert.True(linkRun.Succeeded, linkRun.Describe());
            Assert.True(File.Exists(linkedExe));

            RunResult execRun = RunExecutable(linkedExe, []);
            Assert.Equal(0, execRun.ExitCode);
            Assert.Equal("compute=102 sum8=360 mix=56341278", execRun.StandardOutput.Trim());
        }

        [Fact]
        public void Elf64Object_SystemVAbi_LinksCleanlyWithLinuxLldViaZigCcAndDisassembles()
        {
            string? zigPath = FindTool("zig");
            if (zigPath is null)
            {
                return;
            }

            using ScratchDirectory scratch = ScratchDirectory.Create("x64_elf64_sysv_link");
            string prolangcExe = BuildProLangC(scratch.Path);

            string libPrlPath = Path.Combine(TestPaths.RepoRoot, "compiler", "samples", "c_interop_lib.prl");
            string elfObjPath = Path.Combine(scratch.Path, "c_interop_lib.o");

            RunResult buildElf = RunExecutable(prolangcExe, ["build", libPrlPath, "--target", "x86_64-linux", "--format", "elf", "-o", elfObjPath]);
            Assert.True(buildElf.Succeeded, buildElf.Describe());
            Assert.True(File.Exists(elfObjPath));
            Assert.Contains("ELF64-LE x86_64 .o", buildElf.StandardOutput, StringComparison.Ordinal);
            Assert.Contains("0 validation errors", buildElf.StandardOutput, StringComparison.Ordinal);

            // Verify ELF64-LE EM_X86_64 header bytes
            byte[] elf = File.ReadAllBytes(elfObjPath);
            Assert.Equal((byte)0x7F, elf[0]);
            Assert.Equal((byte)'E', elf[1]);
            Assert.Equal((byte)'L', elf[2]);
            Assert.Equal((byte)'F', elf[3]);
            Assert.Equal((byte)2, elf[4]); // ELFCLASS64
            Assert.Equal((byte)1, elf[5]); // ELFDATA2LSB
            Assert.Equal((ushort)1, BinaryPrimitives.ReadUInt16LittleEndian(elf.AsSpan(16, 2)));  // ET_REL
            Assert.Equal((ushort)62, BinaryPrimitives.ReadUInt16LittleEndian(elf.AsSpan(18, 2))); // EM_X86_64

            // Verify `prolangc disasm` auto-detects and validates ELF64 x86-64 `.o`
            RunResult disasmElf = RunExecutable(prolangcExe, ["disasm", elfObjPath, "--validate"]);
            Assert.True(disasmElf.Succeeded, disasmElf.Describe());
            Assert.Contains("OK: 0 validation errors", disasmElf.StandardOutput, StringComparison.Ordinal);

            // Link our hand-emitted ELF64 `.o` with a real C host using LLVM/LLD for x86_64-linux-musl!
            string hostCPath = Path.Combine(scratch.Path, "linux_host.c");
            const string hostC = """
                #include <stdint.h>
                #include <string.h>

                extern int64_t prolang_compute_with_c(int64_t x, int64_t y, int64_t z, int64_t w, int64_t u, int64_t v);
                extern int64_t prolang_sum8(int64_t a, int64_t b, int64_t c, int64_t d, int64_t e, int64_t f, int64_t g, int64_t h);
                extern uint32_t prolang_allegrex_mix(uint32_t v);

                int64_t c_weighted_sum6(int64_t a, int64_t b, int64_t c, int64_t d, int64_t e, int64_t f)
                {
                    return a + b + c + d + e + f;
                }

                int64_t c_str_len(const char* s)
                {
                    return (int64_t)strlen(s);
                }

                int main(void)
                {
                    int64_t r = prolang_compute_with_c(1, 2, 3, 4, 5, 6) + prolang_sum8(1, 2, 3, 4, 5, 6, 7, 8);
                    uint32_t m = prolang_allegrex_mix(0x12345678u);
                    return (int)(r + m);
                }
                """;
            File.WriteAllText(hostCPath, hostC);

            string linkedLinux = Path.Combine(scratch.Path, "linked_linux_elf");
            RunResult linkRun = RunExecutable(zigPath, ["cc", "-target", "x86_64-linux-musl", hostCPath, elfObjPath, "-o", linkedLinux]);
            Assert.True(linkRun.Succeeded, linkRun.Describe());
            Assert.True(File.Exists(linkedLinux));

            byte[] linuxExe = File.ReadAllBytes(linkedLinux);
            Assert.Equal((byte)0x7F, linuxExe[0]);
            Assert.Equal((byte)'E', linuxExe[1]);
            Assert.Equal((byte)2, linuxExe[4]); // ELFCLASS64
            Assert.Equal((ushort)62, BinaryPrimitives.ReadUInt16LittleEndian(linuxExe.AsSpan(18, 2))); // EM_X86_64
        }

        [Fact]
        public void NativePeExe_MoreThanFourArgsInternalAndWin32Ffi_ExecutesNativelyOnWindows()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("x64_pe_stack_args_ffi");
            string prolangcExe = BuildProLangC(scratch.Path);

            string srcPath = Path.Combine(scratch.Path, "win64_ffi6.prl");
            const string source = """
                @[extern(lib = "kernel32", symbol = "lstrlenA")]
                extern func win_lstrlen(s: string) : int

                @[extern(lib = "kernel32", symbol = "GetStdHandle")]
                extern func win_get_std_handle(n: int) : int64

                @[extern(lib = "kernel32", symbol = "WriteFile")]
                extern func win_write_file(h: int64, buf: string, len: uint32, written: *mut uint32, overlapped: int64) : int

                func sum7(a: int, b: int, c: int, d: int, e: int, f: int, g: int) : int
                {
                    return (a * 1) + (b * 2) + (c * 3) + (d * 4) + (e * 5) + (f * 6) + (g * 7)
                }

                func main() : int
                {
                    let slen: int = win_lstrlen("HelloWin64")
                    print(slen)

                    let wsum: int = sum7(1, 2, 3, 4, 5, 6, 7)
                    print(wsum)

                    let h: int64 = win_get_std_handle(0 - 11)
                    let written: uint32 = 0
                    let ok: int = win_write_file(h, "DIRECT-5ARG-WRITEFILE\n", 22, &mut written, 0)
                    print(ok)
                    print(written)

                    return wsum
                }
                """;
            File.WriteAllText(srcPath, source);

            string exePath = Path.Combine(scratch.Path, "win64_ffi6.exe");
            RunResult build = RunExecutable(prolangcExe, ["build", srcPath, "--target", "x86_64", "--std", Path.Combine(TestPaths.RepoRoot, "std"), "-o", exePath]);
            Assert.True(build.Succeeded, build.Describe());
            Assert.Contains("0 validation errors", build.StandardOutput, StringComparison.Ordinal);

            RunResult run = RunExecutable(exePath, []);
            Assert.Equal(140, run.ExitCode);
            string[] lines = run.StandardOutput.Trim().Split(Environment.NewLine);
            Assert.Equal(["10", "140", "DIRECT-5ARG-WRITEFILE", "1", "22"], lines);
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

            if (!process.WaitForExit(120_000))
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
