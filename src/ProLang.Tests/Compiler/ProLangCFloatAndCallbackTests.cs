using ProLang.Tests.Infrastructure;

namespace ProLang.Tests.Compiler
{
    /// <summary>
    /// End-to-end native x86-64 tests for IEEE-754 floating-point types (<c>f32</c>/<c>float32</c>,
    /// <c>f64</c>/<c>float64</c>/<c>float</c>) and native function pointers / Win32 callbacks
    /// compiled with the Stage-2 <c>prolangc</c> compiler.
    /// </summary>
    public sealed class ProLangCFloatAndCallbackTests : IClassFixture<PackageBuildTests.CompilerFixture>
    {

        #region Fields

        private readonly PackageBuildTests.CompilerFixture _fixture;

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="ProLangCFloatAndCallbackTests"/> class.
        /// </summary>
        /// <param name="fixture">Shared fixture that builds the Stage-1 and Stage-2 compilers.</param>
        public ProLangCFloatAndCallbackTests(PackageBuildTests.CompilerFixture fixture)
        {
            ArgumentNullException.ThrowIfNull(fixture);
            _fixture = fixture;
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Verifies <c>f32</c>/<c>float32</c> arithmetic, NaN-safe comparisons, casts, containers,
        /// globals, and string formatting in a compiled native x86-64 executable.
        /// </summary>
        [Fact]
        public void Float32_ArithmeticComparisonsCastsContainersAndFormatting()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("prolangc_f32");
            string source = """
                global g_f32: f32 = 1.25f

                struct Vec2f
                {
                    x: float32;
                    y: f32;
                }

                class BoxF32
                {
                    val: f32;
                }

                func main()
                {
                    let a: float32 = 2.5
                    let b: f32 = 1.5f
                    let sum: f32 = a + b
                    let diff: f32 = a - b
                    let prod: f32 = a * b
                    let quot: f32 = 9.0f / 4.0f
                    let neg: f32 = -a

                    print("arith:" + string(sum) + "," + string(diff) + "," + string(prod) + "," + string(quot) + "," + string(neg))

                    let acc: f32 = 1.0f
                    acc += 2.5f
                    acc -= 0.25f
                    print("compound:" + string(acc))

                    let nan: f32 = 0.0f / 0.0f
                    print("cmp:" + string(a == a) + "," + string(a != b) + "," + string(b < a) + "," + string(a <= a) + "," + string(a > b) + "," + string(a >= a))
                    print("nan:" + string(nan == nan) + "," + string(nan != nan) + "," + string(nan < a) + "," + string(nan <= a) + "," + string(nan > a) + "," + string(nan >= a))

                    let i_neg: int = -7
                    let f_from_i: f32 = i_neg as f32
                    let i_back: int = f_from_i as int
                    let i64_val: int64 = -123456
                    let f_from_i64: f32 = i64_val as f32
                    let u32_val: uint32 = 42
                    let f_from_u32: f32 = u32_val as f32
                    let u64_val: uint64 = 1000
                    let f_from_u64: f32 = u64_val as f32
                    let d_wide: f64 = prod as f64
                    let f_narrow: f32 = d_wide as f32
                    print("casts:" + string(i_back) + "," + string(f_from_i64 as int64) + "," + string(f_from_u32 as uint32) + "," + string(f_from_u64 as uint64) + "," + string(f_narrow))

                    let v: Vec2f = Vec2f { x: 3.5, y: 4.5f }
                    let bx: BoxF32 = BoxF32 { val: 7.25f }
                    let sl: mut [f32] = slice_alloc<f32>(2)
                    sl[0] = v.x
                    sl[1] = v.y
                    g_f32 += 0.5f
                    print("cont:" + string(sl[0] + sl[1]) + "," + string(bx.val) + "," + string(g_f32))
                }
                """;

            RunResult run = BuildAndRun(scratch, "f32_test", source);

            Assert.Equal(0, run.ExitCode);
            Assert.Equal(
                string.Join(
                    "\n",
                    "arith:4,1,3.75,2.25,-2.5",
                    "compound:3.25",
                    "cmp:True,True,True,True,True,True",
                    "nan:False,True,False,False,False,False",
                    "casts:-7,-123456,42,1000,3.75",
                    "cont:8,7.25,1.75"),
                PackageBuildTests.Normalize(run.StandardOutput));
        }

        /// <summary>
        /// Verifies <c>f64</c>/<c>float64</c>/<c>float</c> 53-bit mantissa precision, special
        /// IEEE-754 values, and mixed integer+float Win64 ABI argument passing (including XMM1,
        /// XMM3, and stack float parameters).
        /// </summary>
        [Fact]
        public void Float64_PrecisionAndMixedWin64Abi()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("prolangc_f64");
            string source = """
                func mix(a: int, b: f32, c: int, d: f64, e: f32, f: f64) : f64
                {
                    return (a as f64) + (b as f64) + (c as f64) + d + (e as f64) + f
                }

                func main()
                {
                    let big: float64 = 9007199254740992.0
                    let big_prev: float = 9007199254740991.0
                    let diff: f64 = big - big_prev
                    print("prec:" + string(diff) + "," + string(big > big_prev))

                    let pos_inf: f64 = 1.0 / 0.0
                    let neg_inf: f64 = -1.0 / 0.0
                    let nan_v: f64 = 0.0 / 0.0
                    let neg_zero: f64 = -0.0
                    print("spec:" + string(pos_inf) + "," + string(neg_inf) + "," + string(nan_v) + "," + string(neg_zero))

                    let m: f64 = mix(10, 1.5f, 20, 2.25, 3.5f, 4.75)
                    print("mix:" + string(m))

                    let sci: f64 = 2.5e3 + 1.0e-1
                    print("sci:" + string(sci))
                }
                """;

            RunResult run = BuildAndRun(scratch, "f64_test", source);

            Assert.Equal(0, run.ExitCode);
            Assert.Equal(
                string.Join(
                    "\n",
                    "prec:1,True",
                    "spec:Infinity,-Infinity,NaN,-0",
                    "mix:42",
                    "sci:2500.1"),
                PackageBuildTests.Normalize(run.StandardOutput));
        }

        /// <summary>
        /// Verifies native function pointers stored in locals, parameters, structs, classes, and
        /// globals, including higher-order callbacks, void callbacks, >4-arg float indirect calls,
        /// null checks, and cast roundtrips.
        /// </summary>
        [Fact]
        public void FunctionPointers_LocalsParamsStructsGlobalsAndIndirectCalls()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("prolangc_fnptr");
            string source = """
                global g_acc: int = 0
                global g_op: func(int, int) : int = null

                struct Handler
                {
                    fn_i: func(int, int) : int;
                    fn_f: func(f64) : f64;
                }

                class Runner
                {
                    cb: func(int);
                }

                func my_add(a: int, b: int) : int
                {
                    return a + b
                }

                func my_mul(a: int, b: int) : int
                {
                    return a * b
                }

                func half_plus_one(x: f64) : f64
                {
                    return x * 0.5 + 1.0
                }

                func accum(v: int)
                {
                    g_acc = g_acc + v
                }

                func mix6(a: int, b: f32, c: int, d: f64, e: f32, f: f64) : f64
                {
                    return (a as f64) + (b as f64) + (c as f64) + d + (e as f64) + f
                }

                func apply_f64(x: f64, fn: func(f64) : f64) : f64
                {
                    return fn(x)
                }

                func main()
                {
                    let op: func(int, int) : int = my_add
                    let r1: int = op(12, 30)

                    g_op = my_mul
                    let r2: int = g_op(6, 7)

                    let h: Handler = Handler { fn_i: my_add, fn_f: half_plus_one }
                    let r3: int = h.fn_i(20, 22)
                    let r4: f64 = apply_f64(10.0, h.fn_f)

                    let rn: Runner = Runner { cb: accum }
                    rn.cb(15)
                    rn.cb(27)

                    let raw: uint64 = my_mul as uint64
                    let r5: int = (raw as func(int, int) : int)(8, 9)

                    let m_fn: func(int, f32, int, f64, f32, f64) : f64 = mix6
                    let r6: f64 = m_fn(1, 2.5f, 3, 4.25, 5.5f, 6.75)

                    let empty: func(int) = null
                    let is_null: bool = (empty == null)

                    print("fn:" + string(r1) + "," + string(r2) + "," + string(r3) + "," + string(r4) + "," + string(g_acc) + "," + string(r5) + "," + string(r6) + "," + string(is_null))
                }
                """;

            RunResult run = BuildAndRun(scratch, "fnptr_test", source);

            Assert.Equal(0, run.ExitCode);
            Assert.Equal("fn:42,42,42,6,42,72,23,True", PackageBuildTests.Normalize(run.StandardOutput));
        }

        /// <summary>
        /// Passes a real ProLang callback into Win32 <c>EnumWindows</c> (<c>user32.dll</c>),
        /// verifies Windows invokes the callback multiple times with the <c>lparam</c> state
        /// pointer, stops enumeration by returning <c>0</c>, and exits cleanly with code 0.
        /// </summary>
        [Fact]
        public void NativeWin32Callback_EnumWindows_InvokesProLangCallbackAndStops()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("prolangc_enumwindows");
            string source = """
                @[extern(lib = "user32.dll", symbol = "EnumWindows")]
                extern func win32_enum_windows(cb: uint64, lparam: int64) : int

                struct EnumState
                {
                    count: int;
                    seen_nonzero_hwnd: int;
                }

                func on_window(hwnd: uint64, lparam: int64) : int
                {
                    let st: *mut EnumState = (lparam as uint64) as *mut EnumState
                    st.*.count = st.*.count + 1
                    if (hwnd != 0)
                    {
                        st.*.seen_nonzero_hwnd = st.*.seen_nonzero_hwnd + 1
                    }
                    if (st.*.count >= 3)
                    {
                        return 0
                    }
                    return 1
                }

                func main()
                {
                    let st: EnumState = EnumState { count: 0, seen_nonzero_hwnd: 0 }
                    let st_ptr: *mut EnumState = &mut st
                    let cb_addr: uint64 = on_window as uint64
                    let res: int = win32_enum_windows(cb_addr, (st_ptr as uint64) as int64)
                    print("enum:" + string(st.count) + "," + string(st.seen_nonzero_hwnd) + "," + string(res))
                }
                """;

            RunResult run = BuildAndRun(scratch, "enumwindows_test", source, "user32.dll");

            Assert.Equal(0, run.ExitCode);
            Assert.Equal("enum:3,3,0", PackageBuildTests.Normalize(run.StandardOutput));
        }

        #endregion

        #region Private Methods

        private RunResult BuildAndRun(ScratchDirectory scratch, string name, string source, string? nativeLib = null)
        {
            string pkgDir = Path.Combine(scratch.Path, name);
            Directory.CreateDirectory(pkgDir);
            string depsJson = nativeLib is null
                ? ""
                : $",\n  \"dependencies\": {{ \"native_dep\": {{ \"native\": \"{nativeLib}\" }} }}";
            File.WriteAllText(
                Path.Combine(pkgDir, "prolang.json"),
                $$"""
                {
                  "name": "{{name}}",
                  "version": "0.1.0",
                  "entry": "main.prl"{{depsJson}}
                }
                """);
            File.WriteAllText(Path.Combine(pkgDir, "main.prl"), source);

            string exePath = Path.Combine(pkgDir, name + ".exe");
            string stdDir = Path.Combine(TestPaths.RepoRoot, "std");
            RunResult build = PackageBuildTests.Run(_fixture.Stage2Exe, ["build", pkgDir, "--std", stdDir, "-o", exePath]);
            Assert.True(build.Succeeded, build.Describe() + Environment.NewLine + build.StandardOutput + Environment.NewLine + build.StandardError);
            Assert.True(File.Exists(exePath), $"Expected built executable at {exePath}.");

            return PackageBuildTests.Run(exePath, []);
        }

        #endregion

    }
}
