using System.Collections.Immutable;

using ProLang.CodeGen.ZeroPsp;
using ProLang.Compiler;
using ProLang.Intermediate;
using ProLang.Parse;
using ProLang.Syntax;
using ProLang.Tests.Infrastructure;
using ProLang.Text;

namespace ProLang.Tests.Compiler
{
    public sealed class GenericsUpgradesTests
    {

        #region Public Methods

        [Fact]
        public void CallSiteTypeInference_InfersThroughStructsSlicesFixedArraysAndFunctionTypes()
        {
            const string source = """
                import "io"

                struct Box<T>
                {
                    value: T;
                }

                func id<T>(x: T) : T
                {
                    return x
                }

                func first<T>(xs: [T]) : T
                {
                    return xs[0]
                }

                func unbox<T>(b: Box<T>) : T
                {
                    return b.value
                }

                func apply<T, U>(value: T, f: func(T) : U) : U
                {
                    return f(value)
                }

                func to_label(n: int) : string
                {
                    return "n=" + string(n)
                }

                func main()
                {
                    let a: int = id(42)
                    let nums: [int; 3] = [7, 8, 9]
                    let f: int = first(nums)
                    let b: Box<string> = Box<string> { value: "ok" }
                    let u: string = unbox(b)
                    let mapped: string = apply(a + f, to_label)
                    print(string(a) + "," + string(f) + "," + u + "," + mapped)
                }
                """;

            RunResult run = CompileAndRun(source, "generic_inference");
            Assert.True(run.Succeeded, run.Describe());
            Assert.Equal("42,7,ok,n=49", run.StandardOutput.Trim());
        }

        [Fact]
        public void GenericClassAndGenericImp_WithSelfRecursionAndMethodTypeParams_ExecuteCorrectly()
        {
            const string source = """
                import "io"

                class Node<T>
                {
                    value: T;
                    next: Node<T>;
                }

                imp<T> Node<T>
                {
                    func single(v: T) : Node<T>
                    {
                        return Node<T> { value: v, next: null }
                    }

                    func prepend(self: Node<T>, v: T) : Node<T>
                    {
                        return Node<T> { value: v, next: self }
                    }

                    func set_value(self: Node<T>, v: T)
                    {
                        self.value = v
                    }

                    func count(self: Node<T>) : int
                    {
                        if (self.next == null)
                        {
                            return 1
                        }
                        return 1 + self.next->count()
                    }

                    func map_head<U>(self: Node<T>, f: func(T) : U) : U
                    {
                        return f(self.value)
                    }
                }

                func double_it(x: int) : int
                {
                    return x * 2
                }

                func main()
                {
                    let tail: Node<int> = Node<int>->single(10)
                    let head: Node<int> = tail->prepend(20)->prepend(30)
                    tail->set_value(99)
                    let inferred_head: Node<string> = Node->single("alpha")
                    let doubled: int = head->map_head(double_it)
                    print("count=" + head->count())
                    print("head=" + head.value + ",tail=" + tail.value)
                    print("mapped=" + doubled)
                    print("str=" + inferred_head.value)
                }
                """;

            RunResult run = CompileAndRun(source, "generic_class_imp");
            Assert.True(run.Succeeded, run.Describe());

            string expected = string.Join(
                Environment.NewLine,
                [
                    "count=3",
                    "head=30,tail=99",
                    "mapped=60",
                    "str=alpha",
                ]);

            Assert.Equal(expected, run.StandardOutput.Trim());
        }

        [Fact]
        public void GenericImpArityMismatch_ReportsExactDiagnostics()
        {
            const string source = """
                struct Pair<A, B>
                {
                    a: A;
                    b: B;
                }

                imp Pair<A>
                {
                    func dummy() : int { return 0 }
                }

                struct Plain
                {
                    x: int;
                }

                imp Plain<T>
                {
                    func dummy() : int { return 0 }
                }

                func main()
                {
                }
                """;

            ImmutableArray<Diagnostic> diagnostics = BindDiagnostics(source);
            Assert.Equal(2, diagnostics.Length);
            Assert.Equal("'imp' block for generic type 'Pair' must declare 2 type parameter(s), got 1.", diagnostics[0].Message);
            Assert.Equal("Non-generic type 'Plain' cannot have type parameters in an 'imp' block.", diagnostics[1].Message);
        }

        [Fact]
        public void MissingHashAndEqualsHooks_ReportExactDiagnostics()
        {
            const string source = """
                struct Opaque
                {
                    x: int;
                }

                func main()
                {
                    let a: Opaque = Opaque { x: 1 }
                    let b: Opaque = Opaque { x: 1 }
                    let h: int = prolang_hash(a)
                    let eq: bool = prolang_equals(a, b)
                    let s: [int] = [1, 2]
                    let bad: int = prolang_hash(s)
                }
                """;

            ImmutableArray<Diagnostic> diagnostics = BindDiagnostics(source);
            Assert.Equal(3, diagnostics.Length);
            Assert.Equal("Type 'Opaque' does not implement 'func hash(self: Opaque) : int' required by 'prolang_hash'.", diagnostics[0].Message);
            Assert.Equal("Type 'Opaque' does not implement 'func equals(self: Opaque, other: Opaque) : bool' required by 'prolang_equals'.", diagnostics[1].Message);
            Assert.Equal("Type '[int]' is not supported by 'prolang_hash'.", diagnostics[2].Message);
        }

        [Fact]
        public void ProLangHashAndEquals_WorkForPrimitivesStringsAndStructuralUserTypesInGenerics()
        {
            const string source = """
                import "io"

                struct Point
                {
                    x: int;
                    y: int;
                }

                imp Point
                {
                    func hash(self: Point) : int
                    {
                        return prolang_hash(self.x) * 31 + prolang_hash(self.y)
                    }

                    func equals(self: Point, other: Point) : bool
                    {
                        return self.x == other.x && self.y == other.y
                    }
                }

                struct Pair<T>
                {
                    first: T;
                    second: T;
                }

                imp Pair<T>
                {
                    func hash(self: Pair<T>) : int
                    {
                        return prolang_hash<T>(self.first) * 17 + prolang_hash<T>(self.second)
                    }

                    func equals(self: Pair<T>, other: Pair<T>) : bool
                    {
                        return prolang_equals<T>(self.first, other.first) && prolang_equals<T>(self.second, other.second)
                    }
                }

                class SingleEntry<K, V>
                {
                    key: K;
                    val: V;
                }

                imp SingleEntry<K, V>
                {
                    func new(k: K, v: V) : SingleEntry<K, V>
                    {
                        return SingleEntry<K, V> { key: k, val: v }
                    }

                    func key_hash(self: SingleEntry<K, V>) : int
                    {
                        return prolang_hash<K>(self.key)
                    }

                    func matches(self: SingleEntry<K, V>, probe: K) : bool
                    {
                        return prolang_equals<K>(self.key, probe)
                    }
                }

                func main()
                {
                    let eInt: SingleEntry<int, string> = SingleEntry<int, string>->new(42, "answer")
                    let eStr: SingleEntry<string, int> = SingleEntry<string, int>->new("prolang", 1)
                    let ePt: SingleEntry<Point, int> = SingleEntry<Point, int>->new(Point { x: 3, y: 4 }, 9)
                    let p1: Pair<int> = Pair<int> { first: 5, second: 6 }
                    let p2: Pair<int> = Pair<int> { first: 5, second: 6 }
                    let p3: Pair<int> = Pair<int> { first: 5, second: 7 }

                    print("int_hash=" + eInt->key_hash() + ",eq=" + eInt->matches(42) + ",neq=" + eInt->matches(99))
                    print("str_hash=" + eStr->key_hash() + ",eq=" + eStr->matches("prolang"))
                    print("pt_eq=" + ePt->matches(Point { x: 3, y: 4 }) + ",neq=" + ePt->matches(Point { x: 3, y: 5 }))
                    print("pair_eq=" + prolang_equals(p1, p2) + ",neq=" + prolang_equals(p1, p3) + ",same_hash=" + (prolang_hash(p1) == prolang_hash(p2)))
                }
                """;

            RunResult run = CompileAndRun(source, "prolang_hash_equals");
            Assert.True(run.Succeeded, run.Describe());

            string expected = string.Join(
                Environment.NewLine,
                [
                    $"int_hash={ExpectedHashInt(42)},eq=True,neq=False",
                    $"str_hash={ExpectedHashString("prolang")},eq=True",
                    "pt_eq=True,neq=False",
                    "pair_eq=True,neq=False,same_hash=True",
                ]);

            Assert.Equal(expected, run.StandardOutput.Trim());
        }

        [Fact]
        public void ProLangHash_EmitsCleanlyInC99AndZeroPsp()
        {
            const string source = """
                func main()
                {
                    let h1: int = prolang_hash(42)
                    let h2: int = prolang_hash("mips")
                    let eq: bool = prolang_equals("mips", "mips")
                }
                """;

            ProLangCompilation compilation = CreateCompilation(source);
            Assert.Empty(compilation.GetDiagnostics());
            BoundProgram program = compilation.GetBoundProgram();

            using ScratchDirectory scratch = ScratchDirectory.Create("hash-backends");
            string cPath = Path.Combine(scratch.Path, "hash.c");
            Assert.Empty(CEmitter.Emit(program, "hash_c", cPath));
            string cSource = File.ReadAllText(cPath);
            Assert.Contains("0x85EBCA6Bu", cSource, StringComparison.Ordinal);
            Assert.Contains("2166136261u", cSource, StringComparison.Ordinal);

            string pspPath = Path.Combine(scratch.Path, "hash.cs");
            Assert.Empty(ZeroPspBackend.Emit(program, "HashDemo", pspPath));
            string pspSource = File.ReadAllText(pspPath);
            Assert.Contains("ProLangZeroPspRuntime.HashInt(42)", pspSource, StringComparison.Ordinal);
            Assert.Contains("ProLangZeroPspRuntime.HashString(\"mips\")", pspSource, StringComparison.Ordinal);
        }

        [Fact]
        public void UninferrableTypeArgument_ReportsExactDiagnostic()
        {
            const string source = """
                func phantom<T>() : int
                {
                    return 0
                }

                func main()
                {
                    let x: int = phantom()
                }
                """;

            Diagnostic diagnostic = Assert.Single(BindDiagnostics(source));
            Assert.Equal("Could not infer type argument 'T' for 'phantom'; specify it explicitly.", diagnostic.Message);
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
            SyntaxTree tree = SyntaxTree.Parse(SourceText.From(source, "generics.prl"));

            return ProLangCompilation.Create(tree);
        }

        private static int ExpectedHashInt(int value)
        {
            uint x = unchecked((uint)value);
            x ^= x >> 16;
            x = unchecked(x * 0x85EBCA6BU);
            x ^= x >> 13;
            x = unchecked(x * 0xC2B2AE35U);
            x ^= x >> 16;

            return unchecked((int)x);
        }

        private static int ExpectedHashString(string value)
        {
            uint hash = 2166136261U;
            foreach (char c in value)
            {
                hash ^= c;
                hash = unchecked(hash * 16777619U);
            }

            return unchecked((int)hash);
        }

        #endregion

    }
}
