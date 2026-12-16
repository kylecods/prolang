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
    public sealed class CollectionsStdlibTests
    {

        #region Public Methods

        [Fact]
        public void ByteBuffer_LittleEndianWritePatchReadAlignAndBackends_ExecuteCorrectly()
        {
            const string source = """
                import "io"
                import "collections/bytebuf"

                func main()
                {
                    let buf: ByteBuffer = ByteBuffer->with_capacity(16)
                    buf->push_ascii("ELF")
                    buf->push_u8(0x7F)
                    buf->push_u16_le(0x1234)
                    buf->align_to(4)
                    let patchOffset: int = buf->len()
                    buf->push_u32_le(0)
                    buf->push_i32_le(-1)
                    let hi: uint64 = 0x11223344
                    let shift16: uint64 = 65536
                    let full64: uint64 = (hi * shift16 * shift16) + 0x55667788
                    buf->push_u64_le(full64)
                    buf->patch_u32_le(patchOffset, 0xDEADBEEF)
                    buf->patch_u16_le(4, 0xABCD)

                    let extra: [uint8; 3] = [10, 20, 30]
                    buf->push_bytes(extra)
                    buf->push_zeros(2)

                    let view: [uint8] = buf->as_slice()
                    print("len=" + string(buf->len()) + "," + string(view.len))
                    print("magic=" + string(buf->read_u8(0)) + "," + string(buf->read_u8(1)) + "," + string(buf->read_u8(2)) + "," + string(buf->read_u8(3)))
                    print("u16=" + string(buf->read_u16_le(4)))
                    print("u32=" + string(buf->read_u32_le(patchOffset)) + "," + string(buf->read_u32_le(patchOffset + 4)))
                    print("u64=" + string(buf->read_u32_le(patchOffset + 8)) + "," + string(buf->read_u32_le(patchOffset + 12)))
                    print("tail=" + string(view[view.len - 5]) + "," + string(view[view.len - 3]) + "," + string(view[view.len - 1]))
                }
                """;

            RunResult run = CompileAndRun(source, "bytebuf_test");
            Assert.True(run.Succeeded, run.Describe());

            string expected = string.Join(Environment.NewLine,
                "len=29,29",
                "magic=69,76,70,127",
                $"u16={0xABCDU}",
                $"u32={0xDEADBEEFU},{0xFFFFFFFFU}",
                $"u64={0x55667788U},{0x11223344U}",
                "tail=10,30,0");

            Assert.Equal(expected, run.StandardOutput.Trim());

            // Also verify ByteBuffer emits cleanly on C99 and ZeroPsp backends.
            ProLangCompilation compilation = CreateCompilation(source);
            Assert.Empty(compilation.GetDiagnostics());
            BoundProgram bound = compilation.GetBoundProgram();

            string tempC = Path.Combine(Path.GetTempPath(), $"prolang_m5_bb_{Guid.NewGuid():N}.c");
            string tempPsp = Path.Combine(Path.GetTempPath(), $"prolang_m5_bb_{Guid.NewGuid():N}.cs");
            try
            {
                CEmitter.Emit(bound, "m5_bytebuf", tempC);
                string cText = File.ReadAllText(tempC);
                Assert.Contains("ByteBuffer__push_u32_le", cText, StringComparison.Ordinal);

                ImmutableArray<Diagnostic> pspDiags = ZeroPspBackend.Emit(bound, "m5_bytebuf_psp", tempPsp);
                Assert.Empty(pspDiags);
                string pspText = File.ReadAllText(tempPsp);
                Assert.Contains("PrlSlice<byte>.FromArray", pspText, StringComparison.Ordinal);
            }
            finally
            {
                if (File.Exists(tempC))
                {
                    File.Delete(tempC);
                }

                if (File.Exists(tempPsp))
                {
                    File.Delete(tempPsp);
                }
            }
        }

        [Fact]
        public void Deque_InterleavedFrontBackWrapAroundAndGrowth_ExecutesCorrectly()
        {
            const string source = """
                import "io"
                import "collections/deque"

                func main()
                {
                    let dq: Deque<int> = Deque<int>->new()
                    for (let i = 1 to 6)
                    {
                        dq->push_back(i * 10)
                    }
                    let f1: int = dq->pop_front()
                    let f2: int = dq->pop_front()
                    dq->push_front(5)
                    dq->push_front(1)
                    // Force wrap-around and growth past initial capacity 8
                    for (let i = 7 to 14)
                    {
                        dq->push_back(i * 10)
                    }
                    let backPop: int = dq->pop_back()
                    dq->set(0, 99)
                    print("popped=" + string(f1) + "," + string(f2) + "," + string(backPop))
                    print("meta=" + string(dq->len()) + "," + string(dq->peek_front()) + "," + string(dq->peek_back()) + "," + string(dq->get(2)))
                    dq->clear()
                    print("cleared=" + string(dq->is_empty()) + "," + string(dq->len()))
                }
                """;

            RunResult run = CompileAndRun(source, "deque_test");
            Assert.True(run.Succeeded, run.Describe());

            string expected = string.Join(Environment.NewLine,
                "popped=10,20,140",
                "meta=13,99,130,30",
                "cleared=True,0");

            Assert.Equal(expected, run.StandardOutput.Trim());
        }

        [Fact]
        public void HashMapAndHashSet_RehashTombstonesAndCustomStructKeys_ExecuteCorrectly()
        {
            const string source = """
                import "io"
                import "collections"

                struct SymKey
                {
                    scope: int;
                    name: string;
                }

                imp SymKey
                {
                    func hash(self: SymKey) : int
                    {
                        return prolang_hash(self.scope) * 31 + prolang_hash(self.name)
                    }

                    func equals(self: SymKey, other: SymKey) : bool
                    {
                        return self.scope == other.scope && self.name == other.name
                    }
                }

                func main()
                {
                    let map: HashMap<string, int> = HashMap<string, int>->new()
                    let i: int = 0
                    while (i < 40)
                    {
                        let k: string = "k" + string(i)
                        map->set(k, i * 10)
                        i = i + 1
                    }
                    let insertedDup: bool = map->set("k5", 555)
                    let removedOk: bool = map->remove("k10")
                    let removedMiss: bool = map->remove("k999")
                    // Exercise tombstone reuse and compaction
                    i = 0
                    while (i < 20)
                    {
                        map->remove("k" + string(i))
                        i = i + 1
                    }
                    let reinserted: bool = map->set("k10", 1010)
                    print("strmap=" + string(map->len()) + "," + string(insertedDup) + "," + string(removedOk) + "," + string(removedMiss) + "," + string(reinserted))
                    print("lookup=" + string(map->get_or("k10", -1)) + "," + string(map->get_or("k5", -1)) + "," + string(map->get_or("k35", -1)) + "," + string(map->contains("k25")))
                    let keyList: List<string> = map->keys()
                    let valList: List<int> = map->values()
                    print("kvlen=" + string(keyList->len()) + "," + string(valList->len()))

                    let symMap: HashMap<SymKey, int> = HashMap<SymKey, int>->new()
                    let s1: SymKey = SymKey { scope: 1, name: "x" }
                    let s2: SymKey = SymKey { scope: 2, name: "x" }
                    symMap->set(s1, 100)
                    symMap->set(s2, 200)
                    let s1Probe: SymKey = SymKey { scope: 1, name: "x" }
                    print("sym=" + string(symMap->get_or(s1Probe, -1)) + "," + string(symMap->get_or(s2, -1)))

                    let set: HashSet<string> = HashSet<string>->new()
                    let a1: bool = set->add("mips")
                    let a2: bool = set->add("allegrex")
                    let a3: bool = set->add("mips")
                    let rm: bool = set->remove("mips")
                    let setList: List<string> = set->to_list()
                    print("set=" + string(a1) + "," + string(a2) + "," + string(a3) + "," + string(rm) + "," + string(set->len()) + "," + string(set->contains("allegrex")) + "," + string(setList->len()))
                }
                """;

            RunResult run = CompileAndRun(source, "hashmap_hashset_test");
            Assert.True(run.Succeeded, run.Describe());

            string expected = string.Join(Environment.NewLine,
                "strmap=21,False,True,False,True",
                "lookup=1010,-1,350,True",
                "kvlen=21,21",
                "sym=100,200",
                "set=True,True,False,True,1,True,1");

            Assert.Equal(expected, run.StandardOutput.Trim());
        }

        [Fact]
        public void ListStackAndSliceHelpers_MutateInPlaceAndExposeZeroCopySlices()
        {
            const string source = """
                import "io"
                import "collections"

                func main()
                {
                    let xs: List<int> = List<int>->new()
                    let seed: [int; 4] = [10, 20, 30, 40]
                    xs->extend_slice(seed)
                    xs->push(50)
                    let popped: int = xs->pop()
                    let swapped: int = xs->swap_remove(1)
                    let view: mut [int] = xs->as_mut_slice()
                    slice_reverse(view)
                    let cloned: mut [int] = slice_clone(xs->as_slice())
                    let eq: bool = slice_equal(xs->as_slice(), cloned)
                    slice_fill(cloned, 7)
                    let copied: int = slice_copy(cloned[0..2], seed[0..2])
                    print("list=" + string(popped) + "," + string(swapped) + "," + string(xs->len()) + "," + string(xs->get(0)) + "," + string(xs->get(1)) + "," + string(xs->get(2)))
                    print("slice=" + string(eq) + "," + string(copied) + "," + string(cloned[0]) + "," + string(cloned[2]) + "," + string(slice_index_of(xs->as_slice(), 30)) + "," + string(xs->contains(40)))

                    let st: Stack<string> = Stack<string>->new()
                    st->push("a")
                    st->push("b")
                    st->push("c")
                    let top: string = st->peek()
                    let p1: string = st->pop()
                    let p2: string = st->pop()
                    print("stack=" + top + "," + p1 + "," + p2 + "," + string(st->len()) + "," + st->as_slice()[0])
                }
                """;

            RunResult run = CompileAndRun(source, "list_stack_slice_test");
            Assert.True(run.Succeeded, run.Describe());

            string expected = string.Join(Environment.NewLine,
                "list=50,20,3,30,40,10",
                "slice=True,2,10,7,0,True",
                "stack=c,c,b,1,a");

            Assert.Equal(expected, run.StandardOutput.Trim());
        }

        [Fact]
        public void SliceAllocAndSliceMainArgs_ExecuteWithRealCommandLineArguments()
        {
            const string source = """
                import "io"

                func main(args: [string])
                {
                    let buf: mut [int] = slice_alloc(3)
                    buf[0] = 10
                    buf[1] = 20
                    buf[2] = 30
                    let explicit: mut [int] = slice_alloc<int>(2)
                    explicit[0] = buf[1] + buf[2]
                    print("args=" + string(args.len) + ":" + args[0] + "," + args[1] + "," + args[2])
                    print("alloc=" + string(buf.len) + "," + string(explicit[0]))
                }
                """;

            RunResult run = CompileAndRun(source, "slice_main_args", ["alpha", "beta", "gamma"]);
            Assert.True(run.Succeeded, run.Describe());

            string expected = string.Join(Environment.NewLine,
                "args=3:alpha,beta,gamma",
                "alloc=3,50");

            Assert.Equal(expected, run.StandardOutput.Trim());
        }

        #endregion

        #region Private Methods

        private static RunResult CompileAndRun(string source, string name, string[]? arguments = null)
        {
            using ScratchDirectory scratch = ScratchDirectory.Create(name);
            CompileResult compiled = CompilerHarness.CompileSource(scratch.Path, source, name);
            Assert.True(compiled.Succeeded, compiled.DiagnosticText);

            return ProgramRunner.Run(compiled.AssemblyPath!, arguments: arguments);
        }

        private static ProLangCompilation CreateCompilation(string source)
        {
            SyntaxTree tree = SyntaxTree.Parse(SourceText.From(source, "collections_test.prl"));

            return ProLangCompilation.Create(tree);
        }

        #endregion

    }
}
