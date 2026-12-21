using ProLang.Tests.Infrastructure;

namespace ProLang.Tests.Compiler
{
    /// <summary>
    /// End-to-end native x86-64, IR, and diagnostic tests for <c>async</c>/<c>await</c> state machines,
    /// cooperative multitasking (<c>Task&lt;T&gt;</c>, <c>block_on</c>, <c>spawn</c>, <c>yield_now</c>,
    /// <c>task_ready</c>, <c>std/async</c>), and declarative custom attributes (<c>attribute Name(...)</c>,
    /// <c>@[attribute_usage(...)]</c>, reflection-free <c>has_attr</c>/<c>attr_count</c>/<c>attr_get*</c>)
    /// compiled with the Stage-2 <c>prolangc</c> compiler.
    /// </summary>
    public sealed class ProLangCAsyncAndCustomAttributeTests : IClassFixture<PackageBuildTests.CompilerFixture>
    {

        #region Fields

        private readonly PackageBuildTests.CompilerFixture _fixture;

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="ProLangCAsyncAndCustomAttributeTests"/> class.
        /// </summary>
        /// <param name="fixture">Shared fixture that builds the Stage-1 and Stage-2 compilers.</param>
        public ProLangCAsyncAndCustomAttributeTests(PackageBuildTests.CompilerFixture fixture)
        {
            ArgumentNullException.ThrowIfNull(fixture);
            _fixture = fixture;
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Verifies true interleaved cooperative multitasking with <c>spawn</c>, <c>yield_now</c>,
        /// <c>async func main()</c>, and <c>for</c> loops surviving suspension points.
        /// </summary>
        [Fact]
        public void Async_CooperativeSpawnAndYield_InterleavesWorkersDeterministically()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("prolangc_async_interleave");
            string source = """
                async func worker(id: int, steps: int) : Task<int>
                {
                    let acc: int = 0
                    for (let i = 1 to steps)
                    {
                        print("w" + string(id) + ":" + string(i))
                        acc = acc + i
                        await yield_now()
                    }
                    return acc
                }

                async func main()
                {
                    let t1: Task<int> = spawn(worker(1, 3))
                    let t2: Task<int> = spawn(worker(2, 3))
                    let r1: int = await t1
                    let r2: int = await t2
                    print("sum=" + string(r1 + r2))
                }
                """;

            RunResult run = BuildAndRun(scratch, "async_interleave", source);

            Assert.Equal(0, run.ExitCode);
            Assert.Equal(
                string.Join(
                    "\n",
                    "w1:1",
                    "w2:1",
                    "w1:2",
                    "w2:2",
                    "w1:3",
                    "w2:3",
                    "sum=12"),
                PackageBuildTests.Normalize(run.StandardOutput));
        }

        /// <summary>
        /// Verifies nested <c>await</c> inside arithmetic, calls, <c>if</c>/<c>elif</c>, <c>while</c>,
        /// and short-circuit <c>&amp;&amp;</c>/<c>||</c> (confirming the right-hand side is never polled
        /// when the left-hand side short-circuits).
        /// </summary>
        [Fact]
        public void Async_NestedExpressionsControlFlowAndShortCircuit_PreserveSemantics()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("prolangc_async_exprs");
            string source = """
                global g_rhs_calls: int = 0

                async func fetch(v: int) : Task<int>
                {
                    await yield_now()
                    return v * 10
                }

                async func record_flag(res: bool) : Task<bool>
                {
                    g_rhs_calls = g_rhs_calls + 1
                    await yield_now()
                    return res
                }

                async func has_more(rem: *mut int) : Task<bool>
                {
                    await yield_now()
                    let cur: int = rem.*
                    rem.* = cur - 1
                    return cur > 0
                }

                async func add3(a: int, b: int, c: int) : Task<int>
                {
                    await yield_now()
                    return a + b + c
                }

                async func main()
                {
                    let expr_val: int = (await fetch(1)) + (await fetch(2)) * 3
                    let call_val: int = await add3(await fetch(1), await fetch(2), await fetch(3))

                    let sc1: bool = false && (await record_flag(true))
                    let sc2: bool = true || (await record_flag(false))
                    let sc3: bool = true && (await record_flag(true))

                    let branch: string = ""
                    if (await record_flag(false))
                    {
                        branch = "then"
                    }
                    elif (await record_flag(true))
                    {
                        branch = "elif"
                    }
                    else
                    {
                        branch = "else"
                    }

                    let rem: int = 3
                    let ticks: int = 0
                    while (await has_more(&mut rem))
                    {
                        ticks = ticks + 1
                    }

                    print("expr:" + string(expr_val) + "," + string(call_val))
                    print("sc:" + string(sc1) + "," + string(sc2) + "," + string(sc3) + "," + string(g_rhs_calls))
                    print("ctrl:" + branch + "," + string(ticks))
                }
                """;

            RunResult run = BuildAndRun(scratch, "async_exprs", source);

            Assert.Equal(0, run.ExitCode);
            Assert.Equal(
                string.Join(
                    "\n",
                    "expr:70,60",
                    "sc:False,True,True,3",
                    "ctrl:elif,3"),
                PackageBuildTests.Normalize(run.StandardOutput));
        }

        /// <summary>
        /// Verifies rich types surviving suspension and GC collection: value structs, classes, strings,
        /// floats, slices, fixed arrays, generic <c>async func</c>, <c>imp</c> async methods,
        /// <c>task_ready</c>, <c>task_is_ready</c>, synchronous <c>block_on</c>, and <c>import "async"</c>.
        /// </summary>
        [Fact]
        public void Async_RichTypesGcSafetyMethodsGenericsAndStdAsync_WorkEndToEnd()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("prolangc_async_rich");
            string source = """
                import "async"

                struct Pair
                {
                    x: int;
                    y: int;
                }

                class Counter
                {
                    label: string;
                    total: int;
                }

                imp Counter
                {
                    async func add_step(self: Counter, delta: int) : Task<int>
                    {
                        await yield_now()
                        self.total = self.total + delta
                        return self.total
                    }
                }

                async func id_async<T>(v: T) : Task<T>
                {
                    await yield_now()
                    return v
                }

                async func make_pair(a: int, b: int) : Task<Pair>
                {
                    let local_str: string = "kept-" + string(a)
                    let fixed_buf: [int; 3] = [1, 2, 3]
                    fixed_buf[1] = await id_async<int>(b)
                    await yield_now()
                    gc_collect()
                    assert(local_str == "kept-" + string(a), "string survived GC while suspended")
                    return Pair { x: fixed_buf[0] + fixed_buf[2], y: fixed_buf[1] }
                }

                async func make_slice(n: int) : Task<mut [int]>
                {
                    let sl: mut [int] = slice_alloc<int>(n)
                    for (let i = 0 to n - 1)
                    {
                        sl[i] = (i + 1) * 5
                        await yield_now()
                    }
                    return sl
                }

                async func compute_f64(x: f64) : Task<f64>
                {
                    await yield_now()
                    return x * 2.5
                }

                async func run_all() : Task<string>
                {
                    let p: Pair = await make_pair(7, 38)
                    let sl: mut [int] = await make_slice(3)
                    let d: f64 = await compute_f64(3.0)

                    let c: Counter = Counter { label: "ctr", total: 10 }
                    let c1: int = await c->add_step(15)
                    let c2: int = await c->add_step(17)

                    let ready_t: Task<int> = task_ready(99)
                    let was_ready: bool = task_is_ready(ready_t)
                    let r_a: int = await ready_t
                    let r_b: int = await ready_t

                    let jsum: int = await async_join_sum(id_async<int>(19), id_async<int>(23))
                    let tlist: mut [Task<int>] = slice_alloc<Task<int>>(3)
                    tlist[0] = id_async<int>(10)
                    tlist[1] = id_async<int>(20)
                    tlist[2] = id_async<int>(30)
                    let all_res: mut [int] = await async_all_int(tlist)

                    await sleep_async(5)

                    return string(p.x + p.y) + "|" + string(sl[0] + sl[1] + sl[2]) + "|" + string(d)
                        + "|" + string(c1) + "," + string(c2) + "|" + string(was_ready) + "," + string(r_a) + "," + string(r_b)
                        + "|" + string(jsum) + "|" + string(all_res[0] + all_res[1] + all_res[2])
                }

                func main()
                {
                    let summary: string = block_on(run_all())
                    print(summary)
                }
                """;

            RunResult run = BuildAndRun(scratch, "async_rich", source);

            Assert.Equal(0, run.ExitCode);
            Assert.Equal("42|30|7.5|25,42|True,99,99|42|60", PackageBuildTests.Normalize(run.StandardOutput));
        }

        /// <summary>
        /// Verifies that <c>prolangc build --emit-ir</c> emits the exact stackless state machine
        /// (<c>&lt;name&gt;$poll</c>, constructor <c>&lt;name&gt;</c>, and cooperative runtime helpers)
        /// and rejects invalid async usage with clear diagnostics.
        /// </summary>
        [Fact]
        public void Async_EmitsStateMachineIrAndRejectsInvalidUsage()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("prolangc_async_diag");
            string validPath = Path.Combine(scratch.Path, "valid_async.prl");
            File.WriteAllText(
                validPath,
                """
                async func step(n: int) : Task<int>
                {
                    await yield_now()
                    return n + 1
                }

                async func main()
                {
                    let r: int = await step(41)
                    print(r)
                }
                """);

            string stdDir = Path.Combine(TestPaths.RepoRoot, "std");
            RunResult irRun = PackageBuildTests.Run(_fixture.Stage2Exe, ["build", validPath, "--target", "x86_64", "--std", stdDir, "--emit-ir"]);
            Assert.True(irRun.Succeeded, irRun.Describe() + Environment.NewLine + irRun.StandardOutput);
            string ir = PackageBuildTests.Normalize(irRun.StandardOutput);
            Assert.Contains("func step$poll (params 1,", ir, StringComparison.Ordinal);
            Assert.Contains("func step (params 1,", ir, StringComparison.Ordinal);
            Assert.Contains("func __prl_async_main$poll (params 1,", ir, StringComparison.Ordinal);
            Assert.Contains("func __prl_async_block_on (params 1,", ir, StringComparison.Ordinal);
            Assert.Contains("func __prl_async_yield_poll (params 1,", ir, StringComparison.Ordinal);

            string badAwaitPath = Path.Combine(scratch.Path, "bad_await.prl");
            File.WriteAllText(
                badAwaitPath,
                """
                func sync_fn()
                {
                    let x: int = await task_ready(1)
                }

                async func bad_ret() : int
                {
                    return 1
                }

                async func bad_operand() : Task<void>
                {
                    let y: int = await 123
                }

                func main()
                {
                }
                """);

            RunResult badRun = PackageBuildTests.Run(_fixture.Stage2Exe, ["build", badAwaitPath, "--target", "x86_64", "--std", stdDir]);
            Assert.False(badRun.Succeeded);
            string badOut = PackageBuildTests.Normalize(badRun.StandardOutput);
            Assert.Contains("'await' can only be used inside an 'async' function", badOut, StringComparison.Ordinal);
            Assert.Contains("async function 'bad_ret' must return 'Task<T>'", badOut, StringComparison.Ordinal);
            Assert.Contains("cannot 'await' value of non-Task type 'int'", badOut, StringComparison.Ordinal);
        }

        /// <summary>
        /// Verifies declarative custom attributes (<c>attribute Name(...)</c>, <c>@[attribute_usage(...)]</c>),
        /// defaults, enum constant arguments, and both compile-time folded and runtime dynamic
        /// <c>has_attr</c>/<c>attr_count</c>/<c>attr_get*</c> queries in a native x86-64 executable.
        /// </summary>
        [Fact]
        public void NativeCustomAttributes_DeclarationsValidationDefaultsAndQueries_WorkEndToEnd()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("prolangc_custom_attrs");
            string source = """
                enum HttpVerb
                {
                    Get = 0,
                    Post = 1
                }

                @[attribute_usage(targets = "func", repeatable = false)]
                attribute Route(path: string, verb: int = HttpVerb.Get, version: int = 1, auth: bool = false)

                @[attribute_usage(targets = "func|struct|class|field|enum|enum_member|global", repeatable = true)]
                attribute Tag(name: string, weight: int = 10)

                @[attribute_usage(targets = "func")]
                attribute Marker

                @[Tag("global_tag", weight = 7)]
                global g_ver: int = 1

                @[Tag("model", weight = 5)]
                struct User
                {
                    @[Tag("pk")]
                    id: int;
                }

                imp User
                {
                    @[Tag("method_tag", weight = 3)]
                    func get_id(self: User) : int
                    {
                        return self.id
                    }
                }

                @[Route("/items", verb = HttpVerb.Post, auth = true)]
                @[Tag("api")]
                @[Tag("v2", weight = 20)]
                @[Marker]
                func create_item() : int
                {
                    return 201
                }

                func dyn_probe(target: string, attr: string, field: string, idx: int) : string
                {
                    return string(has_attr(target, attr)) + ":" + string(attr_count(target, attr)) + ":" + attr_get(target, attr, field, idx)
                }

                func main()
                {
                    print("const_route:" + string(has_attr("create_item", "Route"))
                        + "," + attr_get_string("create_item", "Route", "path")
                        + "," + string(attr_get_int("create_item", "Route", "verb"))
                        + "," + string(attr_get_int("create_item", "Route", "version"))
                        + "," + string(attr_get_bool("create_item", "Route", "auth")))

                    print("const_tags:" + string(attr_count("create_item", "Tag"))
                        + "," + attr_get("create_item", "Tag", "name", 0) + ":" + string(attr_get_int("create_item", "Tag", "weight", 0))
                        + "," + attr_get("create_item", "Tag", "name", 1) + ":" + string(attr_get_int("create_item", "Tag", "weight", 1)))

                    print("const_more:" + string(has_attr("create_item", "Marker"))
                        + "," + string(has_attr("User.id", "Tag"))
                        + "," + attr_get("User->get_id", "Tag", "name")
                        + "," + string(attr_get_int("g_ver", "Tag", "weight")))

                    let fn_name: string = "create_item"
                    let meth_name: string = "User->get_id"
                    print("dyn0:" + dyn_probe(fn_name, "Tag", "name", 0))
                    print("dyn1:" + dyn_probe(fn_name, "Tag", "name", 1))
                    print("dyn_meth:" + dyn_probe(meth_name, "Tag", "name", 0))
                    print("dyn_def:" + dyn_probe(fn_name, "Route", "version", 0))
                    print("dyn_miss:" + dyn_probe("nope", "Route", "path", 0))
                }
                """;

            RunResult run = BuildAndRun(scratch, "native_attrs", source);

            Assert.Equal(0, run.ExitCode);
            Assert.Equal(
                string.Join(
                    "\n",
                    "const_route:True,/items,1,1,True",
                    "const_tags:2,api:10,v2:20",
                    "const_more:True,True,method_tag,7",
                    "dyn0:True:2:api",
                    "dyn1:True:2:v2",
                    "dyn_meth:True:1:method_tag",
                    "dyn_def:True:1:1",
                    "dyn_miss:False:0:"),
                PackageBuildTests.Normalize(run.StandardOutput));
        }

        /// <summary>
        /// Verifies native <c>prolangc</c> rejects invalid custom attribute declarations and usages
        /// with exact compile-time diagnostics.
        /// </summary>
        [Fact]
        public void NativeCustomAttributes_ReportsTargetRepeatabilityAndSchemaErrors()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("prolangc_custom_attrs_bad");
            string badPath = Path.Combine(scratch.Path, "bad_attrs.prl");
            File.WriteAllText(
                badPath,
                """
                @[attribute_usage(targets = "func", repeatable = false)]
                attribute OnlyFunc(name: string, level: int = 1)

                attribute packed(x: int)

                @[OnlyFunc("a")]
                struct BadTarget
                {
                    x: int;
                }

                @[OnlyFunc("a")]
                @[OnlyFunc("b")]
                func dup_attr()
                {
                }

                @[OnlyFunc()]
                func missing_req()
                {
                }

                @[OnlyFunc(123)]
                func bad_type()
                {
                }

                @[OnlyFunc("ok", bogus = 1)]
                func bad_named()
                {
                }

                func main()
                {
                }
                """);

            string stdDir = Path.Combine(TestPaths.RepoRoot, "std");
            RunResult build = PackageBuildTests.Run(_fixture.Stage2Exe, ["build", badPath, "--target", "x86_64", "--std", stdDir]);
            Assert.False(build.Succeeded);
            string output = PackageBuildTests.Normalize(build.StandardOutput);
            Assert.Contains("Cannot declare custom attribute 'packed': name is reserved for a built-in compiler attribute.", output, StringComparison.Ordinal);
            Assert.Contains("Attribute '@[OnlyFunc]' is not valid on a struct.", output, StringComparison.Ordinal);
            Assert.Contains("Duplicate attribute '@[OnlyFunc]' is not allowed on the same declaration.", output, StringComparison.Ordinal);
            Assert.Contains("Invalid argument for attribute '@[OnlyFunc]': missing required argument 'name'.", output, StringComparison.Ordinal);
            Assert.Contains("Invalid argument for attribute '@[OnlyFunc]': parameter 'name' expects 'string', got 'int'.", output, StringComparison.Ordinal);
            Assert.Contains("Invalid argument for attribute '@[OnlyFunc]': unknown named argument 'bogus'.", output, StringComparison.Ordinal);
        }

        #endregion

        #region Private Methods

        private RunResult BuildAndRun(ScratchDirectory scratch, string name, string source)
        {
            string pkgDir = Path.Combine(scratch.Path, name);
            Directory.CreateDirectory(pkgDir);
            File.WriteAllText(
                Path.Combine(pkgDir, "prolang.json"),
                $$"""
                {
                  "name": "{{name}}",
                  "version": "0.1.0",
                  "entry": "main.prl"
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
