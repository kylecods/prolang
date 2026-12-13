using System.Security;
using System.Text;

namespace ProLang.CodeGen.ZeroPsp
{
    /// <summary>
    /// Emits the MSBuild project (<c>&lt;moduleName&gt;.csproj</c>) and <c>build-psp.ps1</c> script for a Zero C# PSP output directory.
    /// </summary>
    /// <remarks>
    /// Supports both a local sibling <c>csharp-psp-sdk</c> checkout via <c>ZeroPspSdkPath</c> and packaged <c>ZeroPsp.Sdk</c> NuGet consumption via <c>ZeroPspUsePackage</c>.
    /// </remarks>
    internal static class ZeroPspProjectEmitter
    {
        #region Fields

        private const int MaxParentProbeDepth = 8;

        #endregion

        #region Public Methods

        /// <summary>
        /// Writes <c>&lt;moduleName&gt;.csproj</c> and <c>build-psp.ps1</c> into <paramref name="outputDirectory"/>.
        /// </summary>
        /// <param name="moduleName">Module and project file base name.</param>
        /// <param name="outputDirectory">Destination directory for the generated project.</param>
        /// <param name="zeroPspSdkPath">Optional explicit path to <c>csharp-psp-sdk</c>.</param>
        /// <remarks>
        /// Automatically resolves a sibling <c>csharp-psp-sdk</c> checkout when <paramref name="zeroPspSdkPath"/> is <see langword="null"/>, falling back to <c>ZeroPsp.Sdk</c> NuGet package mode when unavailable.
        /// </remarks>
        public static void Emit(string moduleName, string outputDirectory, string? zeroPspSdkPath = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);
            ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);

            Directory.CreateDirectory(outputDirectory);

            string? resolvedSdkPath = ResolveZeroPspSdkPath(zeroPspSdkPath);
            string escapedSdkPath = SecurityElement.Escape(resolvedSdkPath ?? string.Empty) ?? string.Empty;
            string pspTitle = SecurityElement.Escape(ZeroPspBackend.SanitizePspModuleName(moduleName)) ?? "ProLangApp";

            string csprojContent = BuildProjectXml(escapedSdkPath, pspTitle);
            string csprojPath = Path.Combine(outputDirectory, $"{moduleName}.csproj");
            File.WriteAllText(csprojPath, csprojContent, Encoding.UTF8);

            string buildScriptContent = BuildPowerShellScript(moduleName);
            string buildScriptPath = Path.Combine(outputDirectory, "build-psp.ps1");
            File.WriteAllText(buildScriptPath, buildScriptContent, Encoding.UTF8);
        }

        /// <summary>
        /// Resolves the <c>csharp-psp-sdk</c> root path from an explicit override or by probing parent directories for a sibling checkout.
        /// </summary>
        /// <param name="explicitPath">Optional explicit <c>ZeroPspSdkPath</c> value.</param>
        /// <returns>The resolved full SDK root path, or <see langword="null"/> if no local checkout was found.</returns>
        /// <remarks>
        /// Checks for <c>src/ZeroPsp.Build/build/ZeroPsp.Build.props</c> to validate candidate directories.
        /// </remarks>
        public static string? ResolveZeroPspSdkPath(string? explicitPath = null)
        {
            if (!string.IsNullOrWhiteSpace(explicitPath))
            {
                return Path.GetFullPath(explicitPath);
            }

            foreach (string root in GetProbeStartDirectories())
            {
                DirectoryInfo? current = new DirectoryInfo(root);

                for (int depth = 0; depth <= MaxParentProbeDepth && current is not null; depth++)
                {
                    if (HasSdkBuildFiles(current.FullName))
                    {
                        return current.FullName;
                    }

                    string sibling = Path.Combine(current.FullName, "csharp-psp-sdk");

                    if (HasSdkBuildFiles(sibling))
                    {
                        return Path.GetFullPath(sibling);
                    }

                    current = current.Parent;
                }
            }

            return null;
        }

        #endregion

        #region Private Methods

        private static string BuildPowerShellScript(string moduleName)
        {
            return $$"""
                <#
                .SYNOPSIS
                    Builds the Zero C# ProLang PSP project into EBOOT.PBP via ZeroPsp.Sdk.
                #>
                [CmdletBinding()]
                param(
                    [ValidateSet('Release', 'Debug')]
                    [string]$Configuration = 'Release',
                    [string]$IlcPath = '',
                    [string]$ClangPath = '',
                    [string]$LldPath = '',
                    [string]$CompilerRt = '',
                    [string]$ZeroPspSdkPath = ''
                )

                Set-StrictMode -Version Latest
                $ErrorActionPreference = 'Stop'

                function Resolve-ToolPath {
                    param(
                        [string]$ExplicitPath,
                        [string]$ToolName,
                        [string[]]$FallbackDirs
                    )

                    if (-not [string]::IsNullOrWhiteSpace($ExplicitPath)) {
                        return $ExplicitPath
                    }

                    $cmd = Get-Command $ToolName -ErrorAction SilentlyContinue
                    if ($null -ne $cmd) {
                        return $cmd.Source
                    }

                    foreach ($dir in $FallbackDirs) {
                        if (-not [string]::IsNullOrWhiteSpace($dir)) {
                            $candidate = Join-Path $dir "$ToolName.exe"
                            if (Test-Path $candidate) {
                                return $candidate
                            }
                        }
                    }

                    return ''
                }

                function Test-ClangSupportsMipsel {
                    param([string]$ClangExe)
                    if ([string]::IsNullOrWhiteSpace($ClangExe) -or -not (Test-Path $ClangExe)) {
                        return $false
                    }
                    $targets = & $ClangExe --print-targets 2>$null | Out-String
                    return $targets -match '\bmipsel\b'
                }

                $projectPath = Join-Path $PSScriptRoot '{{moduleName}}.csproj'
                if (-not (Test-Path $projectPath)) {
                    throw "Project file was not found: '$projectPath'."
                }

                $llvmDirs = @(
                    (Join-Path $env:ProgramFiles 'LLVM\bin'),
                    (Join-Path ${env:ProgramFiles(x86)} 'LLVM\bin')
                )
                $zigDirs = @(
                    (Join-Path $env:LOCALAPPDATA 'Microsoft\WinGet\Links')
                )

                $resolvedClang = Resolve-ToolPath -ExplicitPath $ClangPath -ToolName 'clang' -FallbackDirs $llvmDirs
                $resolvedClangSubcommand = ''
                $resolvedTargetTriple = ''
                $resolvedLld = Resolve-ToolPath -ExplicitPath $LldPath -ToolName 'ld.lld' -FallbackDirs $llvmDirs

                if ([string]::IsNullOrWhiteSpace($ClangPath) -and -not (Test-ClangSupportsMipsel -ClangExe $resolvedClang)) {
                    $resolvedZig = Resolve-ToolPath -ExplicitPath '' -ToolName 'zig' -FallbackDirs $zigDirs
                    if (-not [string]::IsNullOrWhiteSpace($resolvedZig)) {
                        $resolvedClang = $resolvedZig
                        $resolvedClangSubcommand = 'cc'
                        $resolvedTargetTriple = 'mipsel-freestanding-eabi'
                    }
                }

                if ([string]::IsNullOrWhiteSpace($resolvedClang) -or [string]::IsNullOrWhiteSpace($resolvedLld)) {
                    throw 'MIPS32 LLVM compiler (clang with mipsel target or zig) and ld.lld were not found.'
                }

                if ([string]::IsNullOrWhiteSpace($resolvedClangSubcommand) -and -not (Test-ClangSupportsMipsel -ClangExe $resolvedClang)) {
                    throw "Found clang at '$resolvedClang', but it was built without the 'mipsel' LLVM target."
                }

                $resolvedIlc = $IlcPath
                if ([string]::IsNullOrWhiteSpace($resolvedIlc)) {
                    $ilcCandidates = Get-ChildItem (Join-Path $env:LOCALAPPDATA 'Programs\ZeroPsp\ilc-*\tools\ilc.exe') -ErrorAction SilentlyContinue | Sort-Object FullName -Descending
                    if ($null -ne $ilcCandidates) {
                        $firstIlc = $ilcCandidates | Select-Object -First 1
                        if ($null -ne $firstIlc) {
                            $resolvedIlc = $firstIlc.FullName
                        }
                    }
                }

                if ([string]::IsNullOrWhiteSpace($resolvedIlc) -or -not (Test-Path $resolvedIlc)) {
                    throw 'NativeAOT-LLVM ilc.exe was not found under %LOCALAPPDATA%\Programs\ZeroPsp\ilc-*\tools\ilc.exe.'
                }

                $resolvedCompilerRt = $CompilerRt
                if ([string]::IsNullOrWhiteSpace($resolvedCompilerRt)) {
                    $defaultCompilerRt = Join-Path $env:LOCALAPPDATA 'Programs\ZeroPsp\lib\mipsel\libcompiler_rt.a'
                    if (Test-Path $defaultCompilerRt) {
                        $resolvedCompilerRt = $defaultCompilerRt
                    }
                }

                $dotnetArgs = [System.Collections.Generic.List[string]]::new()
                $dotnetArgs.Add('build')
                $dotnetArgs.Add($projectPath)
                $dotnetArgs.Add('-c')
                $dotnetArgs.Add($Configuration)
                $dotnetArgs.Add('-p:ZeroTarget=psp')
                $dotnetArgs.Add("-p:ZeroPspIlcPath=$resolvedIlc")
                $dotnetArgs.Add("-p:ZeroPspClangPath=$resolvedClang")
                $dotnetArgs.Add("-p:ZeroPspLldPath=$resolvedLld")

                if (-not [string]::IsNullOrWhiteSpace($resolvedClangSubcommand)) {
                    $dotnetArgs.Add("-p:ZeroPspClangSubcommand=$resolvedClangSubcommand")
                }
                if (-not [string]::IsNullOrWhiteSpace($resolvedTargetTriple)) {
                    $dotnetArgs.Add("-p:ZeroPspTargetTriple=$resolvedTargetTriple")
                }
                if (-not [string]::IsNullOrWhiteSpace($resolvedCompilerRt)) {
                    $dotnetArgs.Add("-p:ZeroPspCompilerRtPath=$resolvedCompilerRt")
                }
                if (-not [string]::IsNullOrWhiteSpace($ZeroPspSdkPath)) {
                    $dotnetArgs.Add("-p:ZeroPspSdkPath=$ZeroPspSdkPath")
                }

                & dotnet @dotnetArgs
                if ($LASTEXITCODE -ne 0) {
                    exit $LASTEXITCODE
                }

                $ebootPath = Join-Path $PSScriptRoot "bin\$Configuration\net11.0\psp\EBOOT.PBP"
                if (Test-Path $ebootPath) {
                    Write-Host "Built PSP package: $ebootPath" -ForegroundColor Green
                }
                """;
        }

        private static string BuildProjectXml(string escapedSdkPath, string pspTitle)
        {
            return $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <ZeroPspSdkPath Condition="'$(ZeroPspSdkPath)' == ''">{escapedSdkPath}</ZeroPspSdkPath>
                    <ZeroPspUsePackage Condition="'$(ZeroPspUsePackage)' == '' and ('$(ZeroPspSdkPath)' == '' or !Exists('$(ZeroPspSdkPath)\src\ZeroPsp.Build\build\ZeroPsp.Build.props'))">true</ZeroPspUsePackage>
                  </PropertyGroup>

                  <Import Project="$(ZeroPspSdkPath)\src\ZeroPsp.Build\build\ZeroPsp.Build.props"
                          Condition="'$(ZeroPspUsePackage)' != 'true' and Exists('$(ZeroPspSdkPath)\src\ZeroPsp.Build\build\ZeroPsp.Build.props')" />

                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net11.0</TargetFramework>
                    <LangVersion>15</LangVersion>
                    <Nullable>enable</Nullable>
                    <ImplicitUsings>disable</ImplicitUsings>
                    <!-- Required strictly for ProLangZeroPspRuntime.cs pointer calls into ZeroPsp.Sys syscalls. -->
                    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
                    <EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>
                    <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>
                    <ZeroPspTitle>{pspTitle}</ZeroPspTitle>
                  </PropertyGroup>

                  <ItemGroup Condition="'$(ZeroPspUsePackage)' != 'true' and Exists('$(ZeroPspSdkPath)\src\ZeroPsp.Build\build\ZeroPsp.Build.props')">
                    <ProjectReference Include="$(ZeroPspSdkPath)\src\ZeroPsp.Core\ZeroPsp.Core.csproj" />
                    <ProjectReference Include="$(ZeroPspSdkPath)\src\ZeroPsp.Gu\ZeroPsp.Gu.csproj" />
                    <ProjectReference Include="$(ZeroPspSdkPath)\src\ZeroPsp.Sys\ZeroPsp.Sys.csproj" />
                    <ProjectReference Include="$(ZeroPspSdkPath)\src\ZeroPsp.Generators\ZeroPsp.Generators.csproj"
                                      OutputItemType="Analyzer"
                                      ReferenceOutputAssembly="false" />
                    <ProjectReference Include="$(ZeroPspSdkPath)\src\ZeroPsp.CoreLib\ZeroPsp.CoreLib.csproj"
                                      ReferenceOutputAssembly="false" />
                  </ItemGroup>

                  <ItemGroup Condition="'$(ZeroPspUsePackage)' == 'true'">
                    <PackageReference Include="ZeroPsp.Sdk" Version="0.1.0-preview.1" />
                  </ItemGroup>

                  <Import Project="$(ZeroPspSdkPath)\src\ZeroPsp.Build\build\ZeroPsp.Build.targets"
                          Condition="'$(ZeroPspUsePackage)' != 'true' and Exists('$(ZeroPspSdkPath)\src\ZeroPsp.Build\build\ZeroPsp.Build.targets')" />
                </Project>
                """;
        }

        private static IEnumerable<string> GetProbeStartDirectories()
        {
            if (!string.IsNullOrWhiteSpace(AppContext.BaseDirectory))
            {
                yield return AppContext.BaseDirectory;
            }

            string cwd = Directory.GetCurrentDirectory();

            if (!string.IsNullOrWhiteSpace(cwd))
            {
                yield return cwd;
            }
        }

        private static bool HasSdkBuildFiles(string candidateRoot)
        {
            if (string.IsNullOrWhiteSpace(candidateRoot))
            {
                return false;
            }

            string propsPath = Path.Combine(candidateRoot, "src", "ZeroPsp.Build", "build", "ZeroPsp.Build.props");
            string targetsPath = Path.Combine(candidateRoot, "src", "ZeroPsp.Build", "build", "ZeroPsp.Build.targets");

            return File.Exists(propsPath) && File.Exists(targetsPath);
        }

        #endregion
    }
}
