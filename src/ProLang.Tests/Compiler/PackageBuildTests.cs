using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.RegularExpressions;

using ProLang.Compiler;
using ProLang.Tests.Infrastructure;

namespace ProLang.Tests.Compiler
{
    /// <summary>
    /// The package build system of the self-hosted compiler: <c>prolang.json</c> manifests,
    /// dependency resolution across packages, native-library dependencies, and the compiler
    /// building itself from its own manifest.
    /// </summary>
    /// <remarks>
    /// Every test runs the real <c>prolangc</c> against real package directories on disk and
    /// asserts its complete output. The native Stage-2 compiler used throughout is itself built by
    /// the fixture from <c>compiler/prolang.json</c>, so a broken manifest build fails every test
    /// here rather than one. Failures are asserted on both streams: diagnostics go to stdout, the
    /// summary line that ends the build goes to stderr with exit code 1.
    /// </remarks>
    public sealed class PackageBuildTests : IClassFixture<PackageBuildTests.CompilerFixture>
    {

        #region Fields

        private const string CoreModule = """
            func mathx_scale(x: int, by: int) : int
            {
                return x * by
            }
            """;

        private const string HelloMain = """
            import "io"

            func main()
            {
                print("hello")
            }
            """;

        private const string MathxManifest = """
            {
              "name": "mathx",
              "version": "1.2.0",
              "entry": "mathx.prl",
              "source": "src"
            }
            """;

        private readonly CompilerFixture _fixture;

        #endregion

        #region Constructors

        public PackageBuildTests(CompilerFixture fixture)
        {
            _fixture = fixture;
        }

        #endregion

        #region Public Methods

        [Fact]
        public void Build_CompilerPackage_FromItsManifest_IsByteIdenticalToTheFileBuild()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("pkg_compiler_file_build");
            string fromFile = scratch.File("prolangc_from_file.exe");
            string cliSource = Path.Combine(TestPaths.RepoRoot, "compiler", "cli.prl");

            RunResult build = Run(_fixture.Stage2Exe, ["build", cliSource, "--target", "x86_64", "--std", _fixture.StdDir, "-o", fromFile]);

            Assert.True(build.Succeeded, build.Describe() + Environment.NewLine + build.StandardOutput);
            Assert.Equal(File.ReadAllBytes(_fixture.Stage2Exe), File.ReadAllBytes(fromFile));
        }

        [Fact]
        public void Build_CompilerPackage_WithStage2_ReproducesStage2()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("pkg_compiler_stage3");
            string stage3 = scratch.File("prolangc_stage3.exe");

            RunResult build = Run(_fixture.Stage2Exe, ["build", _fixture.CompilerDir, "-o", stage3]);

            Assert.True(build.Succeeded, build.Describe() + Environment.NewLine + build.StandardOutput);
            AssertBuiltPe(build, stage3, "prolangc 0.2.0");
            Assert.Equal(File.ReadAllBytes(_fixture.Stage2Exe), File.ReadAllBytes(stage3));
        }

        [Fact]
        public void Build_DependencyCycle_IsRejectedWithTheCycle()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("pkg_cycle");
            string x = WritePackage(scratch.Path, "x5", """
                { "name": "x5", "version": "1.0.0", "entry": "main.prl", "dependencies": { "y5": { "path": "../y5" } } }
                """, ("main.prl", HelloMain));
            WritePackage(scratch.Path, "y5", """
                { "name": "y5", "version": "1.0.0", "dependencies": { "z5": { "path": "../z5" } } }
                """);
            string z = WritePackage(scratch.Path, "z5", """
                { "name": "z5", "version": "1.0.0", "dependencies": { "y5": { "path": "../y5" } } }
                """);

            AssertRejected(
                ["build", x, "--std", _fixture.StdDir],
                $"manifest error: {Fwd(z)}/prolang.json: line 1, column 61: dependency cycle: y5 -> z5 -> y5",
                "prolangc build: the package could not be resolved (1 error(s))",
                Path.Combine(x, "x5.exe"));
        }

        [Fact]
        public void Build_ExternWithoutLib_IsBoundThroughTheDeclaredCRuntime()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("pkg_c_runtime");
            string app = WritePackage(scratch.Path, "crt", """
                {
                  "name": "crt",
                  "version": "1.0.0",
                  "entry": "main.prl",
                  "dependencies": {
                    "c": { "native": "ucrtbase.dll" }
                  }
                }
                """, ("main.prl", """
                import "io"

                extern func abs(x: int32) : int32

                func main()
                {
                    print(abs(0 - 41) + 1)
                }
                """));
            string exe = Path.Combine(app, "crt.exe");

            RunResult build = Run(_fixture.Stage2Exe, ["build", app, "--std", _fixture.StdDir]);

            Assert.True(build.Succeeded, build.Describe() + Environment.NewLine + build.StandardOutput);
            AssertBuiltPe(build, Fwd(app) + "/crt.exe", "crt 1.0.0");
            Assert.Equal((string[])["kernel32.dll", "ucrtbase.dll"], ReadImportedLibraries(exe));
            RunResult run = Run(exe, []);
            Assert.True(run.Succeeded, run.Describe());
            Assert.Equal("42", Normalize(run.StandardOutput));
        }

        [Fact]
        public void Build_GraphProblems_AreAllReported()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("pkg_graph_problems");
            string b = WritePackage(scratch.Path, "b2", """
                { "name": "b2", "version": "1.0.0" }
                """);
            string c = WritePackage(scratch.Path, "c2", """
                { "name": "c2", "version": "1.0.0" }
                """);
            string a = WritePackage(scratch.Path, "a4", """
                {
                  "name": "a4", "version": "1.0.0", "entry": "main.prl",
                  "dependencies": {
                    "c2": { "path": "../c2", "version": "^2.0.0" },
                    "gone": { "path": "../gone" },
                    "other": { "path": "../b2" },
                    "zlib": { "native": "zlib1.dll", "path": "vendor/zlib1.dll" }
                  }
                }
                """, ("main.prl", HelloMain));
            string manifest = Fwd(a) + "/prolang.json";

            AssertRejected(
                ["build", a, "--std", _fixture.StdDir],
                string.Join("\n",
                    $"manifest error: {manifest}: line 4, column 11: dependency 'c2' must be version ^2.0.0, but {Fwd(c)}/prolang.json is 1.0.0",
                    $"manifest error: {manifest}: line 5, column 13: dependency 'gone' not found: there is no {Fwd(scratch.Path)}/gone/prolang.json",
                    $"manifest error: {manifest}: line 6, column 14: dependency 'other' leads to a package named 'b2' ({Fwd(b)}/prolang.json); a dependency is called by its package's name",
                    $"manifest error: {manifest}: line 7, column 13: native dependency 'zlib': file not found: {Fwd(a)}/vendor/zlib1.dll"),
                "prolangc build: the package could not be resolved (4 error(s))",
                Path.Combine(a, "a4.exe"));
        }

        [Fact]
        public void Build_ImportLeavingThePackageOrOfAPackageWithoutEntry_IsRejected()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("pkg_import_rules");
            WritePackage(scratch.Path, "c2", """
                { "name": "c2", "version": "1.0.0" }
                """, ("c.prl", """
                func c2_f() : int
                {
                    return 1
                }
                """));
            string a = WritePackage(scratch.Path, "a3", """
                { "name": "a3", "version": "1.0.0", "entry": "main.prl", "dependencies": { "c2": { "path": "../c2" } } }
                """, ("main.prl", """
                import "io"
                import "../c2/c.prl"
                import "c2"

                func main()
                {
                    print("x")
                }
                """));

            AssertRejected(
                ["build", a, "--std", _fixture.StdDir],
                string.Join("\n",
                    $"parse error: {Fwd(a)}/main.prl: import '../c2/c.prl' leaves package 'a3' ({Fwd(a)}); a file of another package is reached through a dependency",
                    $"parse error: {Fwd(a)}/main.prl: import 'c2': package 'c2' has no entry module; import one of its modules as 'c2/<module>'"),
                "prolangc build: parsing failed with 2 error(s)",
                Path.Combine(a, "a3.exe"));
        }

        [Fact]
        public void Build_ImportOfAnUndeclaredPackage_IsRejectedByBothStages()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("pkg_undeclared_import");
            WritePackage(scratch.Path, "c2", """
                { "name": "c2", "version": "1.0.0" }
                """, ("c.prl", """
                func c2_f() : int
                {
                    return 1
                }
                """));
            WritePackage(scratch.Path, "b2", """
                { "name": "b2", "version": "1.0.0", "dependencies": { "c2": { "path": "../c2" } } }
                """, ("b.prl", """
                import "c2/c"

                func b2_f() : int
                {
                    return c2_f()
                }
                """));
            string a = WritePackage(scratch.Path, "a2", """
                { "name": "a2", "version": "1.0.0", "entry": "main.prl", "dependencies": { "b2": { "path": "../b2" } } }
                """, ("main.prl", """
                import "io"
                import "b2/b"
                import "c2/c"

                func main()
                {
                    print(b2_f() + c2_f())
                }
                """));
            string expected = $"parse error: {Fwd(a)}/main.prl: import 'c2/c': package 'a2' does not declare a dependency on 'c2' ({Fwd(a)}/prolang.json)";

            AssertRejected(
                ["build", a, "--std", _fixture.StdDir],
                expected,
                "prolangc build: parsing failed with 1 error(s)",
                Path.Combine(a, "a2.exe"));

            // Under the .NET host a failed `assert` is an unhandled exception, not exit code 1.
            RunResult stage1 = Run(_fixture.Stage1Exe, ["build", a, "--std", _fixture.StdDir]);
            Assert.Equal(unchecked((int)0xE0434352), stage1.ExitCode);
            Assert.Equal(expected, Normalize(stage1.StandardOutput));
            Assert.False(File.Exists(Path.Combine(a, "a2.exe")));
        }

        [Fact]
        public void Build_ImportShadowingTheStandardLibrary_IsRejected()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("pkg_shadow_std");
            WritePackage(scratch.Path, "coll", """
                { "name": "collections", "version": "1.0.0" }
                """, ("list.prl", """
                func coll_f() : int
                {
                    return 1
                }
                """));
            string a = WritePackage(scratch.Path, "a8", """
                { "name": "a8", "version": "1.0.0", "entry": "main.prl", "dependencies": { "collections": { "path": "../coll" } } }
                """, ("main.prl", """
                import "io"
                import "collections/list"

                func main()
                {
                    print("x")
                }
                """));

            AssertRejected(
                ["build", a, "--std", _fixture.StdDir],
                $"parse error: {Fwd(a)}/main.prl: import 'collections/list' is ambiguous: the dependency 'collections' and the standard library both provide it",
                "prolangc build: parsing failed with 1 error(s)",
                Path.Combine(a, "a8.exe"));
        }

        [Fact]
        public void Build_InvalidManifest_ReportsEveryProblemWithItsPosition()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("pkg_invalid_manifest");
            string a = WritePackage(scratch.Path, "bad", """
                {
                  "name": "Bad Name",
                  "version": "1.0",
                  "entry": "main.prl",
                  "dependancies": {},
                  "dependencies": {
                    "lib": { "path": "../lib", "version": "^1" },
                    "z": { "native": "vendor/z.dll" }
                  }
                }
                """, ("main.prl", HelloMain));
            string manifest = Fwd(a) + "/prolang.json";

            AssertRejected(
                ["build", a, "--std", _fixture.StdDir],
                string.Join("\n",
                    $"manifest error: {manifest}: line 5, column 19: unknown field 'dependancies'",
                    $"manifest error: {manifest}: line 2, column 11: invalid package name 'Bad Name': use lowercase letters, digits, '-' and '_', starting with a letter",
                    $"manifest error: {manifest}: line 3, column 14: invalid version '1.0' (expected MAJOR.MINOR.PATCH)",
                    $"manifest error: {manifest}: line 7, column 43: 'version' of dependency 'lib': invalid version '1' (expected MAJOR.MINOR.PATCH)",
                    $"manifest error: {manifest}: line 8, column 22: 'native' of dependency 'z' must be a file name without a directory, such as 'sqlite3.dll'; the file to ship goes in 'path'"),
                "prolangc build: the package could not be resolved (5 error(s))",
                Path.Combine(a, "bad.exe"));
        }

        [Fact]
        public void Build_ManifestTargetMips_WritesAnElfObjectNamedAfterThePackage()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("pkg_mips");
            string a = WritePackage(scratch.Path, "psp-demo", """
                {
                  "name": "psp-demo",
                  "version": "0.3.0",
                  "entry": "main.prl",
                  "target": "psp"
                }
                """, ("main.prl", """
                func main() : int
                {
                    return 7
                }
                """));
            string output = Path.Combine(a, "psp-demo.o");

            RunResult build = Run(_fixture.Stage2Exe, ["build", a, "--std", _fixture.StdDir]);

            Assert.True(build.Succeeded, build.Describe() + Environment.NewLine + build.StandardOutput);
            string[] lines = Normalize(build.StandardOutput).Split('\n');
            Assert.Equal(2, lines.Length);
            Assert.Equal($"wrote {new FileInfo(output).Length} bytes (ELF32-LE MIPS, mipsel-allegrex) -> {Fwd(a)}/psp-demo.o", lines[0]);
            Assert.Matches(new Regex("^compiled psp-demo 0\\.3\\.0: \\d+ instructions \\(\\d+ allegrex\\), \\d+ symbols, \\d+ relocs, 0 validation errors$"), lines[1]);

            // The command line still decides when it says something: --target wins over the manifest.
            string exe = Path.Combine(a, "from-flag.obj");
            RunResult x64 = Run(_fixture.Stage2Exe, ["build", a, "--std", _fixture.StdDir, "--target", "x86_64", "-o", exe]);
            Assert.True(x64.Succeeded, x64.Describe() + Environment.NewLine + x64.StandardOutput);
            string[] x64Lines = Normalize(x64.StandardOutput).Split('\n');
            Assert.Equal($"wrote {new FileInfo(exe).Length} bytes (COFF x86_64 .obj) -> {exe}", x64Lines[0]);
        }

        [Fact]
        public void Build_NoArguments_UsesThePackageInTheWorkingDirectory()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("pkg_cwd");
            string a = WritePackage(scratch.Path, "here", $$"""
                {
                  "name": "here",
                  "version": "2.0.1",
                  "entry": "main.prl",
                  "output": "bin/out/here.exe",
                  "dependencies": {
                    "std": { "path": "{{Fwd(_fixture.StdDir)}}", "version": ">=0.2.0 <1.0.0" }
                  }
                }
                """, ("main.prl", HelloMain));

            RunResult deps = Run(_fixture.Stage2Exe, ["deps"], workingDirectory: a);
            Assert.True(deps.Succeeded, deps.Describe() + Environment.NewLine + deps.StandardOutput);
            Assert.Equal(
                string.Join("\n",
                    "here 2.0.1 (.)",
                    "  std >=0.2.0 <1.0.0 -> std 0.2.0",
                    $"std 0.2.0 ({Fwd(_fixture.StdDir)})",
                    "  kernel32 -> native kernel32.dll",
                    "  user32 -> native user32.dll",
                    "  gdi32 -> native gdi32.dll",
                    "  opengl32 -> native opengl32.dll"),
                Normalize(deps.StandardOutput));

            // `bin/out` does not exist yet: a package build creates the output's directory.
            RunResult build = Run(_fixture.Stage2Exe, ["build"], workingDirectory: a);
            Assert.True(build.Succeeded, build.Describe() + Environment.NewLine + build.StandardOutput);
            string exe = Path.Combine(a, "bin", "out", "here.exe");
            AssertBuiltPe(build, "bin/out/here.exe", "here 2.0.1", exe);
            RunResult run = Run(exe, []);
            Assert.True(run.Succeeded, run.Describe());
            Assert.Equal("hello", Normalize(run.StandardOutput));
        }

        [Fact]
        public void Build_ObjectFormat_DoesNotBindNatives()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("pkg_object");
            string a = WritePackage(scratch.Path, "objlib", """
                {
                  "name": "objlib",
                  "version": "1.0.0",
                  "entry": "lib.prl",
                  "format": "coff"
                }
                """, ("lib.prl", """
                @[extern(lib = "user32.dll", symbol = "GetDesktopWindow")]
                extern func objlib_desktop() : uint64

                func objlib_answer() : int
                {
                    return 42
                }
                """));
            string output = Path.Combine(a, "objlib.obj");

            RunResult build = Run(_fixture.Stage2Exe, ["build", a, "--std", _fixture.StdDir]);

            Assert.True(build.Succeeded, build.Describe() + Environment.NewLine + build.StandardOutput);
            string[] lines = Normalize(build.StandardOutput).Split('\n');
            Assert.Equal(2, lines.Length);
            Assert.Equal($"wrote {new FileInfo(output).Length} bytes (COFF x86_64 .obj) -> {Fwd(a)}/objlib.obj", lines[0]);
            Assert.Matches(new Regex("^compiled objlib 1\\.0\\.0: \\d+ x86_64 instructions \\(\\d+ bytes\\), \\d+ symbols, \\d+ imports, 0 validation errors$"), lines[1]);
        }

        [Fact]
        public void Build_PackageWithoutEntry_IsRejected()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("pkg_no_entry");
            string a = WritePackage(scratch.Path, "a7", """
                { "name": "a7", "version": "1.0.0" }
                """);

            AssertRejected(
                ["build", a, "--std", _fixture.StdDir],
                string.Empty,
                $"prolangc build: package 'a7' has no 'entry' module to build ({Fwd(a)}/prolang.json)",
                Path.Combine(a, "a7.exe"));
        }

        [Fact]
        public void Build_ShippedNative_BindsTheDeclaredFileAndCopiesItBesideTheOutput()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("pkg_ship");
            string a = WritePackage(scratch.Path, "ship", """
                {
                  "name": "ship",
                  "version": "1.0.0",
                  "entry": "main.prl",
                  "output": "out/ship.exe",
                  "dependencies": {
                    "adder": { "native": "add7.dll", "path": "vendor/add7-build.bin" }
                  }
                }
                """, ("main.prl", """
                import "io"

                @[extern(lib = "ADDER", symbol = "add7")]
                extern func ship_add7(x: int32) : int32

                func main()
                {
                    print(ship_add7(35))
                }
                """));
            // The library is never loaded here, so any bytes do: what is under test is that they
            // arrive, unchanged, under the name the executable binds.
            byte[] library = [0x4D, 0x5A, 0x00, 0xFF, 0x0D, 0x0A, 0x1A, 0x80, 0x7F, 0x01];
            Directory.CreateDirectory(Path.Combine(a, "vendor"));
            File.WriteAllBytes(Path.Combine(a, "vendor", "add7-build.bin"), library);
            string exe = Path.Combine(a, "out", "ship.exe");

            RunResult build = Run(_fixture.Stage2Exe, ["build", a, "--std", _fixture.StdDir]);

            Assert.True(build.Succeeded, build.Describe() + Environment.NewLine + build.StandardOutput);
            AssertBuiltPe(build, Fwd(a) + "/out/ship.exe", "ship 1.0.0", exe, $"copied add7.dll -> {Fwd(a)}/out/add7.dll");
            Assert.Equal(library, File.ReadAllBytes(Path.Combine(a, "out", "add7.dll")));
            Assert.Equal((string[])["kernel32.dll", "add7.dll"], ReadImportedLibraries(exe));
        }

        [Fact]
        public void Build_ShippedNative_BuiltWithZig_IsLoadedAtRunTime()
        {
            // xunit 2 has no runtime skip, and a missing compiler must not read as a pass.
            string? zigPath = FindTool("zig");
            Assert.True(zigPath is not null, "zig was not found on PATH; this test builds a real DLL with `zig cc` and cannot run without it.");

            using ScratchDirectory scratch = ScratchDirectory.Create("pkg_ship_zig");
            string a = WritePackage(scratch.Path, "ship", """
                {
                  "name": "ship",
                  "version": "1.0.0",
                  "entry": "main.prl",
                  "output": "out/ship.exe",
                  "dependencies": {
                    "adder": { "native": "add7.dll", "path": "vendor/add7-build.dll" }
                  }
                }
                """, ("main.prl", """
                import "io"

                @[extern(lib = "adder", symbol = "add7")]
                extern func ship_add7(x: int32) : int32

                func main()
                {
                    print(ship_add7(35))
                }
                """), ("vendor/add7.c", """
                __declspec(dllexport) int add7(int x) { return x + 7; }
                """));
            string vendor = Path.Combine(a, "vendor");
            // A cold zig cache can take minutes on its first build.
            RunResult cc = Run(
                zigPath!,
                ["cc", "-shared", "-O2", "-target", "x86_64-windows-gnu", "-nostdlib", "-Wl,--no-entry", "-o", "add7-build.dll", "add7.c"],
                workingDirectory: vendor,
                timeout: TimeSpan.FromMinutes(10));
            Assert.True(cc.ExitCode == 0, $"zig cc failed:{Environment.NewLine}{cc.StandardOutput}{cc.StandardError}");
            string exe = Path.Combine(a, "out", "ship.exe");

            RunResult build = Run(_fixture.Stage2Exe, ["build", a, "--std", _fixture.StdDir]);

            Assert.True(build.Succeeded, build.Describe() + Environment.NewLine + build.StandardOutput);
            AssertBuiltPe(build, Fwd(a) + "/out/ship.exe", "ship 1.0.0", exe, $"copied add7.dll -> {Fwd(a)}/out/add7.dll");
            Assert.Equal(File.ReadAllBytes(Path.Combine(vendor, "add7-build.dll")), File.ReadAllBytes(Path.Combine(a, "out", "add7.dll")));
            RunResult run = Run(exe, []);
            Assert.True(run.Succeeded, run.Describe());
            Assert.Equal("42", Normalize(run.StandardOutput));
        }

        [Fact]
        public void Build_StdPinnedByManifest_ConstraintIsEnforced_AndStdOptionOverridesThePath()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("pkg_std_pin");
            string tooNew = WritePackage(scratch.Path, "too-new", $$"""
                {
                  "name": "too-new",
                  "version": "1.0.0",
                  "entry": "main.prl",
                  "dependencies": {
                    "std": { "path": "{{Fwd(_fixture.StdDir)}}", "version": "^9.0.0" }
                  }
                }
                """, ("main.prl", HelloMain));

            AssertRejected(
                ["build", tooNew],
                $"manifest error: {Fwd(tooNew)}/prolang.json: line 6, column 12: dependency 'std' must be version ^9.0.0, but {Fwd(_fixture.StdDir)}/prolang.json is 0.2.0",
                "prolangc build: the package could not be resolved (1 error(s))",
                Path.Combine(tooNew, "too-new.exe"));

            string moved = WritePackage(scratch.Path, "moved", """
                {
                  "name": "moved",
                  "version": "1.0.0",
                  "entry": "main.prl",
                  "dependencies": {
                    "std": { "path": "../no-std-here", "version": "^0.2.0" }
                  }
                }
                """, ("main.prl", HelloMain));

            AssertRejected(
                ["build", moved],
                $"manifest error: {Fwd(moved)}/prolang.json: line 6, column 12: dependency 'std' not found: there is no {Fwd(scratch.Path)}/no-std-here/prolang.json",
                "prolangc build: the package could not be resolved (1 error(s))",
                Path.Combine(moved, "moved.exe"));

            RunResult build = Run(_fixture.Stage2Exe, ["build", moved, "--std", _fixture.StdDir]);
            Assert.True(build.Succeeded, build.Describe() + Environment.NewLine + build.StandardOutput);
            string exe = Path.Combine(moved, "moved.exe");
            AssertBuiltPe(build, Fwd(moved) + "/moved.exe", "moved 1.0.0", exe);
            RunResult run = Run(exe, []);
            Assert.True(run.Succeeded, run.Describe());
            Assert.Equal("hello", Normalize(run.StandardOutput));
        }

        [Fact]
        public void Build_TwoNativesWithOneName_FromDifferentFiles_IsRejected()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("pkg_native_conflict");
            string lib = WritePackage(scratch.Path, "lib", """
                {
                  "name": "lib",
                  "version": "1.0.0",
                  "dependencies": {
                    "zlib": { "native": "ZLIB1.dll", "path": "bin/zlib1.dll" }
                  }
                }
                """, ("bin/zlib1.dll", "lib's copy"));
            string app = WritePackage(scratch.Path, "app", """
                {
                  "name": "app",
                  "version": "1.0.0",
                  "entry": "main.prl",
                  "dependencies": {
                    "z": { "native": "zlib1", "path": "vendor/zlib1.dll" },
                    "lib": { "path": "../lib" }
                  }
                }
                """, ("main.prl", HelloMain), ("vendor/zlib1.dll", "app's copy"));

            AssertRejected(
                ["build", app, "--std", _fixture.StdDir],
                $"manifest error: {Fwd(lib)}/prolang.json: line 5, column 13: native library 'ZLIB1.dll' is shipped from two different files: {Fwd(app)}/vendor/zlib1.dll (package 'app') and {Fwd(lib)}/bin/zlib1.dll",
                "prolangc build: the package could not be resolved (1 error(s))",
                Path.Combine(app, "app.exe"));
        }

        [Fact]
        public void Build_TwoPackagesNamedAlike_IsRejected()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("pkg_same_name");
            string c = WritePackage(scratch.Path, "c2", """
                { "name": "c2", "version": "1.0.0" }
                """);
            WritePackage(scratch.Path, "b2", """
                { "name": "b2", "version": "1.0.0", "dependencies": { "c2": { "path": "../c2" } } }
                """);
            string other = WritePackage(Path.Combine(scratch.Path, "dup"), "c2", """
                { "name": "c2", "version": "9.0.0" }
                """);
            string a = WritePackage(scratch.Path, "a6", """
                { "name": "a6", "version": "1.0.0", "entry": "main.prl", "dependencies": { "b2": { "path": "../b2" }, "c2": { "path": "../dup/c2" } } }
                """, ("main.prl", HelloMain));

            AssertRejected(
                ["build", a, "--std", _fixture.StdDir],
                $"manifest error: two different packages are named 'c2': {Fwd(c)}/prolang.json and {Fwd(other)}/prolang.json",
                "prolangc build: the package could not be resolved (1 error(s))",
                Path.Combine(a, "a6.exe"));
        }

        [Fact]
        public void Build_TwoPackagesWithAnAliasedNative_RunsAndIsIdenticalAcrossStages()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("pkg_two_packages");
            string mathx = WritePackage(scratch.Path, "mathx", MathxManifest,
                ("src/core.prl", CoreModule),
                ("src/mathx.prl", """
                import "core.prl"

                func mathx_double(x: int) : int
                {
                    return mathx_scale(x, 2)
                }
                """),
                ("src/extra.prl", """
                import "core.prl"

                func mathx_triple(x: int) : int
                {
                    return mathx_scale(x, 3)
                }
                """));
            string app = WritePackage(scratch.Path, "app", """
                {
                  "name": "app",
                  "version": "0.1.0",
                  "entry": "main.prl",
                  "dependencies": {
                    "mathx": { "path": "../mathx", "version": "^1.0.0" },
                    "winapi": { "native": "kernel32.dll" }
                  }
                }
                """, ("main.prl", """
                import "io"
                import "collections/list"
                import "mathx"
                import "mathx/extra"

                @[extern(lib = "winapi", symbol = "GetCurrentProcessId")]
                extern func app_pid() : uint32

                func main()
                {
                    let xs: List<int> = List<int>->new()
                    xs->push(mathx_double(21))
                    xs->push(mathx_triple(5))
                    print(string(xs->get(0)) + " " + string(xs->get(1)))
                    let pid: uint32 = app_pid()
                    if (pid != 0)
                    {
                        print("pid ok")
                    }
                }
                """));
            string exe = Path.Combine(app, "app.exe");

            RunResult deps = Run(_fixture.Stage2Exe, ["deps", app, "--std", _fixture.StdDir]);
            Assert.True(deps.Succeeded, deps.Describe() + Environment.NewLine + deps.StandardOutput);
            Assert.Equal(
                string.Join("\n",
                    $"app 0.1.0 ({Fwd(app)})",
                    "  mathx ^1.0.0 -> mathx 1.2.0",
                    "  winapi -> native kernel32.dll",
                    $"mathx 1.2.0 ({Fwd(mathx)})",
                    $"std 0.2.0 ({Fwd(_fixture.StdDir)})",
                    "  kernel32 -> native kernel32.dll",
                    "  user32 -> native user32.dll",
                    "  gdi32 -> native gdi32.dll",
                    "  opengl32 -> native opengl32.dll"),
                Normalize(deps.StandardOutput));

            RunResult build = Run(_fixture.Stage2Exe, ["build", app, "--std", _fixture.StdDir]);
            Assert.True(build.Succeeded, build.Describe() + Environment.NewLine + build.StandardOutput);
            AssertBuiltPe(build, Fwd(app) + "/app.exe", "app 0.1.0", exe);
            Assert.Equal((string[])["kernel32.dll"], ReadImportedLibraries(exe));

            RunResult run = Run(exe, []);
            Assert.True(run.Succeeded, run.Describe());
            Assert.Equal("42 15\npid ok", Normalize(run.StandardOutput));

            string stage1Exe = Path.Combine(app, "app_stage1.exe");
            RunResult stage1 = Run(_fixture.Stage1Exe, ["build", app, "--std", _fixture.StdDir, "-o", stage1Exe]);
            Assert.True(stage1.Succeeded, stage1.Describe() + Environment.NewLine + stage1.StandardOutput);
            Assert.Equal(File.ReadAllBytes(exe), File.ReadAllBytes(stage1Exe));
        }

        [Fact]
        public void Build_UndeclaredNative_IsRejectedPerExternFunction()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("pkg_undeclared_native");
            string a = WritePackage(scratch.Path, "a1", """
                {
                  "name": "a1",
                  "version": "1.0.0",
                  "entry": "main.prl",
                  "dependencies": {
                    "kernel32": { "native": "kernel32.dll" }
                  }
                }
                """, ("main.prl", """
                import "io"

                @[extern(lib = "kernel32", symbol = "GetCurrentProcessId")]
                extern func a1_pid() : uint32

                @[extern(lib = "user32.dll", symbol = "GetDesktopWindow")]
                extern func a1_desktop() : uint64

                extern func puts(s: *uint8) : int32

                func main()
                {
                    print("x")
                }
                """));
            string manifest = Fwd(a) + "/prolang.json";

            AssertRejected(
                ["build", a, "--std", _fixture.StdDir],
                string.Join("\n",
                    $"parse error: package 'a1': extern func 'a1_desktop' binds the native library 'user32.dll', which {manifest} does not declare as a dependency",
                    $"parse error: package 'a1': extern func 'puts' binds the native library 'ucrtbase.dll', which {manifest} does not declare as a dependency"),
                "prolangc build: parsing failed with 2 error(s)",
                Path.Combine(a, "a1.exe"));
        }

        [Fact]
        public void Deps_CompilerPackage_PrintsTheExactGraphOnBothStages()
        {
            string expected = string.Join("\n",
                $"prolangc 0.2.0 ({Fwd(_fixture.CompilerDir)})",
                "  std ^0.2.0 -> std 0.2.0",
                "  kernel32 -> native kernel32.dll",
                $"std 0.2.0 ({Fwd(_fixture.StdDir)})",
                "  kernel32 -> native kernel32.dll",
                "  user32 -> native user32.dll",
                "  gdi32 -> native gdi32.dll",
                "  opengl32 -> native opengl32.dll");

            RunResult stage2 = Run(_fixture.Stage2Exe, ["deps", _fixture.CompilerDir]);
            Assert.True(stage2.Succeeded, stage2.Describe() + Environment.NewLine + stage2.StandardOutput);
            Assert.Equal(expected, Normalize(stage2.StandardOutput));

            RunResult stage1 = Run(_fixture.Stage1Exe, ["deps", Path.Combine(_fixture.CompilerDir, "prolang.json")]);
            Assert.True(stage1.Succeeded, stage1.Describe() + Environment.NewLine + stage1.StandardOutput);
            Assert.Equal(expected, Normalize(stage1.StandardOutput));
        }

        [Fact]
        public void Deps_WithoutAPackage_IsRejected()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("pkg_deps_nothing");
            string missing = Path.Combine(scratch.Path, "nowhere");

            AssertRejected(
                ["deps", missing],
                string.Empty,
                $"prolangc deps: no package at '{missing}' (expected a directory with a prolang.json, or a manifest file)");

            AssertRejected(
                ["deps", Path.Combine(scratch.Path, "missing.json")],
                $"manifest error: manifest not found: {Fwd(scratch.Path)}/missing.json",
                "prolangc deps: the package could not be resolved (1 error(s))");
        }

        [Fact]
        public void StdTestModules_NativeX64_PassEveryCheck()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("pkg_std_suite_x64");
            foreach (string module in (string[])["test_json.prl", "test_path.prl", "test_semver.prl", "test_manifest.prl"])
            {
                File.Copy(Path.Combine(TestPaths.RepoRoot, "tests", "std", module), scratch.File(module));
            }

            string runnerPath = scratch.File("run_pkg.prl");
            File.WriteAllText(runnerPath, """
                import "io"
                import "testing"
                import "test_json.prl"
                import "test_path.prl"
                import "test_semver.prl"
                import "test_manifest.prl"

                func main()
                {
                    t_reset()
                    t_begin_module()
                    test_json_run()
                    t_end_module("json")
                    t_begin_module()
                    test_path_run()
                    t_end_module("path")
                    t_begin_module()
                    test_semver_run()
                    t_end_module("semver")
                    t_begin_module()
                    test_manifest_run()
                    t_end_module("pkg/manifest")
                    t_report()
                }
                """);
            string exePath = scratch.File("run_pkg.exe");

            RunResult build = Run(_fixture.Stage2Exe, ["build", runnerPath, "--target", "x86_64", "--std", _fixture.StdDir, "-o", exePath]);
            Assert.True(build.Succeeded, build.Describe() + Environment.NewLine + build.StandardOutput);

            RunResult run = Run(exePath, []);
            Assert.True(run.Succeeded, run.Describe() + Environment.NewLine + run.StandardOutput);
            Assert.Equal(
                string.Join("\n", "   162 ok   json", "   105 ok   path", "   104 ok   semver", "   126 ok   pkg/manifest", "", "passed 497 of 497"),
                Normalize(run.StandardOutput));
        }

        #endregion

        #region Internal Methods

        /// <summary>One line ending, no trailing newline.</summary>
        internal static string Normalize(string text)
        {
            return text.ReplaceLineEndings("\n").TrimEnd('\n');
        }

        /// <summary>
        /// The library names in a PE file's import directory, in the order the file lists them.
        /// </summary>
        /// <param name="exePath">A PE32+ executable.</param>
        internal static string[] ReadImportedLibraries(string exePath)
        {
            using FileStream stream = File.OpenRead(exePath);
            using PEReader reader = new PEReader(stream);
            DirectoryEntry imports = reader.PEHeaders.PEHeader!.ImportTableDirectory;
            Assert.True(imports.Size > 0, $"{exePath} has no import directory.");

            List<string> names = [];
            System.Reflection.Metadata.BlobReader descriptors = reader.GetSectionData(imports.RelativeVirtualAddress).GetReader();
            while (true)
            {
                uint lookupTable = descriptors.ReadUInt32();
                uint timestamp = descriptors.ReadUInt32();
                uint forwarderChain = descriptors.ReadUInt32();
                uint nameRva = descriptors.ReadUInt32();
                uint addressTable = descriptors.ReadUInt32();
                if (lookupTable == 0 && timestamp == 0 && forwarderChain == 0 && nameRva == 0 && addressTable == 0)
                {
                    break;
                }

                System.Reflection.Metadata.BlobReader name = reader.GetSectionData((int)nameRva).GetReader();
                StringBuilder text = new StringBuilder();
                for (byte b = name.ReadByte(); b != 0; b = name.ReadByte())
                {
                    text.Append((char)b);
                }

                names.Add(text.ToString());
            }

            return [.. names];
        }

        internal static RunResult Run(string executablePath, string[] arguments, string? workingDirectory = null, TimeSpan? timeout = null)
        {
            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = executablePath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = workingDirectory ?? Path.GetDirectoryName(executablePath)!,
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

        #region Private Methods

        /// <summary>
        /// Asserts the complete output of a successful x86-64 executable build: the <c>wrote</c>
        /// line, then one line per native library copied, then the <c>compiled</c> summary.
        /// </summary>
        /// <param name="build">The finished build.</param>
        /// <param name="shownOutput">The output path exactly as the compiler prints it.</param>
        /// <param name="builtName">What the summary calls the build: <c>name version</c>.</param>
        /// <param name="outputFile">The executable on disk, when it is not at <paramref name="shownOutput"/>.</param>
        /// <param name="copiedLines">The expected <c>copied</c> lines, in order.</param>
        private static void AssertBuiltPe(RunResult build, string shownOutput, string builtName, string? outputFile = null, params string[] copiedLines)
        {
            string[] lines = Normalize(build.StandardOutput).Split('\n');
            long bytes = new FileInfo(outputFile ?? shownOutput).Length;
            string[] head = [$"wrote {bytes} bytes (PE32+ x86_64 .exe) -> {shownOutput}", .. copiedLines];

            Assert.Equal(head, lines[..^1]);
            Assert.Matches(
                new Regex($"^compiled {Regex.Escape(builtName)}: \\d+ x86_64 instructions \\(\\d+ bytes\\), \\d+ symbols, \\d+ imports, 0 validation errors$"),
                lines[^1]);
        }

        /// <summary>
        /// Runs the native compiler expecting failure, and asserts both streams completely.
        /// </summary>
        /// <param name="arguments">The <c>prolangc</c> command line.</param>
        /// <param name="expectedOutput">Every diagnostic line on stdout, joined with <c>\n</c>.</param>
        /// <param name="expectedError">The one summary line on stderr.</param>
        /// <param name="mustNotExist">Files a failed build must not have produced.</param>
        private void AssertRejected(string[] arguments, string expectedOutput, string expectedError, params string[] mustNotExist)
        {
            RunResult result = Run(_fixture.Stage2Exe, arguments);

            Assert.Equal(1, result.ExitCode);
            Assert.Equal(expectedOutput, Normalize(result.StandardOutput));
            Assert.Equal(expectedError, Normalize(result.StandardError));
            foreach (string path in mustNotExist)
            {
                Assert.False(File.Exists(path), $"A rejected build wrote {path}.");
            }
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

        /// <summary>A path the way the compiler prints it: with forward slashes.</summary>
        private static string Fwd(string path)
        {
            return path.Replace('\\', '/');
        }

        /// <summary>
        /// Writes one package directory: its manifest and its files.
        /// </summary>
        /// <param name="root">The directory the package directory is created in.</param>
        /// <param name="directoryName">The package directory's name.</param>
        /// <param name="manifest">The text of its <c>prolang.json</c>.</param>
        /// <param name="files">Each file's path relative to the package, and its text.</param>
        /// <returns>
        /// The package directory.
        /// </returns>
        /// <remarks>
        /// Line endings are written as <c>\n</c> whatever this source file uses, so the line and
        /// column numbers the tests expect do not depend on how the repository was checked out.
        /// </remarks>
        private static string WritePackage(string root, string directoryName, string manifest, params (string RelativePath, string Content)[] files)
        {
            string directory = Path.Combine(root, directoryName);
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "prolang.json"), manifest.ReplaceLineEndings("\n"));
            foreach ((string relativePath, string content) in files)
            {
                string path = Path.Combine(directory, relativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, content.ReplaceLineEndings("\n"));
            }

            return directory;
        }

        #endregion

        #region Nested Types

        /// <summary>
        /// Builds the compilers once for the whole class: Stage-1 (the self-hosted compiler compiled
        /// by this checkout's .NET compiler), and the native Stage-2 that Stage-1 builds from
        /// <c>compiler/prolang.json</c>.
        /// </summary>
        /// <remarks>
        /// Stage-2 is built with nothing but the package directory on the command line — no
        /// <c>--target</c>, no <c>--std</c> — so the entry module, the target and the standard
        /// library it is compiled against all come from the manifest, exactly as
        /// <c>compiler/build.ps1</c> builds it.
        /// </remarks>
        public sealed class CompilerFixture : IDisposable
        {

            #region Fields

            private readonly ScratchDirectory _scratch;

            #endregion

            #region Properties

            public string CompilerDir { get; }

            public string Stage1Exe { get; }

            public string Stage2Exe { get; }

            public string StdDir { get; }

            #endregion

            #region Constructors

            public CompilerFixture()
            {
                _scratch = ScratchDirectory.Create("pkg_prolangc_fixture");
                StdDir = Path.Combine(TestPaths.RepoRoot, "std");
                CompilerDir = Path.Combine(TestPaths.RepoRoot, "compiler");

                string binDir = Path.Combine(_scratch.Path, "stage1");
                CompileResult cliBuild = CompilerHarness.CompileToFile(binDir, Path.Combine(CompilerDir, "cli.prl"));
                Assert.True(cliBuild.Succeeded, cliBuild.DiagnosticText);

                bool ok = AppHost.TryCreate(cliBuild.AssemblyPath!, windowsGui: false, out string? stage1Exe, out string? err);
                Assert.True(ok, err);
                Assert.True(File.Exists(stage1Exe!), $"Missing launcher: {stage1Exe}");
                Stage1Exe = stage1Exe!;

                Stage2Exe = Path.Combine(_scratch.Path, "prolangc_stage2.exe");
                RunResult build2 = Run(Stage1Exe, ["build", CompilerDir, "-o", Stage2Exe]);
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
