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
    public sealed class FfiPointersAndAllegrexTests
    {

        #region Public Methods

        [Fact]
        public void AllegrexIntrinsics_AllFourteenInstructions_ProduceBitExactResults()
        {
            const string source = """
                import "io"

                func main()
                {
                    let word: uint32 = 0x12345678
                    let extLo: uint32 = allegrex_ext(word, 0, 8)
                    let extMid: uint32 = allegrex_ext(word, 8, 16)
                    let extZero: uint32 = allegrex_ext(word, 4, 0)
                    let extAll: uint32 = allegrex_ext(word, 0, 32)
                    print("ext:" + string(extLo) + "," + string(extMid) + "," + string(extZero) + "," + string(extAll))

                    let inserted: uint32 = allegrex_ins(0x12345678, 0xAB, 8, 8)
                    let insZero: uint32 = allegrex_ins(0x12345678, 0xFF, 0, 0)
                    print("ins:" + string(inserted) + "," + string(insZero))

                    let rot4: uint32 = allegrex_rotr(0x12345678, 4)
                    let rot0: uint32 = allegrex_rotr(0x12345678, 0)
                    print("rotr:" + string(rot4) + "," + string(rot0))

                    let rev1: uint32 = allegrex_bitrev(0x80000001)
                    let rev2: uint32 = allegrex_bitrev(0x12345678)
                    print("bitrev:" + string(rev1) + "," + string(rev2))

                    print("seb:" + string(allegrex_seb(0xFF)) + "," + string(allegrex_seb(0x7F)) + "," + string(allegrex_seb(0x180)))
                    print("seh:" + string(allegrex_seh(0xFFFF)) + "," + string(allegrex_seh(0x7FFF)) + "," + string(allegrex_seh(0x18000)))

                    print("wsb:" + string(allegrex_wsbh(0x12345678)) + "," + string(allegrex_wsbw(0x12345678)))
                    print("minmax:" + string(allegrex_min(-10, 5)) + "," + string(allegrex_max(-10, 5)))
                    print("clzclo:" + string(allegrex_clz(0)) + "," + string(allegrex_clz(0x00010000)) + "," + string(allegrex_clo(0xFFFFFFFF)) + "," + string(allegrex_clo(0xFFFF0000)))

                    let accBase: int64 = 1000000000
                    let acc: int64 = accBase * 10
                    let afterAdd: int64 = allegrex_madd(acc, 100000, 20000)
                    let afterSub: int64 = allegrex_msub(afterAdd, 50000, 10000)
                    print("maddsub:" + string(afterAdd) + "," + string(afterSub))
                }
                """;

            RunResult run = CompileAndRun(source, "allegrex_intrinsics");
            Assert.True(run.Succeeded, run.Describe());

            string expected = string.Join(Environment.NewLine,
                "ext:120,13398,0,305419896",
                $"ins:{0x1234AB78U},{0x12345678U}",
                $"rotr:{0x81234567U},{0x12345678U}",
                $"bitrev:{0x80000001U},{0x1E6A2C48U}",
                "seb:-1,127,-128",
                "seh:-1,32767,-32768",
                $"wsb:{0x34127856U},{0x78563412U}",
                "minmax:-10,5",
                "clzclo:32,15,32,16",
                "maddsub:12000000000,11500000000");

            Assert.Equal(expected, run.StandardOutput.Trim());
        }

        [Fact]
        public void C99AndZeroPspBackends_EmitExternPointersAllegrexAndAsm()
        {
            const string source = """
                @[extern(lib = "c", symbol = "abs", abi = "c")]
                extern func c_abs(x: int) : int

                @[psp_import(module = "sceDisplay", nid = 0x984C27E7)]
                extern func sceDisplayWaitVblankStart() : int

                func demo(p: *mut int) : uint32
                {
                    p.* = p.* + 1
                    asm { "sync", "nop" }
                    return allegrex_ext(0x12345678, 8, 8)
                }

                func main()
                {
                    let x: int = 10
                    let v: uint32 = demo(&mut x)
                }
                """;

            BoundProgram program = BindProgram(source, out ImmutableArray<Diagnostic> diagnostics);
            Assert.Empty(diagnostics);

            string tempC = Path.Combine(Path.GetTempPath(), $"prolang_m4_{Guid.NewGuid():N}.c");
            try
            {
                CEmitter.Emit(program, "m4_c_test", tempC);
                string cText = File.ReadAllText(tempC);
                Assert.Contains("extern int32_t abs(int32_t x);", cText, StringComparison.Ordinal);
                Assert.Contains("static inline int32_t c_abs(int32_t x)", cText, StringComparison.Ordinal);
                Assert.Contains("/* @[psp_import(module = \"sceDisplay\", nid = 0x984C27E7)] */", cText, StringComparison.Ordinal);
                Assert.Contains("int32_t* p", cText, StringComparison.Ordinal);
                Assert.Contains("__asm__ volatile(\"sync\\n\\tnop\");", cText, StringComparison.Ordinal);
            }
            finally
            {
                if (File.Exists(tempC))
                {
                    File.Delete(tempC);
                }
            }

            // Inline asm reports an explicit diagnostic on .NET MSIL and ZeroPsp backends.
            string tempDll = Path.Combine(Path.GetTempPath(), $"prolang_m4_{Guid.NewGuid():N}.dll");
            string tempPspCs = Path.Combine(Path.GetTempPath(), $"prolang_m4_psp_{Guid.NewGuid():N}.cs");
            try
            {
                ProLangCompilation compilation = CreateCompilation(source);
                ImmutableArray<Diagnostic> ilDiags = compilation.Emit("m4_asm_il", Array.Empty<string>(), tempDll);
                Assert.Single(ilDiags);
                Assert.Equal("Inline 'asm' statements are not supported on the .NET MSIL backend.", ilDiags[0].Message);

                ImmutableArray<Diagnostic> pspDiags = ZeroPspBackend.Emit(program, "m4_asm_psp", tempPspCs);
                Assert.Single(pspDiags);
                Assert.Equal("Inline 'asm' statements are not supported on the ZeroPsp backend.", pspDiags[0].Message);
            }
            finally
            {
                if (File.Exists(tempDll))
                {
                    File.Delete(tempDll);
                }

                if (File.Exists(tempPspCs))
                {
                    File.Delete(tempPspCs);
                }
            }
        }

        [Fact]
        public void ExternDiagnostics_RejectMissingAttributeAndGenericExtern()
        {
            const string missingAttr = """
                extern func raw_call(x: int) : int

                func main()
                {
                }
                """;

            ImmutableArray<Diagnostic> missingDiags = GetDiagnostics(missingAttr);
            Assert.Single(missingDiags);
            Assert.Equal("Extern function 'raw_call' must carry either '@[extern(...)]' or '@[psp_import(...)]'.", missingDiags[0].Message);

            const string genericExtern = """
                @[extern(lib = "c", symbol = "id")]
                extern func generic_ext<T>(x: T) : T

                func main()
                {
                }
                """;

            ImmutableArray<Diagnostic> genericDiags = GetDiagnostics(genericExtern);
            Assert.Single(genericDiags);
            Assert.Equal("Extern function 'generic_ext' cannot declare generic type parameters.", genericDiags[0].Message);
        }

        [Fact]
        public void ExternPInvoke_RealNativeLibraryCall_ExecutesOnDotNet()
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }

            const string source = """
                import "io"

                @[extern(lib = "ucrtbase", symbol = "abs", abi = "c")]
                extern func c_abs(x: int) : int

                @[extern(lib = "kernel32", symbol = "GetCurrentProcessId", abi = "stdcall")]
                extern func win_get_pid() : uint32

                func main()
                {
                    let a: int = c_abs(-42)
                    let b: int = c_abs(17)
                    let pidOk: bool = win_get_pid() > 0
                    print(string(a) + "," + string(b) + "," + string(pidOk))
                }
                """;

            RunResult run = CompileAndRun(source, "extern_pinvoke");
            Assert.True(run.Succeeded, run.Describe());
            Assert.Equal("42,17,True", run.StandardOutput.Trim());
        }

        [Fact]
        public void PspImportExtern_CompilesOnDotNetAndThrowsWhenInvoked()
        {
            const string source = """
                import "io"

                @[psp_import(module = "sceDisplay", nid = 0x984C27E7)]
                extern func sceDisplayWaitVblankStart() : int

                func main()
                {
                    let r: int = sceDisplayWaitVblankStart()
                    print(r)
                }
                """;

            RunResult run = CompileAndRun(source, "psp_import_stub");
            Assert.False(run.Succeeded);
            Assert.Contains("PlatformNotSupportedException", run.StandardError, StringComparison.Ordinal);
            Assert.Contains("sceDisplayWaitVblankStart", run.StandardError, StringComparison.Ordinal);
        }

        [Fact]
        public void RawPointers_AddressOfDerefArithmeticIndexingStructsCastsAndGenerics_ExecuteCorrectly()
        {
            const string source = """
                import "io"

                struct Vec2
                {
                    x: int;
                    y: int;
                }

                func load_generic<T>(p: *T) : T
                {
                    return p.*
                }

                func store_generic<T>(p: *mut T, value: T)
                {
                    p.* = value
                }

                func main()
                {
                    let a: int = 10
                    let pa: *mut int = &mut a
                    let ca: *int = pa
                    pa.* = 25
                    let fromPrefix: int = *ca
                    let fromGeneric: int = load_generic(ca)
                    store_generic(pa, 99)
                    print("scalar:" + string(fromPrefix) + "," + string(fromGeneric) + "," + string(a))

                    let nums: [int; 4] = [10, 20, 30, 40]
                    let basePtr: *mut int = &mut nums[0]
                    let p2: *mut int = basePtr + 2
                    p2.* = 300
                    let pBack: *mut int = p2 - 1
                    pBack.* = 200
                    basePtr[3] = 400
                    let walker: *mut int = basePtr
                    walker += 1
                    let walkedVal: int = walker.*
                    print("arr:" + string(basePtr[0]) + "," + string(walkedVal) + "," + string(nums[2]) + "," + string(nums[3]))

                    let pt: Vec2 = Vec2 { x: 3, y: 4 }
                    let ppt: *mut Vec2 = &mut pt
                    ppt.*.x = 30
                    let py: *mut int = &mut ppt.*.y
                    py.* = 40
                    print("struct:" + string(pt.x) + "," + string(pt.y))

                    let nullPtr: *int = null
                    let isNull: bool = nullPtr == null
                    let nonNull: bool = ca != null
                    let sameAddr: bool = pa == ca
                    let addrInt: uint64 = pa as uint64
                    let roundTrip: *int = addrInt as *int
                    let rtVal: int = roundTrip.*
                    print("meta:" + string(isNull) + "," + string(nonNull) + "," + string(sameAddr) + "," + string(rtVal))
                }
                """;

            RunResult run = CompileAndRun(source, "raw_pointers");
            Assert.True(run.Succeeded, run.Describe());

            string expected = string.Join(Environment.NewLine,
                "scalar:25,25,99",
                "arr:10,200,300,400",
                "struct:30,40",
                "meta:True,True,True,99");

            Assert.Equal(expected, run.StandardOutput.Trim());
        }

        [Fact]
        public void RawPointerDiagnostics_RejectReadOnlyWritesNonPointerDerefAndUnaddressableExpr()
        {
            const string readOnlyDerefWrite = """
                func write_ro(p: *int)
                {
                    p.* = 5
                }

                func main()
                {
                }
                """;

            ImmutableArray<Diagnostic> roDeref = GetDiagnostics(readOnlyDerefWrite);
            Assert.Single(roDeref);
            Assert.Equal("Cannot write through read-only pointer '*int'; use '*mut int' for mutable access.", roDeref[0].Message);

            const string readOnlyIndexWrite = """
                func write_ro_idx(p: *int)
                {
                    p[0] = 5
                }

                func main()
                {
                }
                """;

            ImmutableArray<Diagnostic> roIdx = GetDiagnostics(readOnlyIndexWrite);
            Assert.Single(roIdx);
            Assert.Equal("Cannot write through read-only pointer '*int'; use '*mut int' for mutable access.", roIdx[0].Message);

            const string readOnlyFieldWrite = """
                struct Pair { a: int; b: int; }

                func write_ro_field(p: *Pair)
                {
                    p.*.a = 1
                }

                func main()
                {
                }
                """;

            ImmutableArray<Diagnostic> roField = GetDiagnostics(readOnlyFieldWrite);
            Assert.Single(roField);
            Assert.Equal("Cannot write through read-only pointer '*Pair'; use '*mut Pair' for mutable access.", roField[0].Message);

            const string derefNonPtr = """
                func main()
                {
                    let x: int = 5
                    let y: int = *x
                }
                """;

            ImmutableArray<Diagnostic> badDeref = GetDiagnostics(derefNonPtr);
            Assert.Single(badDeref);
            Assert.Equal("Cannot dereference value of type 'int'; expected a raw pointer '*T' or '*mut T'.", badDeref[0].Message);

            const string addrOfLiteral = """
                func main()
                {
                    let p: *int = &42
                }
                """;

            ImmutableArray<Diagnostic> badAddr = GetDiagnostics(addrOfLiteral);
            Assert.Single(badAddr);
            Assert.Equal("Cannot take the address of this expression; expected a variable, field, or array/slice/pointer element.", badAddr[0].Message);
        }

        [Fact]
        public void ZeroPspBackend_EmitsPointersExternAndAllegrexCleanly()
        {
            const string source = """
                @[psp_import(module = "sceDisplay", nid = 0x984C27E7)]
                extern func sceDisplayWaitVblankStart() : int

                func transform(p: *mut uint32) : uint32
                {
                    let v: uint32 = p.*
                    let hi: uint32 = allegrex_ext(v, 16, 16)
                    let swapped: uint32 = allegrex_wsbw(v)
                    p.* = allegrex_ins(swapped, hi, 0, 16)
                    return p.*
                }

                func main()
                {
                    let w: uint32 = 0x12345678
                    let r: uint32 = transform(&mut w)
                }
                """;

            BoundProgram program = BindProgram(source, out ImmutableArray<Diagnostic> diagnostics);
            Assert.Empty(diagnostics);

            string tempCs = Path.Combine(Path.GetTempPath(), $"prolang_m4_psp_ok_{Guid.NewGuid():N}.cs");
            try
            {
                ImmutableArray<Diagnostic> emitDiags = ZeroPspBackend.Emit(program, "m4_psp_ok", tempCs);
                Assert.Empty(emitDiags);

                string generatedProgram = File.ReadAllText(tempCs);
                Assert.Contains("sceDisplayWaitVblankStart", generatedProgram, StringComparison.Ordinal);
                Assert.Contains("uint* p", generatedProgram, StringComparison.Ordinal);
                Assert.Contains("ProLangZeroPspRuntime.AllegrexExt", generatedProgram, StringComparison.Ordinal);
                Assert.Contains("ProLangZeroPspRuntime.AllegrexWsbw", generatedProgram, StringComparison.Ordinal);
                Assert.Contains("ProLangZeroPspRuntime.AllegrexIns", generatedProgram, StringComparison.Ordinal);
            }
            finally
            {
                if (File.Exists(tempCs))
                {
                    File.Delete(tempCs);
                }
            }
        }

        #endregion

        #region Private Methods

        private static BoundProgram BindProgram(string source, out ImmutableArray<Diagnostic> diagnostics)
        {
            ProLangCompilation compilation = CreateCompilation(source);
            diagnostics = compilation.GetDiagnostics();

            return compilation.GetBoundProgram();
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
            SourceText text = SourceText.From(source, "test.prl");
            SyntaxTree tree = SyntaxTree.Parse(text);

            return ProLangCompilation.Create(tree);
        }

        private static ImmutableArray<Diagnostic> GetDiagnostics(string source)
        {
            ProLangCompilation compilation = CreateCompilation(source);

            return compilation.GetDiagnostics();
        }

        #endregion

    }
}
