using System.Diagnostics;

namespace ProLang.CodeGen.ZeroPsp
{
    /// <summary>
    /// Host-side build helper that compiles an emitted Zero C# PSP project into <c>EBOOT.PBP</c> using <c>ZeroPsp.Sdk</c>.
    /// </summary>
    /// <remarks>
    /// Auto-detects <c>ilc.exe</c>, <c>clang</c>/<c>zig</c>, <c>ld.lld</c>, and <c>libcompiler_rt.a</c> before invoking <c>dotnet build -c Release -p:ZeroTarget=psp</c>.
    /// </remarks>
    internal static class ZeroPspBuilder
    {
        #region Public Methods

        /// <summary>
        /// Builds the emitted <c>&lt;moduleName&gt;.csproj</c> in <paramref name="outputDirectory"/> to produce <c>EBOOT.PBP</c>.
        /// </summary>
        /// <param name="outputDirectory">Directory containing the emitted <c>.csproj</c> and C# sources.</param>
        /// <param name="moduleName">Module and project file base name.</param>
        /// <param name="zeroPspSdkPath">Optional explicit override for <c>ZeroPspSdkPath</c>.</param>
        /// <returns>A <see cref="ZeroPspBuildResult"/> describing build outcome, produced <c>EBOOT.PBP</c> path, and captured logs.</returns>
        /// <remarks>
        /// Fails first with actionable error messages if the project file, <c>ilc.exe</c>, <c>clang</c>/<c>zig</c>, or <c>ld.lld</c> cannot be located.
        /// </remarks>
        public static ZeroPspBuildResult Build(string outputDirectory, string moduleName, string? zeroPspSdkPath = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
            ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);

            string projectPath = Path.Combine(outputDirectory, $"{moduleName}.csproj");

            if (!File.Exists(projectPath))
            {
                return ZeroPspBuildResult.Failure($"Emitted PSP project file was not found: '{projectPath}'.");
            }

            if (!string.IsNullOrWhiteSpace(zeroPspSdkPath))
            {
                string fullSdkPath = Path.GetFullPath(zeroPspSdkPath);
                string propsPath = Path.Combine(fullSdkPath, "src", "ZeroPsp.Build", "build", "ZeroPsp.Build.props");

                if (!File.Exists(propsPath))
                {
                    return ZeroPspBuildResult.Failure(
                        $"Specified --psp-sdk directory '{fullSdkPath}' does not contain '{propsPath}'.");
                }
            }

            string? ilcPath = ResolveIlcPath();

            if (ilcPath is null)
            {
                return ZeroPspBuildResult.Failure(
                    "NativeAOT-LLVM ilc.exe was not found under '%LOCALAPPDATA%\\Programs\\ZeroPsp\\ilc-*\\tools\\ilc.exe'.");
            }

            if (!TryResolveCompiler(out string? clangPath, out string? clangSubcommand, out string? targetTriple, out string? compilerError))
            {
                return ZeroPspBuildResult.Failure(compilerError ?? "MIPS32 LLVM compiler (clang with mipsel target or zig) was not found.");
            }

            string? lldPath = ResolveToolPath("ld.lld", GetLlvmSearchDirs());

            if (lldPath is null)
            {
                return ZeroPspBuildResult.Failure("LLVM linker 'ld.lld' was not found on PATH or standard LLVM installation directories.");
            }

            string? compilerRtPath = ResolveCompilerRtPath();

            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = "dotnet",
                WorkingDirectory = outputDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            startInfo.ArgumentList.Add("build");
            startInfo.ArgumentList.Add(projectPath);
            startInfo.ArgumentList.Add("-c");
            startInfo.ArgumentList.Add("Release");
            startInfo.ArgumentList.Add("--disable-build-servers");
            startInfo.ArgumentList.Add("-nodeReuse:false");
            startInfo.ArgumentList.Add("-p:ZeroTarget=psp");
            startInfo.ArgumentList.Add($"-p:ZeroPspIlcPath={ilcPath}");
            startInfo.ArgumentList.Add($"-p:ZeroPspClangPath={clangPath}");
            startInfo.ArgumentList.Add($"-p:ZeroPspLldPath={lldPath}");

            if (!string.IsNullOrWhiteSpace(clangSubcommand))
            {
                startInfo.ArgumentList.Add($"-p:ZeroPspClangSubcommand={clangSubcommand}");
            }

            if (!string.IsNullOrWhiteSpace(targetTriple))
            {
                startInfo.ArgumentList.Add($"-p:ZeroPspTargetTriple={targetTriple}");
            }

            if (!string.IsNullOrWhiteSpace(compilerRtPath))
            {
                startInfo.ArgumentList.Add($"-p:ZeroPspCompilerRtPath={compilerRtPath}");
            }

            if (!string.IsNullOrWhiteSpace(zeroPspSdkPath))
            {
                startInfo.ArgumentList.Add($"-p:ZeroPspSdkPath={Path.GetFullPath(zeroPspSdkPath)}");
            }

            using Process? process = Process.Start(startInfo);

            if (process is null)
            {
                return ZeroPspBuildResult.Failure("Failed to start 'dotnet build' process for PSP build.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            Task.WaitAll(stdoutTask, stderrTask);

            string stdout = stdoutTask.Result;
            string stderr = stderrTask.Result;

            if (process.ExitCode != 0)
            {
                return ZeroPspBuildResult.Failure(
                    $"PSP build failed with exit code {process.ExitCode}.",
                    stdout,
                    stderr);
            }

            string ebootPath = Path.Combine(outputDirectory, "bin", "Release", "net11.0", "psp", "EBOOT.PBP");

            if (!File.Exists(ebootPath))
            {
                return ZeroPspBuildResult.Failure(
                    $"dotnet build succeeded, but expected EBOOT.PBP was not found at '{ebootPath}'.",
                    stdout,
                    stderr);
            }

            return ZeroPspBuildResult.Success(ebootPath, stdout, stderr);
        }

        #endregion

        #region Private Methods

        private static string[] GetLlvmSearchDirs()
        {
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

            return
            [
                string.IsNullOrWhiteSpace(programFiles) ? string.Empty : Path.Combine(programFiles, "LLVM", "bin"),
                string.IsNullOrWhiteSpace(programFilesX86) ? string.Empty : Path.Combine(programFilesX86, "LLVM", "bin"),
            ];
        }

        private static string[] GetZigSearchDirs()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            return
            [
                string.IsNullOrWhiteSpace(localAppData) ? string.Empty : Path.Combine(localAppData, "Microsoft", "WinGet", "Links"),
            ];
        }

        private static string? ResolveCompilerRtPath()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            if (string.IsNullOrWhiteSpace(localAppData))
            {
                return null;
            }

            string candidate = Path.Combine(localAppData, "Programs", "ZeroPsp", "lib", "mipsel", "libcompiler_rt.a");

            return File.Exists(candidate) ? candidate : null;
        }

        private static string? ResolveIlcPath()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            if (string.IsNullOrWhiteSpace(localAppData))
            {
                return null;
            }

            string zeroPspPrograms = Path.Combine(localAppData, "Programs", "ZeroPsp");

            if (!Directory.Exists(zeroPspPrograms))
            {
                return null;
            }

            string exeName = OperatingSystem.IsWindows() ? "ilc.exe" : "ilc";

            return Directory.EnumerateDirectories(zeroPspPrograms, "ilc-*")
                .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
                .Select(d => Path.Combine(d, "tools", exeName))
                .FirstOrDefault(File.Exists);
        }

        private static string? ResolveToolPath(string toolName, string[] fallbackDirs)
        {
            string exeName = OperatingSystem.IsWindows() ? $"{toolName}.exe" : toolName;
            string? pathEnv = Environment.GetEnvironmentVariable("PATH");

            if (!string.IsNullOrWhiteSpace(pathEnv))
            {
                foreach (string segment in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    string candidate = Path.Combine(segment, exeName);

                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }

            foreach (string dir in fallbackDirs)
            {
                if (string.IsNullOrWhiteSpace(dir))
                {
                    continue;
                }

                string candidate = Path.Combine(dir, exeName);

                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }

        private static bool TestClangSupportsMipsel(string clangExe)
        {
            if (string.IsNullOrWhiteSpace(clangExe) || !File.Exists(clangExe))
            {
                return false;
            }

            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = clangExe,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            startInfo.ArgumentList.Add("--print-targets");

            try
            {
                using Process? process = Process.Start(startInfo);

                if (process is null)
                {
                    return false;
                }

                string stdout = process.StandardOutput.ReadToEnd();
                process.WaitForExit();

                return stdout.Contains("mipsel", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static bool TryResolveCompiler(
            out string? clangPath,
            out string? clangSubcommand,
            out string? targetTriple,
            out string? errorMessage)
        {
            clangSubcommand = null;
            targetTriple = null;
            errorMessage = null;

            string? resolvedClang = ResolveToolPath("clang", GetLlvmSearchDirs());

            if (resolvedClang is not null && TestClangSupportsMipsel(resolvedClang))
            {
                clangPath = resolvedClang;

                return true;
            }

            string? resolvedZig = ResolveToolPath("zig", GetZigSearchDirs());

            if (resolvedZig is not null)
            {
                clangPath = resolvedZig;
                clangSubcommand = "cc";
                targetTriple = "mipsel-freestanding-eabi";

                return true;
            }

            clangPath = null;
            errorMessage = resolvedClang is not null
                ? $"Found clang at '{resolvedClang}', but it does not support the 'mipsel' LLVM target, and 'zig' was not found."
                : "MIPS32 LLVM compiler ('clang' with mipsel target or 'zig') was not found.";

            return false;
        }

        #endregion
    }

    /// <summary>
    /// Outcome of building an emitted Zero C# PSP project into <c>EBOOT.PBP</c>.
    /// </summary>
    /// <remarks>
    /// Carries captured <c>dotnet build</c> stdout/stderr alongside either <see cref="EbootPath"/> or <see cref="ErrorMessage"/>.
    /// </remarks>
    internal sealed class ZeroPspBuildResult
    {
        #region Properties

        /// <summary>Gets the full path to the generated <c>EBOOT.PBP</c> when <see cref="Succeeded"/> is <see langword="true"/>.</summary>
        public string? EbootPath { get; }

        /// <summary>Gets the failure summary when <see cref="Succeeded"/> is <see langword="false"/>.</summary>
        public string? ErrorMessage { get; }

        /// <summary>Gets the captured standard error output from <c>dotnet build</c>.</summary>
        public string StandardError { get; }

        /// <summary>Gets the captured standard output from <c>dotnet build</c>.</summary>
        public string StandardOutput { get; }

        /// <summary>Gets a value indicating whether <c>EBOOT.PBP</c> was produced successfully.</summary>
        public bool Succeeded { get; }

        #endregion

        #region Constructors

        private ZeroPspBuildResult(bool succeeded, string? ebootPath, string? errorMessage, string standardOutput, string standardError)
        {
            Succeeded = succeeded;
            EbootPath = ebootPath;
            ErrorMessage = errorMessage;
            StandardOutput = standardOutput;
            StandardError = standardError;
        }

        #endregion

        #region Public Methods

        /// <summary>Creates a failed <see cref="ZeroPspBuildResult"/>.</summary>
        public static ZeroPspBuildResult Failure(string errorMessage, string standardOutput = "", string standardError = "")
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(errorMessage);

            return new ZeroPspBuildResult(false, null, errorMessage, standardOutput, standardError);
        }

        /// <summary>Creates a successful <see cref="ZeroPspBuildResult"/>.</summary>
        public static ZeroPspBuildResult Success(string ebootPath, string standardOutput, string standardError)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(ebootPath);

            return new ZeroPspBuildResult(true, ebootPath, null, standardOutput, standardError);
        }

        #endregion
    }
}
