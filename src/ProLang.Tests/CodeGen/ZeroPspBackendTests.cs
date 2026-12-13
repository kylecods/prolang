using System.Collections.Immutable;
using System.Diagnostics;

using ProLang.CodeGen.ZeroPsp;
using ProLang.Compiler;
using ProLang.Parse;
using ProLang.Syntax;
using ProLang.Tests.Infrastructure;

namespace ProLang.Tests.CodeGen
{
    /// <summary>
    /// Verifies clean-room Zero C# emission and <c>ZeroPsp.Sdk</c> compilation for the PSP backend.
    /// </summary>
    /// <remarks>
    /// Exercises <see cref="ProLangCompilation.EmitPsp"/>, <see cref="ZeroPspBackend"/>, <see cref="ZeroPspRuntimeTemplate"/>, and <see cref="ZeroPspProjectEmitter"/> without mocks or <c>pspsdk</c> dependencies.
    /// </remarks>
    public sealed class ZeroPspBackendTests
    {
        #region Properties

        public static TheoryData<string> PspExamplePrograms =>
        [
            "examples/15-psp-demo/psp_demo.prl",
            "examples/15-psp-demo/psp_chip8.prl",
            "examples/18-psp-cube/psp_cube.prl",
            "examples/17-widgets/counter_psp.prl",
        ];

        #endregion

        #region Public Methods

        [Theory]
        [MemberData(nameof(PspExamplePrograms))]
        public async Task EmitPsp_BuildsManagedZeroCSharpProjectWhenSdkPresent(string relativePath)
        {
            string? sdkPath = ZeroPspProjectEmitter.ResolveZeroPspSdkPath();

            if (sdkPath is null)
            {
                return;
            }

            string sourcePath = Path.Combine(TestPaths.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            string moduleName = Path.GetFileNameWithoutExtension(sourcePath);

            using ScratchDirectory scratch = ScratchDirectory.Create($"zeropsp-build-{moduleName}");

            ProLangCompilation compilation = ProLangCompilation.Create(SyntaxTree.Load(sourcePath));
            ImmutableArray<Diagnostic> diagnostics = compilation.EmitPsp(moduleName, scratch.Path, sdkPath);

            Assert.Empty(diagnostics);

            string projectPath = Path.Combine(scratch.Path, $"{moduleName}.csproj");
            Assert.True(File.Exists(projectPath), $"Expected project file '{projectPath}' to be emitted.");

            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = "dotnet",
                WorkingDirectory = scratch.Path,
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

            using Process? process = Process.Start(startInfo);
            Assert.NotNull(process);

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();

            string stdout = await stdoutTask;
            string stderr = await stderrTask;

            Assert.True(
                process.ExitCode == 0,
                $"Managed Zero C# build failed for '{relativePath}':{Environment.NewLine}{stdout}{Environment.NewLine}{stderr}");

            string assemblyDll = Path.Combine(scratch.Path, "bin", "Release", "net11.0", $"{moduleName}.dll");
            Assert.True(File.Exists(assemblyDll), $"Expected compiled assembly '{assemblyDll}'.");
        }

        [Fact]
        public void EmitPsp_EmitsCleanPspDemoAndChip8AndCubeZeroCSharp()
        {
            using ScratchDirectory demoScratch = ScratchDirectory.Create("zeropsp-demo");
            string demoPath = Path.Combine(TestPaths.Examples, "15-psp-demo", "psp_demo.prl");
            ProLangCompilation demoCompilation = ProLangCompilation.Create(SyntaxTree.Load(demoPath));
            Assert.Empty(demoCompilation.EmitPsp("psp_demo", demoScratch.Path));

            string demoCode = File.ReadAllText(Path.Combine(demoScratch.Path, "psp_demo.cs"));
            Assert.Contains("[assembly: PspModule(\"psp_demo\", Attributes = 0, Major = 1, Minor = 0)]", demoCode, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.PspInit();", demoCode, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.PspClear(", demoCode, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.PspFillRect(", demoCode, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.PspDrawText(", demoCode, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.PspSwapBuffers();", demoCode, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.PspButtonsHeld()", demoCode, StringComparison.Ordinal);

            using ScratchDirectory chip8Scratch = ScratchDirectory.Create("zeropsp-chip8");
            string chip8Path = Path.Combine(TestPaths.Examples, "15-psp-demo", "psp_chip8.prl");
            ProLangCompilation chip8Compilation = ProLangCompilation.Create(SyntaxTree.Load(chip8Path));
            Assert.Empty(chip8Compilation.EmitPsp("psp_chip8", chip8Scratch.Path));

            string chip8Code = File.ReadAllText(Path.Combine(chip8Scratch.Path, "psp_chip8.cs"));
            Assert.Contains("internal unsafe struct Chip8", chip8Code, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.ThreadSleep(16);", chip8Code, StringComparison.Ordinal);
            Assert.DoesNotContain("InitializeArray", chip8Code, StringComparison.Ordinal);

            using ScratchDirectory cubeScratch = ScratchDirectory.Create("zeropsp-cube");
            string cubePath = Path.Combine(TestPaths.Examples, "18-psp-cube", "psp_cube.prl");
            ProLangCompilation cubeCompilation = ProLangCompilation.Create(SyntaxTree.Load(cubePath));
            Assert.Empty(cubeCompilation.EmitPsp("psp_cube", cubeScratch.Path));

            string cubeCode = File.ReadAllText(Path.Combine(cubeScratch.Path, "psp_cube.cs"));
            Assert.Contains("private static int[] __g_state;", cubeCode, StringComparison.Ordinal);
            Assert.Contains("private static int __g_spinning;", cubeCode, StringComparison.Ordinal);
            Assert.Contains("private static void __InitGlobals()", cubeCode, StringComparison.Ordinal);
            Assert.Contains("delegate*<int[], int, int, int, int, int, int, int[], int>", cubeCode, StringComparison.Ordinal);
            Assert.Contains("&cube_paint", cubeCode, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.PspDrawLine(", cubeCode, StringComparison.Ordinal);
        }

        [Fact]
        public void EmitPsp_ReportsDiagnosticsForUnsupportedDesktopFeatures()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("zeropsp-diag");

            string mapSource = Path.Combine(scratch.Path, "map_test.prl");
            File.WriteAllText(mapSource, """
            func main()
            {
                let m: map<string, int> = { "a": 1 }
            }
            """);

            ImmutableArray<Diagnostic> mapDiagnostics = ProLangCompilation
                .Create(SyntaxTree.Load(mapSource))
                .EmitPsp("map_test", Path.Combine(scratch.Path, "out_map"));

            Assert.Single(mapDiagnostics);
            Assert.Equal("The 'map<K, V>' type is not supported on the ZeroPsp target.", mapDiagnostics[0].Message);

            string fsSource = Path.Combine(scratch.Path, "fs_test.prl");
            File.WriteAllText(fsSource, """
            import "fs"
            func main()
            {
                let exists: bool = fileExists("test.txt")
            }
            """);

            ImmutableArray<Diagnostic> fsDiagnostics = ProLangCompilation
                .Create(SyntaxTree.Load(fsSource))
                .EmitPsp("fs_test", Path.Combine(scratch.Path, "out_fs"));

            Assert.Single(fsDiagnostics);
            Assert.Equal("Built-in function 'fileExists' is not supported on the ZeroPsp target.", fsDiagnostics[0].Message);

            string genericStructSource = Path.Combine(scratch.Path, "generic_struct.prl");
            File.WriteAllText(genericStructSource, """
            struct Box<T>
            {
                value: T;
            }

            func main()
            {
                let b: Box<int> = Box<int> { value: 42 }
            }
            """);

            ImmutableArray<Diagnostic> genericDiagnostics = ProLangCompilation
                .Create(SyntaxTree.Load(genericStructSource))
                .EmitPsp("generic_struct", Path.Combine(scratch.Path, "out_gen"));

            Assert.Contains(genericDiagnostics, d => d.Message.Contains("ZeroPsp", StringComparison.Ordinal));

            string interopSource = Path.Combine(scratch.Path, "interop_test.prl");
            File.WriteAllText(interopSource, """
            import "dotnet:System"
            func main()
            {
                let g: string = Guid.NewGuid()
            }
            """);

            ImmutableArray<Diagnostic> interopDiagnostics = ProLangCompilation
                .Create(SyntaxTree.Load(interopSource))
                .EmitPsp("interop_test", Path.Combine(scratch.Path, "out_interop"));

            Assert.NotEmpty(interopDiagnostics);
            Assert.Contains(interopDiagnostics, d => d.Message.Contains("ZeroPsp", StringComparison.Ordinal));
        }

        [Fact]
        public void EmitPsp_SanitizesLongOrNonAsciiModuleNames()
        {
            Assert.Equal("psp_demo", ZeroPspBackend.SanitizePspModuleName("psp_demo"));
            Assert.Equal("this_is_a_very_long_module_", ZeroPspBackend.SanitizePspModuleName("this_is_a_very_long_module_name_over_27"));
            Assert.Equal("ProLangApp", ZeroPspBackend.SanitizePspModuleName("   "));
            Assert.Equal("bad_name_x", ZeroPspBackend.SanitizePspModuleName("bad\"name\\x"));
            Assert.Equal("caf_", ZeroPspBackend.SanitizePspModuleName("café"));

            using ScratchDirectory scratch = ScratchDirectory.Create("zeropsp-modname");
            string source = Path.Combine(scratch.Path, "long_name.prl");
            File.WriteAllText(source, """
            import "psp"
            func main()
            {
                psp_init()
            }
            """);

            ProLangCompilation compilation = ProLangCompilation.Create(SyntaxTree.Load(source));
            ImmutableArray<Diagnostic> diagnostics = compilation.EmitPsp("module_name_with_thirty_five_chars", scratch.Path);

            Assert.Empty(diagnostics);

            string emitted = File.ReadAllText(Path.Combine(scratch.Path, "module_name_with_thirty_five_chars.cs"));
            Assert.Contains("[assembly: PspModule(\"module_name_with_thirty_fiv\", Attributes = 0, Major = 1, Minor = 0)]", emitted, StringComparison.Ordinal);
        }

        [Fact]
        public void EmitPsp_SupportsStructsClassesGlobalsArraysLoopsStringsAndImpMethods()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("zeropsp-features");
            string source = Path.Combine(scratch.Path, "features.prl");
            File.WriteAllText(source, """
            import "io"
            import "math"
            import "console"
            import "test"

            global counter: int = 10

            enum Mode
            {
                IDLE,
                RUN
            }

            struct Vec2
            {
                x: int,
                y: int
            }

            imp Vec2
            {
                func create(x: int, y: int) : Vec2
                {
                    return Vec2 { x: x, y: y }
                }

                func sum(self: Vec2) : int
                {
                    return self.x + self.y
                }
            }

            class Node
            {
                value: int,
                next: Node
            }

            func main()
            {
                let v: Vec2 = Vec2->create(3, 4)
                let n: Node = Node { value: v->sum(), next: null }
                let arr: array<int> = [1, 2, 3, 4]
                let dyn: array<uint8> = array_new(4)
                dyn[0] = uint8(arr[1] + counter)

                let acc: int = 0
                for (let i = 0 to 3)
                {
                    acc = acc + arr[i]
                }

                let m: int = Mode.RUN
                let text: string = "mode=" + m + ",val=" + n.value + ",acc=" + acc
                let sub: string = text.substring(0, 4)
                let ch: char = text.charAt(0)
                let code: int = text.charCode(0)
                let idx: int = text.indexOf("val")
                let len: int = text.length()
                let t0: int = time_millis()
                let r: int = random(10)
                let lo: int = min(len, idx)
                let hi: int = max(code, r)
                assert(sub == "mode" && ch == 'm' && hi >= lo && t0 >= 0, "ok")
                print(text)
                thread_sleep(1)
            }
            """);

            ProLangCompilation compilation = ProLangCompilation.Create(SyntaxTree.Load(source));
            ImmutableArray<Diagnostic> diagnostics = compilation.EmitPsp("features", scratch.Path);

            Assert.Empty(diagnostics);

            string code = File.ReadAllText(Path.Combine(scratch.Path, "features.cs"));

            Assert.Contains("private static int __g_counter;", code, StringComparison.Ordinal);
            Assert.Contains("private static void __InitGlobals()", code, StringComparison.Ordinal);
            Assert.Contains("[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)], EntryPoint = \"Program_Main\")]", code, StringComparison.Ordinal);
            Assert.Contains("public static void Program_Main()", code, StringComparison.Ordinal);
            Assert.Contains("public static void Main()", code, StringComparison.Ordinal);
            Assert.Contains("__InitGlobals();", code, StringComparison.Ordinal);
            Assert.Contains("__UserMain();", code, StringComparison.Ordinal);
            Assert.Contains("internal unsafe struct Vec2", code, StringComparison.Ordinal);
            Assert.Contains("internal sealed unsafe class Node", code, StringComparison.Ordinal);
            Assert.Contains("private static Vec2 Vec2__create(int x, int y)", code, StringComparison.Ordinal);
            Assert.Contains("private static int Vec2__sum(Vec2 self)", code, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.ArrayNew<byte>(4)", code, StringComparison.Ordinal);
            Assert.Contains("__ConstArr_0()", code, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.Concat(", code, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.StringEquals(", code, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.Substring(", code, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.CharAt(", code, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.CharCode(", code, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.IndexOf(", code, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.StringLength(", code, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.TimeMillis()", code, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.Random(10)", code, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.Min(", code, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.Max(", code, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.Assert(", code, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.Print(", code, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.ThreadSleep(1);", code, StringComparison.Ordinal);

            Assert.DoesNotContain("InitializeArray", code, StringComparison.Ordinal);
            Assert.DoesNotContain("string.Concat(", code, StringComparison.Ordinal);
            Assert.DoesNotContain("System.Random", code, StringComparison.Ordinal);
            Assert.DoesNotContain("private static int __g_counter =", code, StringComparison.Ordinal);
        }

        [Fact]
        public void EmitPsp_WritesCleanRoomZeroPspFilesWithoutPspsdkArtifacts()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("zeropsp-structure");
            string demoPath = Path.Combine(TestPaths.Examples, "15-psp-demo", "psp_demo.prl");

            ProLangCompilation compilation = ProLangCompilation.Create(SyntaxTree.Load(demoPath));
            ImmutableArray<Diagnostic> diagnostics = compilation.EmitPsp("psp_demo", scratch.Path);

            Assert.Empty(diagnostics);

            string[] actualFiles = Directory.GetFiles(scratch.Path)
                .Select(Path.GetFileName)
                .OrderBy(f => f, StringComparer.Ordinal)
                .ToArray()!;

            string[] expectedFiles =
            [
                "ProLangZeroPspRuntime.cs",
                "build-psp.ps1",
                "psp_demo.cs",
                "psp_demo.csproj",
            ];

            Assert.Equal(expectedFiles, actualFiles);
            Assert.False(File.Exists(Path.Combine(scratch.Path, "Makefile.psp")));
            Assert.False(File.Exists(Path.Combine(scratch.Path, "psp_main.c")));

            foreach (string file in Directory.GetFiles(scratch.Path))
            {
                string content = File.ReadAllText(file);
                Assert.DoesNotContain("pspsdk", content, StringComparison.Ordinal);
                Assert.DoesNotContain("PSPSDK", content, StringComparison.Ordinal);
                Assert.DoesNotContain("psp-gcc", content, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("#include <psp", content, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Makefile.psp", content, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("psp_main.c", content, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("UnconditionalSuppressMessage", content, StringComparison.Ordinal);
                Assert.DoesNotContain("MethodInfo.Invoke", content, StringComparison.Ordinal);
            }
        }

        [Fact]
        public void ZeroPspProjectEmitter_EmitsSdkAndPackageFallbackInCsproj()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("zeropsp-proj");
            ZeroPspProjectEmitter.Emit("sample_app", scratch.Path, zeroPspSdkPath: string.Empty);

            string csproj = File.ReadAllText(Path.Combine(scratch.Path, "sample_app.csproj"));
            Assert.Contains("<TargetFramework>net11.0</TargetFramework>", csproj, StringComparison.Ordinal);
            Assert.Contains("<LangVersion>15</LangVersion>", csproj, StringComparison.Ordinal);
            Assert.Contains("<ZeroPspUsePackage Condition=\"'$(ZeroPspUsePackage)' == '' and ('$(ZeroPspSdkPath)' == '' or !Exists('$(ZeroPspSdkPath)\\src\\ZeroPsp.Build\\build\\ZeroPsp.Build.props'))\">true</ZeroPspUsePackage>", csproj, StringComparison.Ordinal);
            Assert.Contains("<PackageReference Include=\"ZeroPsp.Sdk\" Version=\"0.1.0-preview.1\" />", csproj, StringComparison.Ordinal);
            Assert.Contains("ZeroPsp.Core.csproj", csproj, StringComparison.Ordinal);
            Assert.Contains("ZeroPsp.Gu.csproj", csproj, StringComparison.Ordinal);
            Assert.Contains("ZeroPsp.Sys.csproj", csproj, StringComparison.Ordinal);
            Assert.Contains("ZeroPsp.Generators.csproj", csproj, StringComparison.Ordinal);
            Assert.Contains("ZeroPsp.CoreLib.csproj", csproj, StringComparison.Ordinal);
        }

        #endregion
    }
}
