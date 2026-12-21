using ProLang.Tests.Infrastructure;

namespace ProLang.Tests.Compiler
{
    /// <summary>
    /// End-to-end native x86-64 tests for the <c>std/edit</c> editor model, the
    /// <c>std/gfx</c> graphics stack, the <c>std/gui</c> widget kit, and the <c>ide</c>
    /// package built with the self-hosted Stage-2 <c>prolangc</c> compiler.
    /// </summary>
    /// <remarks>
    /// All packages are compiled from their <c>prolang.json</c> manifests by the real
    /// Stage-2 compiler. The <c>tests/edit</c>, <c>tests/gfx</c>, and <c>tests/gui</c>
    /// executables run directly and their complete stdout is asserted; the interactive
    /// <c>ide</c> executable is verified as a PE32+ binary without launching its window.
    /// </remarks>
    public sealed class GfxNativeTests : IClassFixture<PackageBuildTests.CompilerFixture>
    {

        #region Fields

        private readonly PackageBuildTests.CompilerFixture _fixture;

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="GfxNativeTests"/> class.
        /// </summary>
        /// <param name="fixture">Shared fixture that builds the Stage-1 and Stage-2 compilers.</param>
        public GfxNativeTests(PackageBuildTests.CompilerFixture fixture)
        {
            ArgumentNullException.ThrowIfNull(fixture);
            _fixture = fixture;
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Builds the <c>ide</c> package with the Stage-2 compiler and verifies that the
        /// resulting PE32+ executable imports the exact expected Win32 and OpenGL DLL set,
        /// including the <c>comdlg32</c>, <c>shell32</c>, and <c>ole32</c> dialog libraries and
        /// <c>dwmapi</c> for the themed title bar.
        /// </summary>
        [Fact]
        public void Build_IdePackage_ProducesPeImportingExpectedLibraries()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("gfx_ide_build");
            string ideDir = Path.Combine(TestPaths.RepoRoot, "ide");
            string exePath = scratch.File("ide.exe");

            RunResult build = PackageBuildTests.Run(_fixture.Stage2Exe, ["build", ideDir, "-o", exePath]);

            Assert.True(build.Succeeded, build.Describe() + Environment.NewLine + build.StandardOutput);
            Assert.True(File.Exists(exePath), $"Expected built executable at {exePath}.");

            string[] imported = PackageBuildTests.ReadImportedLibraries(exePath);
            Array.Sort(imported, StringComparer.OrdinalIgnoreCase);

            Assert.Equal(
                (string[])["comdlg32.dll", "dwmapi.dll", "gdi32.dll", "kernel32.dll", "ole32.dll", "opengl32.dll", "shell32.dll", "user32.dll"],
                imported);
        }

        /// <summary>
        /// Builds and runs the <c>tests/edit</c> package with the Stage-2 compiler and asserts
        /// exit code 0 along with its complete deterministic stdout.
        /// </summary>
        [Fact]
        public void BuildAndRun_EditTestPackage_PassesAllChecks()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("edit_tests_run");
            string editTestsDir = Path.Combine(TestPaths.RepoRoot, "tests", "edit");
            string exePath = scratch.File("edit-tests.exe");

            RunResult build = PackageBuildTests.Run(_fixture.Stage2Exe, ["build", editTestsDir, "-o", exePath]);

            Assert.True(build.Succeeded, build.Describe() + Environment.NewLine + build.StandardOutput);
            Assert.True(File.Exists(exePath), $"Expected built executable at {exePath}.");

            RunResult run = PackageBuildTests.Run(exePath, []);

            Assert.Equal(0, run.ExitCode);
            Assert.Equal(
                string.Join(
                    "\n",
                    "    39 ok   edit/buffer",
                    "    17 ok   edit/history",
                    "    54 ok   edit/syntax",
                    "    85 ok   edit/editor",
                    "    90 ok   edit/marks",
                    "     6 ok   edit/large",
                    "",
                    "passed 291 of 291"),
                PackageBuildTests.Normalize(run.StandardOutput));
        }

        /// <summary>
        /// Builds and runs the <c>tests/gfx</c> package with the Stage-2 compiler and asserts
        /// exit code 0 along with its complete deterministic stdout.
        /// </summary>
        [Fact]
        public void BuildAndRun_GfxTestPackage_PassesAllChecks()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("gfx_tests_run");
            string gfxTestsDir = Path.Combine(TestPaths.RepoRoot, "tests", "gfx");
            string exePath = scratch.File("gfx-tests.exe");

            RunResult build = PackageBuildTests.Run(_fixture.Stage2Exe, ["build", gfxTestsDir, "-o", exePath]);

            Assert.True(build.Succeeded, build.Describe() + Environment.NewLine + build.StandardOutput);
            Assert.True(File.Exists(exePath), $"Expected built executable at {exePath}.");

            RunResult run = PackageBuildTests.Run(exePath, []);

            Assert.Equal(0, run.ExitCode);
            Assert.Equal(
                string.Join(
                    "\n",
                    "    23 ok   gfx/f32",
                    "    19 ok   os/wstr",
                    "    17 ok   gfx/window",
                    "    45 ok   gfx/canvas",
                    "    42 ok   gfx/text",
                    "    57 ok   gfx/events",
                    "    57 ok   gfx/vector",
                    "    33 ok   gfx/shapes",
                    "",
                    "passed 293 of 293"),
                PackageBuildTests.Normalize(run.StandardOutput));
        }

        /// <summary>
        /// Builds and runs the <c>tests/gui</c> package with the Stage-2 compiler and asserts
        /// exit code 0 along with its complete deterministic stdout.
        /// </summary>
        [Fact]
        public void BuildAndRun_GuiTestPackage_PassesAllChecks()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("gui_tests_run");
            string guiTestsDir = Path.Combine(TestPaths.RepoRoot, "tests", "gui");
            string exePath = scratch.File("gui-tests.exe");

            RunResult build = PackageBuildTests.Run(_fixture.Stage2Exe, ["build", guiTestsDir, "-o", exePath]);

            Assert.True(build.Succeeded, build.Describe() + Environment.NewLine + build.StandardOutput);
            Assert.True(File.Exists(exePath), $"Expected built executable at {exePath}.");

            RunResult run = PackageBuildTests.Run(exePath, []);

            Assert.Equal(0, run.ExitCode);
            Assert.Equal(
                string.Join(
                    "\n",
                    "    65 ok   gui/layout",
                    "    18 ok   gui/routing",
                    "    11 ok   gui/focus",
                    "    31 ok   gui/widgets",
                    "    37 ok   gui/paint",
                    "    60 ok   gui/icons",
                    "    24 ok   gui/themes",
                    "   102 ok   gui/menu",
                    "    18 ok   gui/tooltips",
                    "    50 ok   gui/hover",
                    "    38 ok   gui/icon-cache",
                    "    74 ok   gui/theme-fields",
                    "    45 ok   gui/gutter",
                    "     4 ok   os/clipboard",
                    "    51 ok   gui/code",
                    "    22 ok   gui/tabs",
                    "    28 ok   gui/tree",
                    "    95 ok   gui/context-menu",
                    "    34 ok   gui/listing",
                    "    62 ok   gui/tree-edit",
                    "    54 ok   os/fs",
                    "    65 ok   os/process",
                    "",
                    "passed 988 of 988"),
                PackageBuildTests.Normalize(run.StandardOutput));
        }

        /// <summary>
        /// Builds and runs the <c>tests/ide</c> package with the Stage-2 compiler and asserts
        /// exit code 0 along with its complete deterministic stdout. The repository root and
        /// the Stage-2 compiler path are passed as arguments; the <c>ide/solution</c> checks use
        /// that compiler to build and run a freshly created solution.
        /// </summary>
        [Fact]
        public void BuildAndRun_IdeUnitTestPackage_PassesAllChecks()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("ide_tests_run");
            string ideTestsDir = Path.Combine(TestPaths.RepoRoot, "tests", "ide");
            string exePath = scratch.File("ide-tests.exe");

            RunResult build = PackageBuildTests.Run(_fixture.Stage2Exe, ["build", ideTestsDir, "-o", exePath]);

            Assert.True(build.Succeeded, build.Describe() + Environment.NewLine + build.StandardOutput);
            Assert.True(File.Exists(exePath), $"Expected built executable at {exePath}.");

            RunResult run = PackageBuildTests.Run(exePath, [TestPaths.RepoRoot, _fixture.Stage2Exe]);

            Assert.Equal(
                string.Join(
                    "\n",
                    "     9 ok   ide/main-detect",
                    "    34 ok   ide/project",
                    "    18 ok   ide/diagnostics",
                    "    65 ok   ide/solution",
                    "    15 ok   ide/save",
                    "   101 ok   ide/commands",
                    "    92 ok   ide/explorer",
                    "    33 ok   ide/status",
                    "    24 ok   ide/welcome",
                    "    12 ok   ide/line-map",
                    "    38 ok   ide/breakpoints",
                    "    10 ok   ide/debug-commands",
                    "    37 ok   ide/debug-status",
                    "     6 ok   ide/call-stack",
                    "    33 ok   ide/locals",
                    "    22 ok   ide/debug-hover",
                    "    75 ok   ide/listing",
                    "    28 ok   ide/listing-commands",
                    "    26 ok   ide/registers",
                    "   138 ok   ide/nav",
                    "",
                    "passed 816 of 816"),
                PackageBuildTests.Normalize(run.StandardOutput));
            Assert.Equal(0, run.ExitCode);
        }

        /// <summary>
        /// Builds and runs the <c>tests/lsp</c> package with the Stage-2 compiler and asserts
        /// exit code 0 along with its complete deterministic stdout.
        /// </summary>
        [Fact]
        public void BuildAndRun_LspTestPackage_PassesAllChecks()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("lsp_tests_run");
            string lspTestsDir = Path.Combine(TestPaths.RepoRoot, "tests", "lsp");
            string exePath = scratch.File("lsp-tests.exe");

            RunResult build = PackageBuildTests.Run(_fixture.Stage2Exe, ["build", lspTestsDir, "-o", exePath]);

            Assert.True(build.Succeeded, build.Describe() + Environment.NewLine + build.StandardOutput);
            Assert.True(File.Exists(exePath), $"Expected built executable at {exePath}.");

            RunResult run = PackageBuildTests.Run(exePath, [TestPaths.RepoRoot]);

            Assert.Equal(0, run.ExitCode);
            Assert.Equal(
                string.Join(
                    "\n",
                    "    14 ok   lsp/protocol",
                    "    11 ok   lsp/index",
                    "    17 ok   lsp/nav",
                    "    10 ok   lsp/complete",
                    "     8 ok   lsp/format",
                    "    57 ok   lsp/hover",
                    "",
                    "passed 117 of 117"),
                PackageBuildTests.Normalize(run.StandardOutput));
        }

        #endregion

    }
}
