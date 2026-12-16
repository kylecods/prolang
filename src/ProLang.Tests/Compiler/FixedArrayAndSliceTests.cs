using System.Collections.Immutable;

using ProLang.CodeGen.ZeroPsp;
using ProLang.Compiler;
using ProLang.Intermediate;
using ProLang.Lsp.Handlers;
using ProLang.Parse;
using ProLang.Syntax;
using ProLang.Tests.Infrastructure;
using ProLang.Tests.Lsp.Infrastructure;
using ProLang.Text;

namespace ProLang.Tests.Compiler
{
    public sealed class FixedArrayAndSliceTests
    {

        #region Public Methods

        [Fact]
        public void C99Backend_EmitsFixedArraysRepeatAndSlices()
        {
            const string source = """
                func sum(xs: [int]) : int
                {
                    let total: int = 0
                    let i: int = 0
                    while (i < xs.len)
                    {
                        total = total + xs[i]
                        i = i + 1
                    }
                    return total
                }

                func main()
                {
                    let buf: [int; 4] = [5; 4]
                    let mid: [int] = buf[1..3]
                    let r: int = sum(mid)
                }
                """;

            ProLangCompilation compilation = CreateCompilation(source);
            Assert.Empty(compilation.GetDiagnostics());
            BoundProgram program = compilation.GetBoundProgram();

            using ScratchDirectory scratch = ScratchDirectory.Create("slice-c-backend");
            string cPath = Path.Combine(scratch.Path, "out.c");
            ImmutableArray<Diagnostic> emitDiagnostics = CEmitter.Emit(program, "slice_c", cPath);
            Assert.Empty(emitDiagnostics);

            string cSource = File.ReadAllText(cPath);
            Assert.Contains("prl_array_new_int32_t(4)", cSource, StringComparison.Ordinal);
            Assert.Contains("_prl_src.data + _prl_s, _prl_e - _prl_s", cSource, StringComparison.Ordinal);
            Assert.Contains("(xs).len", cSource, StringComparison.Ordinal);
        }

        [Fact]
        public void EmptyArrayLiteralWithoutTypeAnnotation_ReportsDiagnostic()
        {
            const string source = """
                func main()
                {
                    let empty = []
                }
                """;

            Diagnostic diagnostic = Assert.Single(BindDiagnostics(source));
            Assert.Equal("Cannot infer element type of empty array literal '[]'; specify an explicit type annotation.", diagnostic.Message);
        }

        [Fact]
        public void FixedArrayLengthMismatch_ReportsExactDiagnostics()
        {
            const string source = """
                func main()
                {
                    let a: [int; 3] = [1, 2]
                    let b: [int; 3] = [0; 4]
                }
                """;

            ImmutableArray<Diagnostic> diagnostics = BindDiagnostics(source);
            Assert.Equal(2, diagnostics.Length);
            Assert.Equal("Fixed array '[int; 3]' expects 3 element(s), but got 2.", diagnostics[0].Message);
            Assert.Equal("Fixed array '[int; 3]' expects 3 element(s), but got 4.", diagnostics[1].Message);
        }

        [Fact]
        public void FixedArrayValueCopySemantics_DoNotAliasOriginal()
        {
            const string source = """
                import "io"

                func mutate_copy(x: [int; 3]) : int
                {
                    x[0] = 999
                    return x[0]
                }

                func main()
                {
                    let a: [int; 3] = [10, 20, 30]
                    let b: [int; 3] = a
                    b[1] = 200
                    let from_fn: int = mutate_copy(a)
                    print(string(a[0]) + "," + string(a[1]) + "," + string(b[1]) + "," + string(from_fn))
                }
                """;

            RunResult run = CompileAndRun(source, "fixed_val_copy");
            Assert.True(run.Succeeded, run.Describe());
            Assert.Equal("10,20,200,999", run.StandardOutput.Trim());
        }

        [Fact]
        public void FixedArraysSlicesSubSlicesAndMutation_ExecuteCorrectly()
        {
            const string source = """
                import "io"

                struct Point
                {
                    x: int;
                    y: int;
                }

                struct Window
                {
                    view: [int];
                    label: string;
                }

                func sum_slice(s: [int]) : int
                {
                    let total: int = 0
                    let i: int = 0
                    while (i < s.len)
                    {
                        total = total + s[i]
                        i = i + 1
                    }
                    return total
                }

                func fill_slice(s: mut [int], val: int)
                {
                    let i: int = 0
                    while (i < s.length())
                    {
                        s[i] = val
                        i = i + 1
                    }
                }

                func bump_points(pts: mut [Point])
                {
                    let i: int = 0
                    while (i < pts.len)
                    {
                        pts[i].x = pts[i].x + 10
                        i = i + 1
                    }
                }

                func first<T>(xs: [T]) : T
                {
                    return xs[0]
                }

                func main()
                {
                    let buf: [int; 2 * 3] = [1; 6]
                    fill_slice(buf[1..4], 5)
                    let full_sum: int = sum_slice(buf)
                    let tail: [int] = buf[3..]
                    let head: [int] = buf[..2]
                    let nested: [int] = buf[1..5][1..3]
                    let win: Window = Window { view: buf[..], label: "all" }

                    let pts: [Point; 2] = [Point { x: 1, y: 2 }, Point { x: 3, y: 4 }]
                    bump_points(pts)

                    let legacy: array<int> = [100, 200, 300]
                    let legacy_view: [int] = legacy[1..]

                    let inferred = [7, 8, 9]

                    print("sum=" + full_sum)
                    print("tail=" + tail.len + ":" + sum_slice(tail))
                    print("head=" + head.len + ":" + sum_slice(head))
                    print("nested=" + nested.len + ":" + sum_slice(nested))
                    print("win=" + win.label + ":" + win.view.len)
                    print("pts=" + pts[0].x + "," + pts[1].x)
                    print("first=" + first<int>(inferred))
                    print("legacy=" + legacy_view.len + ":" + sum_slice(legacy_view))
                }
                """;

            RunResult run = CompileAndRun(source, "fixed_and_slices");
            Assert.True(run.Succeeded, run.Describe());

            string expected = string.Join(
                Environment.NewLine,
                [
                    "sum=18",
                    "tail=3:7",
                    "head=2:6",
                    "nested=2:10",
                    "win=all:6",
                    "pts=11,13",
                    "first=7",
                    "legacy=2:500",
                ]);

            Assert.Equal(expected, run.StandardOutput.Trim());
        }

        [Fact]
        public void InvalidFixedArrayLength_ReportsDiagnostic()
        {
            const string source = """
                func main()
                {
                    let bad: [int; -1] = [0; 0]
                }
                """;

            ImmutableArray<Diagnostic> diagnostics = BindDiagnostics(source);
            Assert.Contains(diagnostics, static d => d.Message == "Fixed array length must be a non-negative compile-time integer constant.");
        }

        [Fact]
        public void LspCompletionAndHover_SupportFixedArraysAndSlices()
        {
            LspTestHost host = new LspTestHost();
            host.Open("""
                func inspect(a: [int; 4], s: mut [int]) : int
                {
                    let n: int = s.|
                    return a.len
                }
                """);

            List<string> labels = CompletionHandler.Complete(host.Analysis, host.Cursor)
                .Select(static i => i.Label)
                .ToList();
            Assert.Equal(["len", "length"], labels);

            LspTestHost hoverHost = new LspTestHost();
            hoverHost.Open("""
                func ins|pect(a: [int; 4], s: mut [int]) : [uint8]
                {
                    let empty: [uint8] = []
                    return empty
                }
                """);

            ProLang.Lsp.Protocol.Hover? hover = NavigationHandlers.Hover(hoverHost.Analysis, hoverHost.Cursor);
            Assert.NotNull(hover);
            Assert.Equal("```prolang\nfunc inspect(a: [int; 4], s: mut [int]): [uint8]\n```", hover!.Contents.Value);
        }

        [Fact]
        public void MutatingReadOnlySliceOrStructFieldThroughReadOnlySlice_ReportsDiagnostics()
        {
            const string source = """
                struct Point
                {
                    x: int;
                    y: int;
                }

                func bad_writes(xs: [int], pts: [Point])
                {
                    xs[0] = 10
                    let sub: [int] = xs[0..1]
                    sub[0] = 20
                    pts[0].x = 30
                }

                func bad_coercion(xs: [int])
                {
                    let m: mut [int] = xs
                }

                func main()
                {
                }
                """;

            ImmutableArray<Diagnostic> diagnostics = BindDiagnostics(source);
            Assert.Equal(4, diagnostics.Length);
            Assert.Equal("Cannot assign to an element of read-only slice '[int]'; use 'mut [int]' for mutable access.", diagnostics[0].Message);
            Assert.Equal("Cannot assign to an element of read-only slice '[int]'; use 'mut [int]' for mutable access.", diagnostics[1].Message);
            Assert.Equal("Cannot assign to an element of read-only slice '[Point]'; use 'mut [Point]' for mutable access.", diagnostics[2].Message);
            Assert.Equal("Cannot convert type '[int]' to 'mut [int]'.", diagnostics[3].Message);
        }

        [Fact]
        public void OutOfBoundsSliceAccess_FailsAtRuntime()
        {
            const string source = """
                import "io"

                func main()
                {
                    let buf: [int; 3] = [1, 2, 3]
                    let s: [int] = buf[1..3]
                    print(string(s[5]))
                }
                """;

            RunResult run = CompileAndRun(source, "slice_oob_index");
            Assert.False(run.Succeeded);
            Assert.Contains("IndexOutOfRangeException", run.StandardError, StringComparison.Ordinal);
        }

        [Fact]
        public void OutOfBoundsSubSliceRange_FailsAtRuntime()
        {
            const string source = """
                import "io"

                func main()
                {
                    let buf: [int; 3] = [1, 2, 3]
                    let s: [int] = buf[2..5]
                    print(string(s.len))
                }
                """;

            RunResult run = CompileAndRun(source, "slice_oob_range");
            Assert.False(run.Succeeded);
            Assert.Contains("ArgumentOutOfRangeException", run.StandardError, StringComparison.Ordinal);
        }

        [Fact]
        public void SlicingNonSliceableType_ReportsDiagnostic()
        {
            const string source = """
                func main()
                {
                    let n: int = 42
                    let s = n[0..1]
                }
                """;

            Diagnostic diagnostic = Assert.Single(BindDiagnostics(source));
            Assert.Equal("Cannot slice expression of type 'int'; expected a fixed array '[T; N]', slice '[T]', or array.", diagnostic.Message);
        }

        [Fact]
        public void ValueStructCycleThroughFixedArray_IsRejected_WhileSliceFieldIsAllowed()
        {
            const string badSource = """
                struct RecursiveFixed
                {
                    items: [RecursiveFixed; 2];
                }

                func main()
                {
                }
                """;

            Diagnostic badDiag = Assert.Single(BindDiagnostics(badSource));
            Assert.Contains("RecursiveFixed", badDiag.Message, StringComparison.Ordinal);

            const string goodSource = """
                struct RecursiveSlice
                {
                    children: [RecursiveSlice];
                }

                func main()
                {
                }
                """;

            Assert.Empty(BindDiagnostics(goodSource));
        }

        [Fact]
        public void ZeroPspBackend_EmitsPrlSliceAndRepeat()
        {
            const string source = """
                func sum(xs: [int]) : int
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

                func main()
                {
                    let buf: [int; 4] = [3; 4]
                    let s: [int] = buf[1..3]
                    let r: int = sum(s)
                }
                """;

            ProLangCompilation compilation = CreateCompilation(source);
            Assert.Empty(compilation.GetDiagnostics());
            BoundProgram program = compilation.GetBoundProgram();

            using ScratchDirectory scratch = ScratchDirectory.Create("slice-zeropsp-emit");
            string csPath = Path.Combine(scratch.Path, "Program.g.cs");
            ImmutableArray<Diagnostic> emitDiagnostics = ZeroPspBackend.Emit(program, "SliceDemo", csPath);
            Assert.Empty(emitDiagnostics);

            string csSource = File.ReadAllText(csPath);
            Assert.Contains("PrlSlice<int>", csSource, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.Repeat<int>(3, 4)", csSource, StringComparison.Ordinal);
            Assert.Contains("PrlSlice<int>.FromArrayRange(", csSource, StringComparison.Ordinal);
            Assert.Contains("PrlSlice<int>.GetLength(", csSource, StringComparison.Ordinal);
        }

        #endregion

        #region Private Methods

        private static ImmutableArray<Diagnostic> BindDiagnostics(string source)
        {
            ProLangCompilation compilation = CreateCompilation(source);

            return compilation.GetDiagnostics();
        }

        private static RunResult CompileAndRun(string source, string name)
        {
            using ScratchDirectory scratch = ScratchDirectory.Create(name);
            CompileResult compiled = CompilerHarness.CompileSource(scratch.Path, source, name);
            Assert.True(compiled.Succeeded, compiled.DiagnosticText);

            return ProgramRunner.Run(compiled.AssemblyPath!);
        }

        private static ProLangCompilation CreateCompilation(string source)
        {
            SyntaxTree tree = SyntaxTree.Parse(SourceText.From(source, "slices.prl"));

            return ProLangCompilation.Create(tree);
        }

        #endregion

    }
}
