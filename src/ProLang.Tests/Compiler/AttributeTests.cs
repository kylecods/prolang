using System.Collections.Immutable;

using Mono.Cecil;

using ProLang.CodeGen.ZeroPsp;
using ProLang.Compiler;
using ProLang.Intermediate;
using ProLang.Lsp.Handlers;
using ProLang.Parse;
using ProLang.Symbols;
using ProLang.Syntax;
using ProLang.Tests.Infrastructure;
using ProLang.Tests.Lsp.Infrastructure;
using ProLang.Text;

namespace ProLang.Tests.Compiler
{
    public sealed class AttributeTests
    {

        #region Public Methods

        [Fact]
        public void AllDeclarationTargets_BindAndPreserveAttributesOnSymbols()
        {
            const string source = """
                // Header documentation above attribute.
                @[packed]
                @[custom("hdr", version = 2)]
                struct PacketHeader
                {
                    @[offset(0)]
                    magic: int,
                    @[unused]
                    flags: int
                }

                @[deprecated("use NewBox")]
                class OldBox
                {
                    value: int
                }

                @[custom("status")]
                enum Status
                {
                    @[deprecated("use Ready")]
                    Init = 0,
                    Ready = 1
                }

                @[align(16)]
                @[section(".bss")]
                @[export("g_counter")]
                global counter: int = 0

                @[custom("imp_tag")]
                imp PacketHeader
                {
                    @[inline("always")]
                    func sum(self: PacketHeader, @[unused] bias: int) : int
                    {
                        return self.magic + self.flags
                    }
                }

                @[extern(lib = "kernel32", symbol = "GetTickCount", abi = "c")]
                func tick_stub() : int
                {
                    return 0
                }

                @[psp_import(module = "sceDisplay", nid = 0x984C27E7)]
                func vblank_stub() : int
                {
                    return 0
                }

                @[noinline, export("entry_helper")]
                func helper(@[unused] x: int) : int
                {
                    return x + 1
                }

                func main()
                {
                    let h: PacketHeader = PacketHeader { magic: 10, flags: 20 }
                    let s: int = h->sum(0)
                    let r: int = helper(s)
                }
                """;

            ProLangCompilation compilation = CreateCompilation(source);
            Assert.Empty(compilation.GetDiagnostics());
            BoundProgram program = compilation.GetBoundProgram();

            StructSymbol header = Assert.Single(program.StructTypes, static s => s.Name == "PacketHeader");
            Assert.Equal("Header documentation above attribute.", header.Documentation);
            Assert.Equal(2, header.Attributes.Length);
            Assert.True(header.HasAttribute("packed"));
            AttributeData customAttr = header.GetAttribute("custom")!;
            Assert.Equal("hdr", customAttr.GetStringArgument("tag", positionalIndex: 0));
            Assert.Equal(2, customAttr.GetIntArgument("version"));

            StructField magicField = Assert.Single(header.Fields, static f => f.Name == "magic");
            Assert.Equal(0, magicField.GetAttribute("offset")!.GetIntArgument("bytes", positionalIndex: 0));
            StructField flagsField = Assert.Single(header.Fields, static f => f.Name == "flags");
            Assert.True(flagsField.HasAttribute("unused"));

            StructSymbol oldBox = Assert.Single(program.StructTypes, static s => s.Name == "OldBox");
            Assert.Equal("use NewBox", oldBox.GetAttribute("deprecated")!.GetStringArgument("reason", positionalIndex: 0));

            EnumSymbol status = Assert.Single(program.EnumTypes, static e => e.Name == "Status");
            Assert.Equal("status", status.GetAttribute("custom")!.GetStringArgument("name", positionalIndex: 0));
            EnumMember initMember = status.FindMember("Init")!;
            Assert.Equal("use Ready", initMember.Attributes[0].GetStringArgument("reason", positionalIndex: 0));

            VariableSymbol counterGlobal = Assert.Single(program.GlobalVariables, static g => g.Name == "counter");
            Assert.Equal(16, counterGlobal.GetAttribute("align")!.GetIntArgument("bytes", positionalIndex: 0));
            Assert.Equal(".bss", counterGlobal.GetAttribute("section")!.GetStringArgument("name", positionalIndex: 0));
            Assert.Equal("g_counter", counterGlobal.GetAttribute("export")!.GetStringArgument("symbol", positionalIndex: 0));

            FunctionSymbol sumFunc = Assert.Single(program.Functions.Keys, static f => f.Name == "PacketHeader__sum");
            Assert.Equal("always", sumFunc.GetAttribute("inline")!.GetStringArgument("mode", positionalIndex: 0));
            Assert.True(sumFunc.Parameters[1].HasAttribute("unused"));

            FunctionSymbol tickFunc = Assert.Single(program.Functions.Keys, static f => f.Name == "tick_stub");
            AttributeData externAttr = tickFunc.GetAttribute("extern")!;
            Assert.Equal("kernel32", externAttr.GetStringArgument("lib"));
            Assert.Equal("GetTickCount", externAttr.GetStringArgument("symbol"));
            Assert.Equal("c", externAttr.GetStringArgument("abi"));

            FunctionSymbol vblankFunc = Assert.Single(program.Functions.Keys, static f => f.Name == "vblank_stub");
            AttributeData pspAttr = vblankFunc.GetAttribute("psp_import")!;
            Assert.Equal("sceDisplay", pspAttr.GetStringArgument("module"));
            Assert.Equal(unchecked((int)0x984C27E7U), pspAttr.GetIntArgument("nid"));

            FunctionSymbol helperFunc = Assert.Single(program.Functions.Keys, static f => f.Name == "helper");
            Assert.True(helperFunc.HasAttribute("noinline"));
            Assert.Equal("entry_helper", helperFunc.GetAttribute("export")!.GetStringArgument("symbol", positionalIndex: 0));
            Assert.True(helperFunc.Parameters[0].HasAttribute("unused"));
        }

        [Fact]
        public void AttributeBeforeNonDeclaration_ReportsDiagnostic()
        {
            const string source = """
                @[inline]
                import "io"

                func main()
                {
                }
                """;

            SyntaxTree tree = SyntaxTree.Parse(SourceText.From(source, "bad_target.prl"));
            Diagnostic diagnostic = Assert.Single(tree.Diagnostics);
            Assert.Equal(
                "Attribute list cannot precede 'import'; expected a function, struct, class, enum, imp, or global declaration.",
                diagnostic.Message);
        }

        [Fact]
        public void C99Backend_EmitsPackedAndAlignedStructAttributes()
        {
            const string source = """
                @[packed]
                struct PackedHdr
                {
                    a: uint8,
                    b: int
                }

                @[align(16)]
                struct AlignedVec
                {
                    x: int,
                    y: int
                }

                func main()
                {
                    let p: PackedHdr = PackedHdr { a: 1, b: 2 }
                    let v: AlignedVec = AlignedVec { x: 3, y: 4 }
                }
                """;

            ProLangCompilation compilation = CreateCompilation(source);
            Assert.Empty(compilation.GetDiagnostics());
            BoundProgram program = compilation.GetBoundProgram();

            using ScratchDirectory scratch = ScratchDirectory.Create("attr-c-backend");
            string cPath = Path.Combine(scratch.Path, "out.c");
            ImmutableArray<Diagnostic> emitDiagnostics = CEmitter.Emit(program, "attr_c", cPath);
            Assert.Empty(emitDiagnostics);

            string cSource = File.ReadAllText(cPath);
            Assert.Contains("struct __attribute__((packed)) PackedHdr_s {", cSource, StringComparison.Ordinal);
            Assert.Contains("struct __attribute__((aligned(16))) AlignedVec_s {", cSource, StringComparison.Ordinal);
        }

        [Fact]
        public void ConstantExpressionsInAttributeArguments_AreFolded()
        {
            const string source = """
                @[align(4 * 4)]
                struct Aligned
                {
                    @[offset(4 + 8)]
                    x: int
                }

                func main()
                {
                    let a: Aligned = Aligned { x: 1 }
                }
                """;

            ProLangCompilation compilation = CreateCompilation(source);
            Assert.Empty(compilation.GetDiagnostics());
            BoundProgram program = compilation.GetBoundProgram();

            StructSymbol aligned = Assert.Single(program.StructTypes, static s => s.Name == "Aligned");
            Assert.Equal(16, aligned.GetAttribute("align")!.GetIntArgument("bytes", positionalIndex: 0));
            Assert.Equal(12, aligned.Fields[0].GetAttribute("offset")!.GetIntArgument("bytes", positionalIndex: 0));
        }

        [Fact]
        public void CustomRepeatableAttributes_ArePreservedInOrder()
        {
            const string source = """
                @[tag("alpha")]
                @[tag("beta", priority = 3)]
                func work() : int
                {
                    return 1
                }

                func main()
                {
                    let r: int = work()
                }
                """;

            ProLangCompilation compilation = CreateCompilation(source);
            Assert.Empty(compilation.GetDiagnostics());
            BoundProgram program = compilation.GetBoundProgram();

            FunctionSymbol work = Assert.Single(program.Functions.Keys, static f => f.Name == "work");
            ImmutableArray<AttributeData> tags = work.GetAttributes("tag");
            Assert.Equal(2, tags.Length);
            Assert.Equal("alpha", tags[0].GetStringArgument("name", positionalIndex: 0));
            Assert.Equal("beta", tags[1].GetStringArgument("name", positionalIndex: 0));
            Assert.Equal(3, tags[1].GetIntArgument("priority"));
        }

        [Fact]
        public void DotNetEmission_AppliesPackedAndInlineMetadataAndExecutesCleanly()
        {
            const string source = """
                import "io"

                @[packed]
                struct PackedPair
                {
                    tag: uint8,
                    value: int
                }

                @[inline]
                func add_fast(a: int, b: int) : int
                {
                    return a + b
                }

                @[noinline]
                func mul_slow(a: int, b: int) : int
                {
                    return a * b
                }

                @[inline("never")]
                func sub_never(a: int, b: int) : int
                {
                    return a - b
                }

                func main()
                {
                    let p: PackedPair = PackedPair { tag: 7, value: 35 }
                    let total: int = add_fast(p.value, mul_slow(2, sub_never(10, 5)))
                    print(string(total))
                }
                """;

            using ScratchDirectory scratch = ScratchDirectory.Create("attr-dotnet-emit");
            CompileResult compiled = CompilerHarness.CompileSource(scratch.Path, source, "attr_emit");
            Assert.True(compiled.Succeeded, compiled.DiagnosticText);

            using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(compiled.AssemblyPath!))
            {
                TypeDefinition packedPair = Assert.Single(assembly.MainModule.Types, static t => t.Name == "PackedPair");
                Assert.True(packedPair.IsValueType);
                Assert.True(packedPair.IsSequentialLayout);
                Assert.Equal((short)1, packedPair.PackingSize);

                TypeDefinition programType = Assert.Single(assembly.MainModule.Types, static t => t.Name == "Program");
                MethodDefinition addFast = Assert.Single(programType.Methods, static m => m.Name == "add_fast");
                MethodDefinition mulSlow = Assert.Single(programType.Methods, static m => m.Name == "mul_slow");
                MethodDefinition subNever = Assert.Single(programType.Methods, static m => m.Name == "sub_never");

                Assert.True((addFast.ImplAttributes & MethodImplAttributes.AggressiveInlining) != 0);
                Assert.True((mulSlow.ImplAttributes & MethodImplAttributes.NoInlining) != 0);
                Assert.True((subNever.ImplAttributes & MethodImplAttributes.NoInlining) != 0);
            }

            RunResult run = ProgramRunner.Run(compiled.AssemblyPath!);
            Assert.True(run.Succeeded, run.Describe());
            Assert.Equal("45", run.StandardOutput.Trim());
        }

        [Fact]
        public void DuplicateKnownAttribute_ReportsDiagnostic()
        {
            const string source = """
                @[packed]
                @[packed]
                struct Dup
                {
                    x: int
                }

                func main()
                {
                }
                """;

            Diagnostic diagnostic = Assert.Single(BindDiagnostics(source));
            Assert.Equal("Duplicate attribute '@[packed]' is not allowed on the same declaration.", diagnostic.Message);
        }

        [Fact]
        public void DuplicateNamedArgument_ReportsDiagnostic()
        {
            const string source = """
                @[extern(lib = "c", lib = "m")]
                func f() : int
                {
                    return 0
                }

                func main()
                {
                }
                """;

            Diagnostic diagnostic = Assert.Single(BindDiagnostics(source));
            Assert.Equal("Attribute '@[extern]' specifies named argument 'lib' more than once.", diagnostic.Message);
        }

        [Fact]
        public void EmptyAttributeList_ReportsSyntaxError()
        {
            const string source = """
                @[]
                func main()
                {
                }
                """;

            SyntaxTree tree = SyntaxTree.Parse(SourceText.From(source, "empty_attr.prl"));
            Assert.NotEmpty(tree.Diagnostics);
        }

        [Fact]
        public void GenericInstantiation_PropagatesAttributesOnStructsFieldsFunctionsAndParameters()
        {
            const string source = """
                @[packed]
                struct Box<T>
                {
                    @[unused]
                    value: T
                }

                @[inline]
                func id<T>(@[unused] x: T) : T
                {
                    return x
                }

                func main()
                {
                    let b: Box<int> = Box<int> { value: 42 }
                    let v: int = id<int>(b.value)
                }
                """;

            ProLangCompilation compilation = CreateCompilation(source);
            Assert.Empty(compilation.GetDiagnostics());
            BoundProgram program = compilation.GetBoundProgram();

            StructSymbol templateStruct = Assert.Single(program.StructTypes, static s => s.Name == "Box");
            StructSymbol concreteStruct = templateStruct.InstantiateGeneric(TypeSymbol.Int);
            Assert.True(concreteStruct.HasAttribute("packed"));
            Assert.True(concreteStruct.Fields[0].HasAttribute("unused"));

            FunctionSymbol concreteFunc = Assert.Single(program.Functions.Keys, static f => f.Name == "id<int>");
            Assert.True(concreteFunc.HasAttribute("inline"));
            Assert.True(concreteFunc.Parameters[0].HasAttribute("unused"));
        }

        [Theory]
        [InlineData("@[align(0)]", "Invalid argument for attribute '@[align]': alignment must be a positive power of two between 1 and 4096.")]
        [InlineData("@[align(3)]", "Invalid argument for attribute '@[align]': alignment must be a positive power of two between 1 and 4096.")]
        [InlineData("@[align(8192)]", "Invalid argument for attribute '@[align]': alignment must be a positive power of two between 1 and 4096.")]
        [InlineData("@[align(\"16\")]", "Invalid argument for attribute '@[align]': alignment must be a positive power of two between 1 and 4096.")]
        [InlineData("@[packed(1)]", "Invalid argument for attribute '@[packed]': expected 0 arguments.")]
        public void InvalidStructAttributeArguments_ReportExactDiagnostics(string attributeText, string expectedMessage)
        {
            string source = $$"""
                {{attributeText}}
                struct S
                {
                    x: int
                }

                func main()
                {
                }
                """;

            Diagnostic diagnostic = Assert.Single(BindDiagnostics(source));
            Assert.Equal(expectedMessage, diagnostic.Message);
        }

        [Fact]
        public void InvalidAttributeTarget_ReportsExactDiagnostics()
        {
            const string source = """
                @[packed]
                class RefType
                {
                    x: int
                }

                @[inline]
                struct ValType
                {
                    x: int
                }

                func main()
                {
                }
                """;

            ImmutableArray<Diagnostic> diagnostics = BindDiagnostics(source);
            Assert.Equal(2, diagnostics.Length);
            Assert.Equal("Attribute '@[packed]' is not valid on a class.", diagnostics[0].Message);
            Assert.Equal("Attribute '@[inline]' is not valid on a struct.", diagnostics[1].Message);
        }

        [Fact]
        public void InvalidExternAndPspImportArguments_ReportExactDiagnostics()
        {
            const string source = """
                @[extern(symbol = "puts", abi = "bogus")]
                func bad_extern() : int
                {
                    return 0
                }

                @[psp_import(module = "")]
                func bad_psp() : int
                {
                    return 0
                }

                func main()
                {
                }
                """;

            ImmutableArray<Diagnostic> diagnostics = BindDiagnostics(source);
            Assert.Equal(4, diagnostics.Length);
            Assert.Equal("Invalid argument for attribute '@[extern]': 'abi' must be one of \"c\", \"stdcall\", \"o32\", or \"eabi\".", diagnostics[0].Message);
            Assert.Equal("Invalid argument for attribute '@[extern]': missing required named argument 'lib = \"...\"'.", diagnostics[1].Message);
            Assert.Equal("Invalid argument for attribute '@[psp_import]': 'module' must be a non-empty string literal.", diagnostics[2].Message);
            Assert.Equal("Invalid argument for attribute '@[psp_import]': missing required named argument 'nid = 0x...'.", diagnostics[3].Message);
        }

        [Fact]
        public void LspCompletion_InsideAttributeBrackets_OffersKnownAttributes()
        {
            LspTestHost host = new LspTestHost();
            host.Open("""
                @[|]
                struct S { x: int }
                """);

            List<string> labels = CompletionHandler.Complete(host.Analysis, host.Cursor)
                .Select(static i => i.Label)
                .ToList();

            Assert.Equal(
                ["align", "deprecated", "export", "extern", "inline", "naked", "noinline", "offset", "packed", "psp_import", "section", "unused"],
                labels);
        }

        [Fact]
        public void LspCompletion_AfterCommaInAttributeList_OffersKnownAttributes()
        {
            LspTestHost host = new LspTestHost();
            host.Open("""
                @[inline, |]
                func main() { }
                """);

            List<string> labels = CompletionHandler.Complete(host.Analysis, host.Cursor)
                .Select(static i => i.Label)
                .ToList();

            Assert.Equal(
                ["align", "deprecated", "export", "extern", "inline", "naked", "noinline", "offset", "packed", "psp_import", "section", "unused"],
                labels);
        }

        [Fact]
        public void LspHover_IncludesAttributesAboveSignature()
        {
            LspTestHost host = new LspTestHost();
            host.Open("""
                // Adds two numbers.
                @[inline("always")]
                func ad|d(a: int, b: int) : int
                {
                    return a + b
                }

                func main()
                {
                    let r: int = add(1, 2)
                }
                """);

            ProLang.Lsp.Protocol.Hover? hover = NavigationHandlers.Hover(host.Analysis, host.Cursor);
            Assert.NotNull(hover);
            Assert.Equal("```prolang\n@[inline(\"always\")]\nfunc add(a: int, b: int): int\n```\n\nAdds two numbers.", hover!.Contents.Value);
        }

        [Fact]
        public void MutuallyExclusiveAttributes_ReportExactDiagnostics()
        {
            const string source = """
                @[packed]
                @[align(16)]
                struct ConflictStruct
                {
                    x: int
                }

                @[inline]
                @[noinline]
                func conflict_func() : int
                {
                    return 0
                }

                func main()
                {
                }
                """;

            ImmutableArray<Diagnostic> diagnostics = BindDiagnostics(source);
            Assert.Equal(2, diagnostics.Length);
            Assert.Equal("Attribute '@[align]' cannot be combined with '@[packed]' on the same declaration.", diagnostics[0].Message);
            Assert.Equal("Attribute '@[noinline]' cannot be combined with '@[inline]' on the same declaration.", diagnostics[1].Message);
        }

        [Fact]
        public void NonConstantAttributeArgument_ReportsDiagnostic()
        {
            const string source = """
                func get_alignment() : int
                {
                    return 16
                }

                @[align(get_alignment())]
                global buffer_seed: int = 0

                func main()
                {
                }
                """;

            Diagnostic diagnostic = Assert.Single(BindDiagnostics(source));
            Assert.Equal("Arguments to attribute '@[align]' must be compile-time constant literals.", diagnostic.Message);
        }

        [Fact]
        public void PositionalArgumentAfterNamedArgument_ReportsDiagnostic()
        {
            const string source = """
                @[custom(a = 1, 2)]
                func main()
                {
                }
                """;

            Diagnostic diagnostic = Assert.Single(BindDiagnostics(source));
            Assert.Equal("Positional argument cannot follow a named argument in attribute '@[custom]'.", diagnostic.Message);
        }

        [Fact]
        public void ZeroPspBackend_EmitsStructLayoutPackAndMethodImplAttributes()
        {
            const string source = """
                @[packed]
                struct SpriteHdr
                {
                    kind: uint8,
                    x: int
                }

                @[inline]
                func fast_id(x: int) : int
                {
                    return x
                }

                func main()
                {
                    let s: SpriteHdr = SpriteHdr { kind: 1, x: fast_id(9) }
                }
                """;

            ProLangCompilation compilation = CreateCompilation(source);
            Assert.Empty(compilation.GetDiagnostics());
            BoundProgram program = compilation.GetBoundProgram();

            using ScratchDirectory scratch = ScratchDirectory.Create("attr-zeropsp-emit");
            string csPath = Path.Combine(scratch.Path, "Program.g.cs");
            ImmutableArray<Diagnostic> emitDiagnostics = ZeroPspBackend.Emit(program, "AttrDemo", csPath);
            Assert.Empty(emitDiagnostics);

            string csSource = File.ReadAllText(csPath);
            Assert.Contains("[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Pack = 1)]", csSource, StringComparison.Ordinal);
            Assert.Contains("[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]", csSource, StringComparison.Ordinal);
        }

        #endregion

        #region Private Methods

        private static ImmutableArray<Diagnostic> BindDiagnostics(string source)
        {
            ProLangCompilation compilation = CreateCompilation(source);

            return compilation.GetDiagnostics();
        }

        private static ProLangCompilation CreateCompilation(string source)
        {
            SyntaxTree tree = SyntaxTree.Parse(SourceText.From(source, "attributes.prl"));

            return ProLangCompilation.Create(tree);
        }

        #endregion

    }
}
