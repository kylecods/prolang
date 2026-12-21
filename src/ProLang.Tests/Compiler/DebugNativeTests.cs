using ProLang.Tests.Infrastructure;

namespace ProLang.Tests.Compiler
{
    /// <summary>
    /// End-to-end tests for <c>prolangc build --debug</c> and the <c>std/debug</c> debugger
    /// library, built with the self-hosted Stage-2 <c>prolangc</c> compiler.
    /// </summary>
    /// <remarks>
    /// The <c>tests/debug</c> package debugs real programs, the ones under
    /// <c>tests/debug/targets</c>, through the Win32 debug API. The debug information file is
    /// asserted as a whole for one small program, so it also names every runtime function and its
    /// address: a change to the native runtime or to code generation changes it.
    /// </remarks>
    public sealed class DebugNativeTests : IClassFixture<PackageBuildTests.CompilerFixture>
    {

        #region Fields

        private const string OtherSource = """
            func add(a: int, b: int) : int
            {
                if (a > 100) { return a }
                return a + b
            }
            """;

        private const string SmallDebugInfo = """
            prldbg 1
            image 1000 1000 344f 6000 188
            files 2
            file {dir}/small.prl
            file {dir}/other.prl
            types 4
            type int 4 -1 0 int
            type uint 8 -1 0 uint64
            type enum 4 -1 2 Level
            member 1 LOW
            member 9 HIGH
            type class 16 -1 2 Item
            field 0 0 level
            field 8 3 next
            globals 17
            global 6100 0 1 15 limit
            global 6108 1 0 35 __prl_rt_bump_cur
            global 6110 1 0 36 __prl_rt_bump_end
            global 6118 1 0 37 __prl_rt_active_chunk
            global 6120 1 0 38 __prl_rt_chunks_head
            global 6128 1 0 39 __prl_rt_heap_min
            global 6130 1 0 40 __prl_rt_heap_max
            global 6138 1 0 41 __prl_rt_gc_bytes_alloc
            global 6140 1 0 42 __prl_rt_gc_threshold
            global 6148 1 0 43 __prl_rt_gc_live_bytes
            global 6150 1 0 44 __prl_rt_gc_count
            global 6158 1 0 45 __prl_rt_gc_mark_buf
            global 6160 1 0 46 __prl_rt_gc_mark_cap
            global 6168 1 0 47 __prl_rt_gc_mark_top
            global 6170 1 0 48 __prl_rt_gc_mark_ovf
            global 6178 1 0 49 __prl_rt_region_slab
            global 6180 1 0 50 __prl_rt_fl_base
            funcs 79
            func 1000 103c 1000 entry 0 0 0 _start
            func 103c 1044 103c leaf 0 0 0 __prl_slice_alloc
            func 1044 1050 1044 leaf 0 0 0 __prl_slice_alloc_atomic
            func 1050 10b4 1050 rbp 0 0 0 __prl_slice_alloc_ex
            func 10b4 10f9 10b4 leaf 0 0 0 __prl_chkstk
            func 10f9 1148 10f9 rbp 0 0 0 __prl_fail
            func 1148 11c0 1148 rbp 0 0 0 __prl_fail2
            func 11c0 11cc 11c0 leaf 0 0 0 __prl_bounds_fail
            func 11cc 11d8 11cc leaf 0 0 0 __prl_slice_fail
            func 11d8 11e4 11d8 leaf 0 0 0 __prl_str_index_fail
            func 11e4 11f0 11e4 leaf 0 0 0 __prl_div_zero
            func 11f0 11fc 11f0 leaf 0 0 0 __prl_div_overflow
            func 11fc 1256 11fc leaf 0 0 0 __prl_memcpy
            func 1256 12b2 1256 rbp 0 0 0 __prl_str_alloc
            func 12b2 12de 12b2 leaf 0 0 0 __prl_cstr_len
            func 12de 132c 12de rbp 0 0 0 __prl_str_from_cstr
            func 132c 1364 132c rbp 0 0 0 __prl_str_from_bytes
            func 1364 1375 1364 leaf 0 0 0 __prl_strlen
            func 1375 13b0 1375 rbp 0 0 0 __prl_write_handle
            func 13b0 13d2 13b0 rbp 0 0 0 __prl_write_stdout
            func 13d2 140a 13d2 rbp 0 0 0 __prl_print_str
            func 140a 1427 140a rbp 0 0 0 __prl_print_int
            func 1427 1439 1427 leaf 0 0 0 __prl_assert
            func 1439 1469 1439 rbp 0 0 0 __prl_file_exists
            func 1469 15a6 1469 rbp 0 0 0 __prl_read_file_bytes
            func 15a6 16a5 15a6 rbp 0 0 0 __prl_write_file_bytes
            func 16a5 1af7 16a5 rbp 0 0 0 __prl_parse_argv
            func 1af7 1b1c 1af7 rbp 0 0 0 __prl_console_write
            func 1b1c 1b56 1b1c rbp 0 0 0 __prl_console_hide_cursor
            func 1b56 1b99 1b56 rbp 0 0 0 __prl_console_set_cursor
            func 1b99 1bce 1b99 rbp 0 0 0 __prl_console_set_color
            func 1bce 1bea 1bce rbp 0 0 0 __prl_console_reset_color
            func 1bea 1c89 1bea rbp 0 0 0 __prl_console_key_available
            func 1c89 1d07 1c89 rbp 0 0 0 __prl_console_read_key
            func 1d07 1d1d 1d07 rbp 0 0 0 __prl_thread_sleep
            func 1d1d 1d58 1d1d rbp 0 0 0 __prl_gc_collect
            func 1d58 1d71 1d5c rbp 0 0 0 __prl_init_globals
            func 1d71 1e15 1d7d rbp 1 17 4 main
            var local -16 1d87 1e0c 2 level
            var local -24 1daa 1e0c 3 item
            var local -32 1db1 1e0c 0 total
            var local -40 1dc5 1e00 0 i
            func 1e15 1e5b 1e2b rbp 2 1 2 add
            var param -8 1e2b 1e5b 0 a
            var param -16 1e2b 1e5b 0 b
            func 1e5b 1e6a 1e5b rbp 0 0 0 __prl_rt_r64
            func 1e6a 1e7c 1e6a rbp 0 0 0 __prl_rt_w64
            func 1e7c 1e8b 1e7c rbp 0 0 0 __prl_rt_r32
            func 1e8b 1e9b 1e8b rbp 0 0 0 __prl_rt_r8
            func 1e9b 1ead 1e9b rbp 0 0 0 __prl_rt_w8
            func 1ead 2045 1ead rbp 0 0 0 __prl_gc_size_class
            func 2045 20b7 2045 rbp 0 0 0 __prl_gc_set_bit
            func 20b7 2132 20b7 rbp 0 0 0 __prl_gc_clear_bit
            func 2132 21c5 2132 rbp 0 0 0 __prl_heap_track_range
            func 21c5 225e 21c5 rbp 0 0 0 __prl_gc_fl_push
            func 225e 24c7 225e rbp 0 0 0 __prl_gc_freelist_alloc
            func 24c7 258b 24c7 rbp 0 0 0 __prl_bump_commit
            func 258b 2686 258b rbp 0 0 0 __prl_alloc_new_chunk
            func 2686 2817 2686 rbp 0 0 0 __prl_alloc_large
            func 2817 283b 2817 rbp 0 0 0 __prl_alloc
            func 283b 2862 283b rbp 0 0 0 __prl_alloc_atomic
            func 2862 2b24 2862 rbp 0 0 0 __prl_alloc_ex
            func 2b24 2e96 2b24 rbp 0 0 0 __prl_gc_mark_ptr
            func 2e96 2f23 2e96 rbp 0 0 0 __prl_gc_mark_range
            func 2f23 35ed 2f23 rbp 0 0 0 __prl_gc_collect_impl
            func 35ed 3717 35ed rbp 0 0 0 __prl_region_begin
            func 3717 3830 3717 rbp 0 0 0 __prl_region_end
            func 3830 3857 3830 rbp 0 0 0 __prl_rt_str_len
            func 3857 388b 3857 rbp 0 0 0 __prl_rt_str_new
            func 388b 3945 388b rbp 0 0 0 __prl_rt_copy
            func 3945 3a95 3945 rbp 0 0 0 __prl_str_eq
            func 3a95 3b1c 3a95 rbp 0 0 0 __prl_str_concat
            func 3b1c 3b71 3b1c rbp 0 0 0 __prl_str_charcode
            func 3b71 3c10 3b71 rbp 0 0 0 __prl_str_substring
            func 3c10 3d38 3c10 rbp 0 0 0 __prl_str_index_of
            func 3d38 3da9 3d38 rbp 0 0 0 __prl_str_hash
            func 3da9 3ea6 3da9 rbp 0 0 0 __prl_rt_fmt_u64
            func 3ea6 3eca 3ea6 rbp 0 0 0 __prl_u64_to_str
            func 3eca 3ef7 3eca rbp 0 0 0 __prl_u32_to_str
            func 3ef7 3f4e 3ef7 rbp 0 0 0 __prl_int_to_str
            func 3f4e 3f79 3f4e rbp 0 0 0 __prl_bool_to_str
            func 3f79 3fae 3f79 rbp 0 0 0 __prl_char_to_str
            func 3fae 43f0 3fae rbp 0 0 0 __prl_rt_fmt_f64
            func 43f0 4417 43f0 rbp 0 0 0 __prl_f64_to_str
            func 4417 444f 4417 rbp 0 0 0 __prl_f32_to_str
            lines 11
            line 1d5c stmt 1 15
            line 1d7d stmt 1 19
            line 1d87 stmt 1 20
            line 1daa stmt 1 21
            line 1db1 stmt 1 22
            line 1dd2 stmt 1 24
            line 1def cont 1 22
            line 1e00 stmt 1 26
            line 1e2b stmt 2 3
            line 1e39 stmt 2 3
            line 1e45 stmt 2 4
            end
            """;

        private const string SmallSource = """
            import "other.prl"

            enum Level
            {
                LOW = 1,
                HIGH = 9
            }

            class Item
            {
                level: int;
                next: Item;
            }

            global limit: int = 3

            func main() : int
            {
                let level = Level.HIGH
                let item: Item = Item { level: level, next: null }
                let total: int = 0
                for (let i = 1 to limit)
                {
                    total = add(total, item.level)
                }
                return total
            }
            """;

        private readonly PackageBuildTests.CompilerFixture _fixture;

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="DebugNativeTests"/> class.
        /// </summary>
        /// <param name="fixture">Shared fixture that builds the Stage-1 and Stage-2 compilers.</param>
        public DebugNativeTests(PackageBuildTests.CompilerFixture fixture)
        {
            ArgumentNullException.ThrowIfNull(fixture);
            _fixture = fixture;
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Builds the debuggee programs with <c>--debug</c> and the <c>tests/debug</c> package,
        /// runs the package against them, and asserts exit code 0 along with its complete
        /// deterministic stdout.
        /// </summary>
        [Fact]
        public void BuildAndRun_DebugTestPackage_PassesAllChecks()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("debug_tests_run");
            string debugTestsDir = Path.Combine(TestPaths.RepoRoot, "tests", "debug");
            foreach (string target in new[] { "flow", "values", "split", "crash", "exit_code", "spin", "failures" })
            {
                string source = Path.Combine(debugTestsDir, "targets", target + ".prl");
                RunResult targetBuild = PackageBuildTests.Run(
                    _fixture.Stage2Exe,
                    ["build", source, "--std", _fixture.StdDir, "-o", scratch.File(target + ".exe"), "--debug"]);
                Assert.True(targetBuild.Succeeded, targetBuild.Describe() + Environment.NewLine + targetBuild.StandardOutput);
            }

            string exePath = scratch.File("debug-tests.exe");
            RunResult build = PackageBuildTests.Run(_fixture.Stage2Exe, ["build", debugTestsDir, "-o", exePath]);
            Assert.True(build.Succeeded, build.Describe() + Environment.NewLine + build.StandardOutput);
            Assert.True(File.Exists(exePath), $"Expected built executable at {exePath}.");

            RunResult run = PackageBuildTests.Run(exePath, [scratch.Path]);

            Assert.Equal(
                string.Join(
                    "\n",
                    "    42 ok   debug/info",
                    "    13 ok   debug/calls",
                    "    78 ok   debug/breakpoints",
                    "    62 ok   debug/stepping",
                    "    79 ok   debug/values",
                    "    60 ok   debug/process",
                    "   135 ok   debug/failures",
                    "    71 ok   debug/pause-stop",
                    "",
                    "passed 540 of 540"),
                PackageBuildTests.Normalize(run.StandardOutput));
            Assert.Equal(0, run.ExitCode);
        }

        /// <summary>
        /// Debug information can only be written beside an x86-64 PE executable; every other
        /// request is refused with a single line and no output file.
        /// </summary>
        /// <param name="target">The value of <c>--target</c>.</param>
        /// <param name="format">The value of <c>--format</c>.</param>
        [Theory]
        [InlineData("x86_64", "elf")]
        [InlineData("x86_64", "coff")]
        public void Build_DebugForOtherOutput_IsRefused(string target, string format)
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("debug_refused_" + format);
            string source = WriteSmallProgram(scratch);
            string output = scratch.File("small.out");

            RunResult build = PackageBuildTests.Run(
                _fixture.Stage2Exe,
                ["build", source, "--std", _fixture.StdDir, "--target", target, "--format", format, "-o", output, "--debug"]);

            Assert.Equal(1, build.ExitCode);
            Assert.Equal(
                "prolangc build: --debug supports only x86_64 executables (--target x86_64 --format pe)",
                PackageBuildTests.Normalize(build.StandardError));
            Assert.False(File.Exists(output));
            Assert.False(File.Exists(output + ".prldbg"));
        }

        /// <summary>
        /// The debug information of a small two-file program is exactly the documented text, two
        /// builds give the same one, and a build without <c>--debug</c> writes none.
        /// </summary>
        [Fact]
        public void Build_WithDebug_WritesExactDebugInfo()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("debug_info_text");
            string source = WriteSmallProgram(scratch);
            string plainExe = scratch.File("plain.exe");
            string firstExe = scratch.File("first.exe");
            string secondExe = scratch.File("second.exe");

            RunResult plain = PackageBuildTests.Run(
                _fixture.Stage2Exe,
                ["build", source, "--std", _fixture.StdDir, "--target", "x86_64", "-o", plainExe]);
            Assert.True(plain.Succeeded, plain.Describe() + Environment.NewLine + plain.StandardOutput);
            foreach (string exe in new[] { firstExe, secondExe })
            {
                RunResult build = PackageBuildTests.Run(
                    _fixture.Stage2Exe,
                    ["build", source, "--std", _fixture.StdDir, "--target", "x86_64", "-o", exe, "--debug"]);
                Assert.True(build.Succeeded, build.Describe() + Environment.NewLine + build.StandardOutput);
            }

            string expected = SmallDebugInfo.ReplaceLineEndings("\n").Replace("{dir}", scratch.Path.Replace('\\', '/'), StringComparison.Ordinal) + "\n";
            Assert.Equal(expected, File.ReadAllText(firstExe + ".prldbg"));
            Assert.Equal(expected, File.ReadAllText(secondExe + ".prldbg"));
            Assert.Equal(File.ReadAllBytes(firstExe), File.ReadAllBytes(secondExe));
            Assert.False(File.Exists(plainExe + ".prldbg"));

            // 3 * 9: the program behaves the same either way
            Assert.Equal(27, PackageBuildTests.Run(plainExe, []).ExitCode);
            Assert.Equal(27, PackageBuildTests.Run(firstExe, []).ExitCode);
        }

        #endregion

        #region Private Methods

        private static string WriteSmallProgram(ScratchDirectory scratch)
        {
            string source = scratch.File("small.prl");
            File.WriteAllText(source, SmallSource);
            File.WriteAllText(scratch.File("other.prl"), OtherSource);

            return source;
        }

        #endregion

    }
}
