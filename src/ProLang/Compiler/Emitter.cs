using System.Collections.Frozen;
using System.Collections.Immutable;

using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

using ProLang.CodeGen.DotNet;
using ProLang.CodeGen.DotNet.Intrinsics;
using ProLang.Intermediate;
using ProLang.Interop;
using ProLang.Parse;
using ProLang.Symbols;

using CecilMethodAttributes = Mono.Cecil.MethodAttributes;
using CecilParameterAttributes = Mono.Cecil.ParameterAttributes;
using CecilTypeAttributes = Mono.Cecil.TypeAttributes;

namespace ProLang.Compiler
{
    internal sealed class Emitter
    {

        #region Fields

        private static readonly FrozenDictionary<string, (string MethodName, string[] ParamTypes)> AllegrexRuntimeMethods =
            new Dictionary<string, (string MethodName, string[] ParamTypes)>(StringComparer.Ordinal)
            {
                { "allegrex_bitrev", ("BitRev", ["System.UInt32"]) },
                { "allegrex_clo", ("Clo", ["System.UInt32"]) },
                { "allegrex_clz", ("Clz", ["System.UInt32"]) },
                { "allegrex_ext", ("Ext", ["System.UInt32", "System.Int32", "System.Int32"]) },
                { "allegrex_ins", ("Ins", ["System.UInt32", "System.UInt32", "System.Int32", "System.Int32"]) },
                { "allegrex_madd", ("Madd", ["System.Int64", "System.Int32", "System.Int32"]) },
                { "allegrex_max", ("Max", ["System.Int32", "System.Int32"]) },
                { "allegrex_min", ("Min", ["System.Int32", "System.Int32"]) },
                { "allegrex_msub", ("Msub", ["System.Int64", "System.Int32", "System.Int32"]) },
                { "allegrex_rotr", ("Rotr", ["System.UInt32", "System.Int32"]) },
                { "allegrex_seb", ("Seb", ["System.Int32"]) },
                { "allegrex_seh", ("Seh", ["System.Int32"]) },
                { "allegrex_wsbh", ("Wsbh", ["System.UInt32"]) },
                { "allegrex_wsbw", ("Wsbw", ["System.UInt32"]) },
            }.ToFrozenDictionary(StringComparer.Ordinal);

        private readonly AssemblyDefinition _assemblyDefinition;

        private readonly DiagnosticBag _diagnostics = new();

        /// <summary>Static fields backing <c>global</c> variables, keyed by their symbol.</summary>
        private readonly Dictionary<VariableSymbol, FieldDefinition> _globalFields = new();

        /// <summary>Emits calls into .NET assemblies the program imported.</summary>
        private readonly InteropEmitter _interop;

        private readonly Dictionary<FunctionSymbol, MethodDefinition> _methods = new();

        private readonly Dictionary<string, ModuleReference> _moduleReferences = new(StringComparer.Ordinal);

        private readonly EmitOptions _options;

        private MethodReference? _outputAppendMethod;

        private MethodReference? _outputFlushMethod;

        private bool _outputInfrastructureGenerated = false;

        // Entry points into ProLang.Runtime.Output, which buffers print() and flushes at exit.
        private MethodReference? _outputInitMethod;

        /// <summary>Resolves BCL and referenced-assembly members into the emitted module.</summary>
        private readonly ReferenceResolver _references;

        private readonly MethodReference _stringConcatReference;

        private MethodReference? _stringConcatStringsReference;

        private TypeDefinition? _typeDefinition;

        /// <summary>Maps ProLang types to Cecil references and owns emitted struct definitions.</summary>
        private readonly TypeEmitter _types;

        private static readonly string[] stringArray = ["System.String"];

        #endregion

        #region Properties

        private TypeDefinition ProgramType => _typeDefinition
            ?? throw new InvalidOperationException("Program type definition has not been initialized.");

        #endregion

        #region Constructors

        private Emitter(string moduleName, string[] references, EmitOptions options)
        {
            _options = options;

            AssemblyNameDefinition assemblyName = new AssemblyNameDefinition(moduleName, new Version(1, 0));
            _assemblyDefinition = AssemblyDefinition.CreateAssembly(assemblyName, moduleName, ToModuleKind(options.TargetKind));

            _references = new ReferenceResolver(_assemblyDefinition.MainModule, _diagnostics);
            _interop = new InteropEmitter(_references);

            // Runtime assemblies go in first so that resolution, which takes the first match in
            // load order, finds real definitions rather than forwarding facades.
            _references.AddAssemblies(ReferenceAssemblyLocator.LoadRuntimeAssemblies());

            // ProLang.Runtime supplies the builtins. It goes in after the BCL so that a program
            // referencing an assembly of the same name cannot shadow it.
            AssemblyDefinition? runtimeLibrary = RuntimeLibrary.TryLoad();

            if (runtimeLibrary is not null)
            {
                _references.AddAssembly(runtimeLibrary);
            }

            foreach (string reference in references)
            {
                _references.AddReferenceFile(reference);
            }

            _stringConcatReference = ResolveMethod("System.String", "Concat", ["System.Object", "System.Object"])!;
            _types = new TypeEmitter(_references, _assemblyDefinition.MainModule);
        }

        #endregion

        #region Public Methods

        public static ImmutableArray<Diagnostic> Emit(BoundProgram program, string moduleName, string[] references, string outputPath, EmitOptions? options = null)
        {
            if (program.Diagnostics.Any())
            {
                return program.Diagnostics;
            }

            Emitter emitter = new Emitter(moduleName, references, options ?? EmitOptions.Default);

            return emitter.Emit(program, outputPath);
        }

        /// <summary>
        /// Emits the assembly to a stream instead of a file. Used by tests and benchmarks so that
        /// disk I/O does not sit inside the measured region and temp files are not required.
        /// No <c>.runtimeconfig.json</c> is produced — there is no path to derive it from.
        /// </summary>
        public static ImmutableArray<Diagnostic> Emit(BoundProgram program, string moduleName, string[] references, Stream outputStream, EmitOptions? options = null)
        {
            if (program.Diagnostics.Any())
            {
                return program.Diagnostics;
            }

            Emitter emitter = new Emitter(moduleName, references, options ?? EmitOptions.Default);

            return emitter.Emit(program, outputStream, runtimeConfigPath: null);
        }

        public ImmutableArray<Diagnostic> Emit(BoundProgram program, string outputPath)
        {
            if (_diagnostics.Any())
            {
                return [.. _diagnostics];
            }

            BuildAssembly(program);

            if (_diagnostics.Any())
            {
                return _diagnostics.ToImmutableArray();
            }

            // Create the output directory rather than failing with a DirectoryNotFoundException
            // stack trace. `-o bin/app.dll` into a directory that does not exist yet is an
            // ordinary thing to write, not a mistake.
            string? outputDirectory = Path.GetDirectoryName(Path.GetFullPath(outputPath));

            if (!string.IsNullOrWhiteSpace(outputDirectory))
            {
                Directory.CreateDirectory(outputDirectory);
            }

            _assemblyDefinition.Write(outputPath);
            WriteRuntimeConfig(Path.ChangeExtension(outputPath, ".runtimeconfig.json"));

            return _diagnostics.ToImmutableArray();
        }

        #endregion

        #region Private Methods

        /// <summary>
        /// Marks the entry point <c>[STAThread]</c> for programs that will use Windows Desktop.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The CLR reads this attribute off the entry point and sets the main thread's COM
        /// apartment before calling it. Without it the thread is MTA, and the Windows *common*
        /// dialogs — open file, save file, folder browse — are COM objects
        /// (<c>IFileDialog</c>) that require STA. Calling one from an MTA thread does not throw:
        /// it disables the owner window and never returns, so the program looks frozen while
        /// still pumping messages. Ordinary <see cref="System.Windows.Forms.Form.ShowDialog()"/>
        /// and <c>MessageBox</c> are unaffected, which makes the failure look specific to the
        /// file commands rather than to the apartment.
        /// </para>
        /// <para>
        /// Applied when the program targets the windows subsystem or asks for the Windows Desktop
        /// framework — the two ways of saying "this is a GUI program". Console programs are left
        /// MTA, which is the .NET default and what any threading they do will expect.
        /// </para>
        /// <para>
        /// A missing <c>STAThreadAttribute</c> is not fatal. It is only reachable when the BCL
        /// reference set is incomplete, and the program still runs — the file dialogs are what
        /// stop working, which is no worse than before this existed.
        /// </para>
        /// </remarks>
        private void ApplyApartmentState(MethodDefinition entryPoint)
        {
            bool wantsSingleThreadedApartment =
                _options.TargetKind == EmitTargetKind.WindowsApplication
                || _options.FrameworkName == EmitOptions.WindowsDesktopFrameworkName;

            if (!wantsSingleThreadedApartment)
            {
                return;
            }

            MethodReference? constructor = _references.ResolveMethod("System.STAThreadAttribute", ".ctor", []);

            if (constructor is null)
            {
                return;
            }

            entryPoint.CustomAttributes.Add(new CustomAttribute(constructor));
        }

        /// <summary>
        /// Builds the in-memory assembly for <paramref name="program"/>. Shared by every
        /// <c>Emit</c> overload; the caller decides where the result is written.
        /// </summary>
        private void BuildAssembly(BoundProgram program)
        {
            TypeReference objectType = GetTypeReference(TypeSymbol.Any);

            //main class or running class
            _typeDefinition = new TypeDefinition("", "Program", CecilTypeAttributes.Abstract | CecilTypeAttributes.Sealed, objectType);

            _assemblyDefinition.MainModule.Types.Add(_typeDefinition);

            // Emit output collection infrastructure for all assemblies
            // (libraries may have functions that use print())
            ResolveOutputHelpers();

            foreach (StructSymbol structType in program.StructTypes)
            {
                // Skip generic templates — only concrete instantiations are emitted
                if (structType.IsGeneric)
                {
                    continue;
                }

                _types.EmitStruct(structType);
            }

            // Static storage for `global` variables. Declared before any function body is emitted
            // so every body can reference them.
            EmitGlobalFields(program.GlobalVariables);

            foreach (FunctionSymbol externFunction in program.ExternFunctions)
            {
                EmitExternFunctionDeclaration(externFunction);
            }

            foreach (KeyValuePair<FunctionSymbol, BoundBlockStatement> functionWithBody in program.Functions)
            {
                // Skip synthetic entry/init functions - they will be emitted separately
                if (functionWithBody.Key.Declaration is not null || AttributeMetadataBuilder.IsGeneratedHelper(functionWithBody.Key))
                {
                    EmitFunctionDeclaration(functionWithBody.Key);
                }
            }

            foreach (KeyValuePair<FunctionSymbol, BoundBlockStatement> functionWithBody in program.Functions)
            {
                // Skip synthetic entry/init functions - they will be emitted separately
                if (functionWithBody.Key.Declaration is not null || AttributeMetadataBuilder.IsGeneratedHelper(functionWithBody.Key))
                {
                    EmitFunctionBody(functionWithBody.Key, functionWithBody.Value);
                }
            }

            // Emit __GlobalsInit (and, for libraries, the static constructor that runs it) before
            // __Main, whose body calls it.
            EmitGlobalsInitMethod(program);

            // Emit synthetic __Main entry point if we have a main function
            if (program.MainFunction is not null && program.MainFunction.Name == SyntheticNames.Main)
            {
                EmitSyntheticMainMethod(program);
            }

            if (program.MainFunction is not null)
            {
                MethodDefinition entryPoint = _methods[program.MainFunction];
                _assemblyDefinition.EntryPoint = entryPoint;
                ApplyApartmentState(entryPoint);
            }
        }

        private bool CanConcatAsStrings(BoundBinaryExpression node) =>
            (node.Left.Type == TypeSymbol.String || RuntimeOverloads.ParameterTypeFor(node.Left.Type) is not null)
            && (node.Right.Type == TypeSymbol.String || RuntimeOverloads.ParameterTypeFor(node.Right.Type) is not null);

        /// <summary>
        /// Boxes the value just emitted if <c>String.Concat(object, object)</c> would otherwise
        /// receive an unboxed value type.
        /// </summary>
        /// <remarks>
        /// The test is on the emitted Cecil type rather than an enumerated list of ProLang types.
        /// The previous version listed only <c>any</c>, <c>int</c>, and <c>bool</c>, so
        /// <c>"x" + someInt64</c> — and equally <c>float64</c>, <c>uint8</c>, or any struct —
        /// passed a raw value where a reference was required, producing IL that fails
        /// verification. Strings are already references and must not be boxed.
        /// </remarks>
        private void CoerceForStringConcat(MethodBodyScope scope, TypeSymbol operandType)
        {
            if (operandType == TypeSymbol.String)
            {
                return;
            }

            // A statically known type converts to string without boxing, which also lets the
            // concatenation itself use Concat(string, string) rather than the object overload.
            if (RuntimeOverloads.ParameterTypeFor(operandType) is not null)
            {
                EmitStringConversion(scope, operandType);
                return;
            }

            TypeReference typeReference = GetTypeReference(operandType);

            if (typeReference.IsValueType)
            {
                scope.IL.Emit(OpCodes.Box, typeReference);
            }
        }

        private ImmutableArray<Diagnostic> Emit(BoundProgram program, Stream outputStream, string? runtimeConfigPath)
        {
            if (_diagnostics.Any())
            {
                return [.. _diagnostics];
            }

            BuildAssembly(program);

            if (_diagnostics.Any())
            {
                return _diagnostics.ToImmutableArray();
            }

            _assemblyDefinition.Write(outputStream);
            WriteRuntimeConfig(runtimeConfigPath);

            return _diagnostics.ToImmutableArray();
        }

        private void EmitArrayExpression(MethodBodyScope scope, BoundArrayExpression node)
        {
            TypeReference elementTypeRef = node.Type.TypeArguments.Length > 0
                ? GetTypeReference(node.Type.TypeArguments[0])
                : GetCachedType("System.Object");

            scope.IL.Emit(OpCodes.Ldc_I4, node.Elements.Length);
            scope.IL.Emit(OpCodes.Newarr, elementTypeRef);

            for (int i = 0; i < node.Elements.Length; i++)
            {
                scope.IL.Emit(OpCodes.Dup);
                scope.IL.Emit(OpCodes.Ldc_I4, i);
                EmitExpression(scope, node.Elements[i]);
                EmitStelemForType(scope, elementTypeRef);
            }
        }

        private void EmitArrayNewExpression(MethodBodyScope scope, BoundArrayNewExpression node)
        {
            TypeReference elementTypeRef = GetTypeReference(node.ElementType);
            EmitExpression(scope, node.SizeExpression);
            scope.IL.Emit(OpCodes.Newarr, elementTypeRef);
        }

        private void EmitArrayRepeatExpression(MethodBodyScope scope, BoundArrayRepeatExpression node)
        {
            EmitExpression(scope, node.Value);
            scope.IL.Emit(OpCodes.Ldc_I4, node.Count);
            MethodReference repeatMethod = GetSliceMethod(node.FixedType.ElementType, "Repeat", 2);
            scope.IL.Emit(OpCodes.Call, repeatMethod);
        }

        private void EmitAssignmentExpression(MethodBodyScope scope, BoundAssignmentExpression node)
        {
            EmitExpressionForDestination(scope, node.Expression, node.Variable.Type);
            scope.IL.Emit(OpCodes.Dup);

            if (node.Variable is ParameterSymbol parameter)
            {
                scope.IL.Emit(OpCodes.Starg, scope.Method.Parameters[parameter.Ordinal]);
            }
            else if (node.Variable is GlobalVariableSymbol)
            {
                scope.IL.Emit(OpCodes.Stsfld, MakeGlobalFieldReference(node.Variable));
            }
            else
            {
                VariableDefinition variableDefinition = scope.GetLocal(node.Variable);
                scope.IL.Emit(OpCodes.Stloc, variableDefinition);
            }
        }

        private void EmitBinaryExpression(MethodBodyScope scope, BoundBinaryExpression node)
        {
            if (node.Left is not BoundBinaryExpression)
            {
                bool isStringConcatenation =
                    node.Op.Kind == BoundBinaryOperatorKind.Addition && node.Op.Type == TypeSymbol.String;
                bool concatAsStrings = isStringConcatenation && CanConcatAsStrings(node);
                bool isPointerNullCompare =
                    (node.Left.Type is PointerTypeSymbol && node.Right.Type == TypeSymbol.Null)
                    || (node.Left.Type == TypeSymbol.Null && node.Right.Type is PointerTypeSymbol);

                if (isPointerNullCompare && node.Left.Type == TypeSymbol.Null)
                {
                    scope.IL.Emit(OpCodes.Ldc_I4_0);
                    scope.IL.Emit(OpCodes.Conv_U);
                }
                else
                {
                    EmitExpression(scope, node.Left);
                }

                EmitBinaryTail(scope, node, isStringConcatenation, concatAsStrings, isPointerNullCompare);
                return;
            }

            Stack<BoundBinaryExpression> frames = new Stack<BoundBinaryExpression>();
            BoundExpression current = node;
            while (current is BoundBinaryExpression binary)
            {
                frames.Push(binary);
                current = binary.Left;
            }

            BoundBinaryExpression innermost = frames.Peek();
            bool innermostPtrNull =
                (innermost.Left.Type is PointerTypeSymbol && innermost.Right.Type == TypeSymbol.Null)
                || (innermost.Left.Type == TypeSymbol.Null && innermost.Right.Type is PointerTypeSymbol);

            if (innermostPtrNull && current.Type == TypeSymbol.Null)
            {
                scope.IL.Emit(OpCodes.Ldc_I4_0);
                scope.IL.Emit(OpCodes.Conv_U);
            }
            else
            {
                EmitExpression(scope, current);
            }

            while (frames.Count > 0)
            {
                BoundBinaryExpression frame = frames.Pop();
                bool isStringConcatenation =
                    frame.Op.Kind == BoundBinaryOperatorKind.Addition && frame.Op.Type == TypeSymbol.String;
                bool concatAsStrings = isStringConcatenation && CanConcatAsStrings(frame);
                bool isPointerNullCompare =
                    (frame.Left.Type is PointerTypeSymbol && frame.Right.Type == TypeSymbol.Null)
                    || (frame.Left.Type == TypeSymbol.Null && frame.Right.Type is PointerTypeSymbol);

                EmitBinaryTail(scope, frame, isStringConcatenation, concatAsStrings, isPointerNullCompare);
            }
        }

        private void EmitBinaryTail(
            MethodBodyScope scope,
            BoundBinaryExpression node,
            bool isStringConcatenation,
            bool concatAsStrings,
            bool isPointerNullCompare)
        {
            if (isStringConcatenation)
            {
                CoerceForStringConcat(scope, node.Left.Type);
            }

            if (isPointerNullCompare && node.Right.Type == TypeSymbol.Null)
            {
                scope.IL.Emit(OpCodes.Ldc_I4_0);
                scope.IL.Emit(OpCodes.Conv_U);
            }
            else
            {
                EmitExpression(scope, node.Right);
            }

            if (isStringConcatenation)
            {
                CoerceForStringConcat(scope, node.Right.Type);
            }

            bool isUnsigned = IsUnsignedIntegerType(node.Op.LeftType) && IsUnsignedIntegerType(node.Op.RightType);

            if (node.Op.Kind == BoundBinaryOperatorKind.Addition)
            {
                if (node.Op.Type == TypeSymbol.String)
                {
                    scope.IL.Emit(OpCodes.Call, concatAsStrings ? StringConcatOfStrings() : _stringConcatReference);
                }
                else
                {
                    scope.IL.Emit(OpCodes.Add);
                }
            }
            else if (node.Op.Kind == BoundBinaryOperatorKind.Subtraction)
            {
                scope.IL.Emit(OpCodes.Sub);
            }
            else if (node.Op.Kind == BoundBinaryOperatorKind.Multiplication)
            {
                scope.IL.Emit(OpCodes.Mul);
            }
            else if (node.Op.Kind == BoundBinaryOperatorKind.Division)
            {
                scope.IL.Emit(isUnsigned ? OpCodes.Div_Un : OpCodes.Div);
            }
            else if (node.Op.Kind == BoundBinaryOperatorKind.LogicalAnd)
            {
                scope.IL.Emit(OpCodes.And);
            }
            else if (node.Op.Kind == BoundBinaryOperatorKind.LogicalOr)
            {
                scope.IL.Emit(OpCodes.Or);
            }
            else if (node.Op.Kind == BoundBinaryOperatorKind.Equals)
            {
                if (node.Left.Type == TypeSymbol.String || node.Right.Type == TypeSymbol.String)
                {
                    MethodReference? eqMethod = ResolveMethod("System.String", "op_Equality", new[] { "System.String", "System.String" });
                    if (eqMethod is not null)
                    {
                        scope.IL.Emit(OpCodes.Call, eqMethod);
                    }
                    else
                    {
                        scope.IL.Emit(OpCodes.Ceq);
                    }
                }
                else
                {
                    scope.IL.Emit(OpCodes.Ceq);
                }
            }
            else if (node.Op.Kind == BoundBinaryOperatorKind.NotEquals)
            {
                if (node.Left.Type == TypeSymbol.String || node.Right.Type == TypeSymbol.String)
                {
                    MethodReference? neqMethod = ResolveMethod("System.String", "op_Inequality", new[] { "System.String", "System.String" });
                    if (neqMethod is not null)
                    {
                        scope.IL.Emit(OpCodes.Call, neqMethod);
                    }
                    else
                    {
                        scope.IL.Emit(OpCodes.Ceq);
                        scope.IL.Emit(OpCodes.Ldc_I4_0);
                        scope.IL.Emit(OpCodes.Ceq);
                    }
                }
                else
                {
                    scope.IL.Emit(OpCodes.Ceq);
                    scope.IL.Emit(OpCodes.Ldc_I4_0);
                    scope.IL.Emit(OpCodes.Ceq);
                }
            }
            else if (node.Op.Kind == BoundBinaryOperatorKind.LessThan)
            {
                scope.IL.Emit(isUnsigned ? OpCodes.Clt_Un : OpCodes.Clt);
            }
            else if (node.Op.Kind == BoundBinaryOperatorKind.LessEqual)
            {
                scope.IL.Emit(isUnsigned ? OpCodes.Cgt_Un : OpCodes.Cgt);
                scope.IL.Emit(OpCodes.Ldc_I4_0);
                scope.IL.Emit(OpCodes.Ceq);
            }
            else if (node.Op.Kind == BoundBinaryOperatorKind.GreaterThan)
            {
                scope.IL.Emit(isUnsigned ? OpCodes.Cgt_Un : OpCodes.Cgt);
            }
            else if (node.Op.Kind == BoundBinaryOperatorKind.GreaterEqual)
            {
                scope.IL.Emit(isUnsigned ? OpCodes.Clt_Un : OpCodes.Clt);
                scope.IL.Emit(OpCodes.Ldc_I4_0);
                scope.IL.Emit(OpCodes.Ceq);
            }
            else if (node.Op.Kind == BoundBinaryOperatorKind.Modulo)
            {
                scope.IL.Emit(isUnsigned ? OpCodes.Rem_Un : OpCodes.Rem);
            }
            else if (node.Op.Kind == BoundBinaryOperatorKind.BitwiseAnd)
            {
                scope.IL.Emit(OpCodes.And);
            }
            else if (node.Op.Kind == BoundBinaryOperatorKind.BitwiseOr)
            {
                scope.IL.Emit(OpCodes.Or);
            }
            else if (node.Op.Kind == BoundBinaryOperatorKind.BitwiseXor)
            {
                scope.IL.Emit(OpCodes.Xor);
            }
            else if (node.Op.Kind == BoundBinaryOperatorKind.BitwiseLeftShift)
            {
                scope.IL.Emit(OpCodes.Shl);
            }
            else if (node.Op.Kind == BoundBinaryOperatorKind.BitwiseRightShift)
            {
                scope.IL.Emit(OpCodes.Shr_Un);
            }
            else
            {
                throw new Exception($"Unexpected binary operator {node.Op.Kind}");
            }
        }

        /// <summary>
        /// Emits a call: arguments first, then dispatch on what kind of function is being called.
        /// </summary>
        /// <remarks>
        /// Three kinds of callee, checked in order of specificity:
        /// a builtin with a dedicated IL sequence (see <see cref="IntrinsicRegistry"/>), an
        /// interop symbol backed by reflection, or an ordinary user function emitted into this
        /// same assembly.
        /// </remarks>
        private void EmitCallExpression(MethodBodyScope scope, BoundCallExpression node)
        {
            // print() is handled before its argument is emitted, because choosing a non-boxing
            // overload means emitting the argument's *underlying* value rather than the
            // converted-to-any one the binder produced.
            if (node.Function == BuiltInFunctions.Print)
            {
                EmitPrint(scope, node.Arguments[0]);
                return;
            }

            for (int i = 0; i < node.Arguments.Length; i++)
            {
                BoundExpression argument = node.Arguments[i];
                TypeSymbol destType = i < node.Function.Parameters.Length
                    ? node.Function.Parameters[i].Type
                    : argument.Type;
                EmitExpressionForDestination(scope, argument, destType);
            }

            if (IntrinsicRegistry.TryGet(node.Function, out Intrinsic? intrinsic))
            {
                intrinsic.Emit(new IntrinsicContext(scope, _references, _diagnostics, GetTypeReference));
                return;
            }

            switch (node.Function)
            {
                // An enum member is a compile-time constant; there is nothing to call.
                case DotNetEnumConstantSymbol enumConstant:
                    scope.IL.Emit(OpCodes.Ldc_I4, enumConstant.Value);
                    return;

                case DotNetFunctionSymbol dotNetFunction:
                    _interop.EmitCall(scope.IL, dotNetFunction);
                    return;

                default:
                    scope.IL.Emit(OpCodes.Call, _methods[node.Function]);
                    return;
            }
        }

        private void EmitAddressOfExpression(MethodBodyScope scope, BoundAddressOfExpression node)
        {
            switch (node.Operand)
            {
                case BoundVariableExpression variable:
                    if (variable.Variable is ParameterSymbol parameter)
                    {
                        scope.IL.Emit(OpCodes.Ldarga, scope.Method.Parameters[parameter.Ordinal]);
                    }
                    else if (variable.Variable is GlobalVariableSymbol)
                    {
                        scope.IL.Emit(OpCodes.Ldsflda, MakeGlobalFieldReference(variable.Variable));
                    }
                    else
                    {
                        scope.IL.Emit(OpCodes.Ldloca, scope.GetLocal(variable.Variable));
                    }

                    scope.IL.Emit(OpCodes.Conv_U);
                    return;

                case BoundFieldAccessExpression field:
                    if (!TryEmitStructAddress(scope, field.Expression))
                    {
                        throw new InvalidOperationException($"Cannot take address of field '{field.FieldName}' on '{field.Expression.Kind}'.");
                    }

                    scope.IL.Emit(OpCodes.Ldflda, MakeFieldReference(field.Expression.Type, field.FieldName, field.Field.Type));
                    scope.IL.Emit(OpCodes.Conv_U);
                    return;

                case BoundIndexExpression index when index.Expression.Type is FixedArrayTypeSymbol || index.Expression.Type.Name == "array":
                    TypeReference elementType = index.Expression.Type.TypeArguments.Length > 0
                        ? GetTypeReference(index.Expression.Type.TypeArguments[0])
                        : GetCachedType("System.Object");
                    EmitExpression(scope, index.Expression);
                    EmitExpression(scope, index.Index);
                    scope.IL.Emit(OpCodes.Ldelema, elementType);
                    scope.IL.Emit(OpCodes.Conv_U);
                    return;

                case BoundIndexExpression sliceIndex when sliceIndex.Expression.Type is SliceTypeSymbol sliceType:
                    EmitExpression(scope, sliceIndex.Expression);
                    EmitExpression(scope, sliceIndex.Index);
                    scope.IL.Emit(OpCodes.Call, GetSliceMethod(sliceType.ElementType, "GetRef", 2));
                    scope.IL.Emit(OpCodes.Conv_U);
                    return;

                case BoundIndexExpression ptrIndex when ptrIndex.Expression.Type is PointerTypeSymbol ptrType:
                    EmitPointerOffset(scope, ptrIndex.Expression, ptrIndex.Index, isSubtract: false, ptrType.ElementType);
                    return;

                case BoundDereferenceExpression deref:
                    EmitExpression(scope, deref.Operand);
                    return;

                default:
                    throw new InvalidOperationException($"Cannot take address of bound node '{node.Operand.Kind}'.");
            }
        }

        private void EmitAllegrexIntrinsicExpression(MethodBodyScope scope, BoundAllegrexIntrinsicExpression node)
        {
            if (!AllegrexRuntimeMethods.TryGetValue(node.IntrinsicName, out (string MethodName, string[] ParamTypes) runtimeSpec))
            {
                throw new NotSupportedException($"Unknown Allegrex intrinsic '{node.IntrinsicName}'.");
            }

            foreach (BoundExpression arg in node.Arguments)
            {
                EmitExpression(scope, arg);
            }

            MethodReference method = ResolveMethod(RuntimeLibrary.AllegrexOps, runtimeSpec.MethodName, runtimeSpec.ParamTypes)
                ?? throw new InvalidOperationException(
                    $"Could not resolve '{RuntimeLibrary.AllegrexOps}.{runtimeSpec.MethodName}'. Ensure ProLang.Runtime is up to date.");

            scope.IL.Emit(OpCodes.Call, method);
        }

        private void EmitCastExpression(MethodBodyScope scope, BoundCastExpression node)
        {
            EmitExpression(scope, node.Expression);

            TypeSymbol sourceType = node.Expression.Type;
            TypeSymbol targetType = node.TargetType;

            if (sourceType is PointerTypeSymbol && targetType is PointerTypeSymbol)
            {
                return;
            }

            if (targetType is PointerTypeSymbol)
            {
                scope.IL.Emit(OpCodes.Conv_U);
                return;
            }

            if (sourceType is PointerTypeSymbol)
            {
                scope.IL.Emit(NumericConvOpCode(targetType));
                return;
            }

            // Safe casting from 'any' type to target type
            if (targetType == TypeSymbol.Int || targetType == TypeSymbol.Bool || targetType == TypeSymbol.Char)
            {
                // Unbox from object to value type - throws InvalidCastException if type mismatch
                scope.IL.Emit(OpCodes.Unbox_Any, GetTypeReference(targetType));
            }
            else if (targetType == TypeSymbol.String)
            {
                // Cast to string - value is already object
                scope.IL.Emit(OpCodes.Isinst, GetTypeReference(targetType));
            }
            else if (targetType.Name == "array" || targetType.Name == "map")
            {
                // For collection types, just cast with isinst (reference types)
                scope.IL.Emit(OpCodes.Isinst, GetTypeReference(targetType));
            }
            else
            {
                // For other types (structs, etc.), use isinst
                scope.IL.Emit(OpCodes.Isinst, GetTypeReference(targetType));
            }
        }

        private void EmitConditionalGotoStatement(MethodBodyScope scope, BoundConditionalGotoStatement node)
        {
            EmitExpression(scope, node.Condition);

            // Create a placeholder instruction - we'll fixup the target later
            OpCode opCode = node.JumpIfTrue ? OpCodes.Brtrue : OpCodes.Brfalse;
            Instruction instruction = scope.IL.Create(opCode, Instruction.Create(OpCodes.Nop));
            scope.IL.Append(instruction);
            scope.RecordFixup(node.BoundLabel, instruction);
        }

        private void EmitConversionExpression(MethodBodyScope scope, BoundConversionExpression node)
        {
            TypeSymbol fromType = node.Expression.Type;
            TypeSymbol toType = node.Type;

            if (node.Expression.Kind == BoundNodeKind.BoundNullExpression && toType is PointerTypeSymbol)
            {
                scope.IL.Emit(OpCodes.Ldc_I4_0);
                scope.IL.Emit(OpCodes.Conv_U);
                return;
            }

            EmitExpression(scope, node.Expression);

            if (toType is PointerTypeSymbol)
            {
                if (fromType == TypeSymbol.Null)
                {
                    scope.IL.Emit(OpCodes.Conv_U);
                }

                return;
            }

            if (toType is SliceTypeSymbol sliceTo)
            {
                if (fromType is FixedArrayTypeSymbol || fromType.Name == "array")
                {
                    MethodReference fromArray = GetSliceMethod(sliceTo.ElementType, "FromArray", 1);
                    scope.IL.Emit(OpCodes.Call, fromArray);
                }

                return;
            }

            if (toType == TypeSymbol.String)
            {
                EmitStringConversion(scope, fromType);
            }
            else if (fromType == TypeSymbol.Any || toType == TypeSymbol.Any)
            {
                if (toType == TypeSymbol.Any && IsEmittedAsValueType(fromType))
                {
                    scope.IL.Emit(OpCodes.Box, GetTypeReference(fromType));
                }
                else if (fromType == TypeSymbol.Any && IsEmittedAsValueType(toType))
                {
                    scope.IL.Emit(OpCodes.Unbox_Any, GetTypeReference(toType));
                }
            }
            else if (IsNumericType(fromType) && IsNumericType(toType))
            {
                scope.IL.Emit(NumericConvOpCode(toType));
            }
        }

        /// <summary>
        /// Emits instructions leaving the default value of <paramref name="type"/> on the stack.
        /// </summary>
        private void EmitDefaultValue(MethodBodyScope scope, TypeReference type)
        {
            switch (type.FullName)
            {
                case "System.Void":
                    return;
                case "System.Int32":
                    scope.IL.Emit(OpCodes.Ldc_I4_0);
                    return;
                case "System.Boolean":
                    scope.IL.Emit(OpCodes.Ldc_I4_0);
                    return;
                case "System.String":
                    scope.IL.Emit(OpCodes.Ldnull);
                    return;
                default:
                    if (type is PointerType)
                    {
                        scope.IL.Emit(OpCodes.Ldc_I4_0);
                        scope.IL.Emit(OpCodes.Conv_U);
                    }
                    else if (type.IsValueType)
                    {
                        VariableDefinition local = scope.DeclareTemporary(type);
                        scope.IL.Emit(OpCodes.Ldloca, local);
                        scope.IL.Emit(OpCodes.Initobj, type);
                        scope.IL.Emit(OpCodes.Ldloc, local);
                    }
                    else
                    {
                        scope.IL.Emit(OpCodes.Ldnull);
                    }
                    return;
            }
        }

        private void EmitExpression(MethodBodyScope scope, BoundExpression node)
        {
            switch (node.Kind)
            {
                case BoundNodeKind.BoundLiteralExpression:
                    EmitLiteralExpression(scope, (BoundLiteralExpression)node);
                    break;
                case BoundNodeKind.BoundNullExpression:
                    scope.IL.Emit(OpCodes.Ldnull);
                    break;
                case BoundNodeKind.BoundVariableExpression:
                    EmitVariableExpression(scope, (BoundVariableExpression)node);
                    break;
                case BoundNodeKind.BoundAssignmentExpression:
                    EmitAssignmentExpression(scope, (BoundAssignmentExpression)node);
                    break;
                case BoundNodeKind.BoundUnaryExpression:
                    EmitUnaryExpression(scope, (BoundUnaryExpression)node);
                    break;
                case BoundNodeKind.BoundBinaryExpression:
                    EmitBinaryExpression(scope, (BoundBinaryExpression)node);
                    break;
                case BoundNodeKind.BoundCallExpression:
                    EmitCallExpression(scope, (BoundCallExpression)node);
                    break;
                case BoundNodeKind.BoundConversionExpression:
                    EmitConversionExpression(scope, (BoundConversionExpression)node);
                    break;
                case BoundNodeKind.BoundArrayExpression:
                    EmitArrayExpression(scope, (BoundArrayExpression)node);
                    break;
                case BoundNodeKind.BoundArrayRepeatExpression:
                    EmitArrayRepeatExpression(scope, (BoundArrayRepeatExpression)node);
                    break;
                case BoundNodeKind.BoundSliceExpression:
                    EmitSliceExpression(scope, (BoundSliceExpression)node);
                    break;
                case BoundNodeKind.BoundLengthExpression:
                    EmitLengthExpression(scope, (BoundLengthExpression)node);
                    break;
                case BoundNodeKind.BoundHashExpression:
                    EmitHashExpression(scope, (BoundHashExpression)node);
                    break;
                case BoundNodeKind.BoundMapExpression:
                    EmitMapExpression(scope, (BoundMapExpression)node);
                    break;
                case BoundNodeKind.BoundIndexExpression:
                    EmitIndexExpression(scope, (BoundIndexExpression)node);
                    break;
                case BoundNodeKind.BoundIndexAssignmentExpression:
                    EmitIndexAssignmentExpression(scope, (BoundIndexAssignmentExpression)node);
                    break;
                case BoundNodeKind.BoundStructCreationExpression:
                    EmitStructCreationExpression(scope, (BoundStructCreationExpression)node);
                    break;
                case BoundNodeKind.BoundFieldAccessExpression:
                    EmitFieldAccessExpression(scope, (BoundFieldAccessExpression)node);
                    break;
                case BoundNodeKind.BoundFieldAssignmentExpression:
                    EmitFieldAssignmentExpression(scope, (BoundFieldAssignmentExpression)node);
                    break;
                case BoundNodeKind.BoundCastExpression:
                    EmitCastExpression(scope, (BoundCastExpression)node);
                    break;
                case BoundNodeKind.BoundArrayNewExpression:
                    EmitArrayNewExpression(scope, (BoundArrayNewExpression)node);
                    break;
                case BoundNodeKind.BoundSliceAllocExpression:
                    EmitSliceAllocExpression(scope, (BoundSliceAllocExpression)node);
                    break;
                case BoundNodeKind.BoundEnumMemberExpression:
                    scope.IL.Emit(OpCodes.Ldc_I4, ((BoundEnumMemberExpression)node).Member.Value);
                    break;
                case BoundNodeKind.BoundFunctionReference:
                    EmitFunctionReference(scope, (BoundFunctionReference)node);
                    break;
                case BoundNodeKind.BoundIndirectCallExpression:
                    EmitIndirectCallExpression(scope, (BoundIndirectCallExpression)node);
                    break;
                case BoundNodeKind.BoundAddressOfExpression:
                    EmitAddressOfExpression(scope, (BoundAddressOfExpression)node);
                    break;
                case BoundNodeKind.BoundDereferenceExpression:
                    EmitDereferenceExpression(scope, (BoundDereferenceExpression)node);
                    break;
                case BoundNodeKind.BoundDereferenceAssignmentExpression:
                    EmitDereferenceAssignmentExpression(scope, (BoundDereferenceAssignmentExpression)node);
                    break;
                case BoundNodeKind.BoundPointerArithmeticExpression:
                    EmitPointerArithmeticExpression(scope, (BoundPointerArithmeticExpression)node);
                    break;
                case BoundNodeKind.BoundAllegrexIntrinsicExpression:
                    EmitAllegrexIntrinsicExpression(scope, (BoundAllegrexIntrinsicExpression)node);
                    break;
                default:
                    throw new NotSupportedException($"Unexpected node kind {node.Kind}");
            }
        }

        private void EmitDereferenceAssignmentExpression(MethodBodyScope scope, BoundDereferenceAssignmentExpression node)
        {
            TypeSymbol elementType = node.PointerType.ElementType;
            TypeReference elementTypeRef = GetTypeReference(elementType);
            VariableDefinition temp = scope.DeclareTemporary(elementTypeRef);

            EmitExpression(scope, node.Pointer);
            EmitExpressionForDestination(scope, node.Value, elementType);
            scope.IL.Emit(OpCodes.Dup);
            scope.IL.Emit(OpCodes.Stloc, temp);
            EmitStindForType(scope, elementType);
            scope.IL.Emit(OpCodes.Ldloc, temp);
        }

        private void EmitDereferenceExpression(MethodBodyScope scope, BoundDereferenceExpression node)
        {
            EmitExpression(scope, node.Operand);
            EmitLdindForType(scope, node.PointerType.ElementType);
        }

        private void EmitExternFunctionDeclaration(FunctionSymbol function)
        {
            TypeReference returnType = GetTypeReference(function.Type);
            AttributeData? externAttr = function.Attributes.FirstOrDefault(static a => string.Equals(a.Name, "extern", StringComparison.Ordinal));
            AttributeData? pspImportAttr = function.Attributes.FirstOrDefault(static a => string.Equals(a.Name, "psp_import", StringComparison.Ordinal));

            if (externAttr is not null)
            {
                string libName = externAttr.GetStringArgument("lib", 0) ?? "";
                string entryPoint = externAttr.GetStringArgument("symbol") ?? function.Name;
                string abi = externAttr.GetStringArgument("abi") ?? "c";

                PInvokeAttributes pinvokeAttributes = PInvokeAttributes.CharSetAnsi;
                if (string.Equals(abi, "stdcall", StringComparison.Ordinal))
                {
                    pinvokeAttributes |= PInvokeAttributes.CallConvStdCall;
                }
                else if (string.Equals(abi, "winapi", StringComparison.Ordinal))
                {
                    pinvokeAttributes |= PInvokeAttributes.CallConvWinapi;
                }
                else
                {
                    pinvokeAttributes |= PInvokeAttributes.CallConvCdecl;
                }

                ModuleReference moduleRef = GetOrAddModuleReference(libName);
                MethodDefinition pinvokeMethod = new MethodDefinition(
                    function.Name,
                    CecilMethodAttributes.Static | CecilMethodAttributes.Public | CecilMethodAttributes.PInvokeImpl | CecilMethodAttributes.HideBySig,
                    returnType);
                pinvokeMethod.ImplAttributes = MethodImplAttributes.PreserveSig;
                pinvokeMethod.PInvokeInfo = new PInvokeInfo(pinvokeAttributes, entryPoint, moduleRef);

                foreach (ParameterSymbol parameter in function.Parameters)
                {
                    TypeReference parameterType = GetTypeReference(parameter.Type);
                    pinvokeMethod.Parameters.Add(new ParameterDefinition(parameter.Name, CecilParameterAttributes.None, parameterType));
                }

                ProgramType.Methods.Add(pinvokeMethod);
                _methods.Add(function, pinvokeMethod);
                return;
            }

            MethodDefinition stubMethod = new MethodDefinition(
                function.Name,
                CecilMethodAttributes.Static | CecilMethodAttributes.Public | CecilMethodAttributes.HideBySig,
                returnType);

            foreach (ParameterSymbol parameter in function.Parameters)
            {
                TypeReference parameterType = GetTypeReference(parameter.Type);
                stubMethod.Parameters.Add(new ParameterDefinition(parameter.Name, CecilParameterAttributes.None, parameterType));
            }

            ProgramType.Methods.Add(stubMethod);
            _methods.Add(function, stubMethod);

            string moduleName = pspImportAttr?.GetStringArgument("module") ?? "unknown";
            string message = $"PSP NID import '{function.Name}' (module '{moduleName}') is only available on PSP targets.";
            MethodReference? pnseCtor = ResolveMethod("System.PlatformNotSupportedException", ".ctor", stringArray);
            ILProcessor il = stubMethod.Body.GetILProcessor();

            if (pnseCtor is not null)
            {
                il.Emit(OpCodes.Ldstr, message);
                il.Emit(OpCodes.Newobj, pnseCtor);
                il.Emit(OpCodes.Throw);
            }
            else
            {
                MethodReference fallbackCtor = ResolveMethod("System.Exception", ".ctor", stringArray)
                    ?? ResolveMethod("System.Exception", ".ctor", [])!;
                if (fallbackCtor.Parameters.Count == 1)
                {
                    il.Emit(OpCodes.Ldstr, message);
                }

                il.Emit(OpCodes.Newobj, fallbackCtor);
                il.Emit(OpCodes.Throw);
            }
        }

        private void EmitExpressionStatement(MethodBodyScope scope, BoundExpressionStatement node)
        {
            EmitExpression(scope, node.Expression);

            if (node.Expression.Type != TypeSymbol.Void)
            {
                scope.IL.Emit(OpCodes.Pop);
            }
        }

        private void EmitFieldAccessExpression(MethodBodyScope scope, BoundFieldAccessExpression node)
        {
            EmitExpression(scope, node.Expression);

            StructSymbol structSymbol = (StructSymbol)node.Expression.Type;
            TypeDefinition typeDef = ResolveStructDefinition(structSymbol);
            TypeReference typeRef = _assemblyDefinition.MainModule.ImportReference(typeDef);
            TypeReference fieldType = GetTypeReference(node.Field.Type);
            FieldReference fieldRef = new FieldReference(node.FieldName, fieldType);
            fieldRef.DeclaringType = typeRef;

            scope.IL.Emit(OpCodes.Ldfld, fieldRef);

            if (node.Type == TypeSymbol.Any && fieldType.IsValueType)
            {
                scope.IL.Emit(OpCodes.Box, fieldType);
            }
        }

        private void EmitFieldAssignmentExpression(MethodBodyScope scope, BoundFieldAssignmentExpression node)
        {
            StructSymbol structSymbol = (StructSymbol)node.Expression.Type;
            TypeDefinition typeDef = ResolveStructDefinition(structSymbol);
            TypeReference typeRef = _assemblyDefinition.MainModule.ImportReference(typeDef);
            TypeReference fieldType = GetTypeReference(node.Field.Type);
            FieldReference fieldRef = new FieldReference(node.FieldName, fieldType);
            fieldRef.DeclaringType = typeRef;

            // A struct is a value type, so the receiver has to be an *address*. Pushing it by
            // value and storing into that — which is what this did for everything except a bare
            // local or parameter — writes into a copy on the evaluation stack that is then
            // thrown away. `arr[i].f = x` and `a.b.c = x` both compiled and silently did nothing.
            if (!TryEmitStructAddress(scope, node.Expression))
            {
                _diagnostics.ReportCannotAssignToTemporaryStructField(node.FieldName);
                return;
            }

            EmitExpressionForDestination(scope, node.Value, node.Field.Type);

            // The assignment is an expression, so the assigned value has to be left behind. It is
            // stashed rather than duplicated under the address, because stfld wants the value on
            // top of the receiver and a dup would put it in the wrong order.
            scope.IL.Emit(OpCodes.Dup);
            VariableDefinition assignedValue = scope.DeclareTemporary(fieldType);
            scope.IL.Emit(OpCodes.Stloc, assignedValue);

            scope.IL.Emit(OpCodes.Stfld, fieldRef);
            scope.IL.Emit(OpCodes.Ldloc, assignedValue);
        }

        private void EmitFunctionBody(FunctionSymbol function, BoundBlockStatement body)
        {
            MethodDefinition method = _methods[function];

            // All per-method state lives in the scope, so nothing has to be reset between bodies
            // and emitting one body cannot disturb another.
            MethodBodyScope scope = new MethodBodyScope(method);

            foreach (BoundStatement statement in body.Statements)
            {
                EmitStatement(scope, statement);
            }

            // A body whose every path returns (e.g. an if/elif chain where each branch returns)
            // still ends with the chain's end label, so the last instruction is a nop rather than
            // a ret. Falling off the end of a non-void method is invalid IL, so close the body
            // explicitly unless the last instruction already returns.
            Instruction? lastInstruction = method.Body.Instructions.Count > 0
                ? method.Body.Instructions[^1]
                : null;

            if (lastInstruction is null || lastInstruction.OpCode.Code != Code.Ret)
            {
                if (method.ReturnType.FullName == "System.Void")
                {
                    scope.IL.Emit(OpCodes.Ret);
                }
                else
                {
                    // Non-void: push the type's default value so the stack is balanced at ret.
                    EmitDefaultValue(scope, method.ReturnType);
                    scope.IL.Emit(OpCodes.Ret);
                }
            }

            scope.PatchBranches();

            method.Body.OptimizeMacros();
        }

        private void EmitFunctionDeclaration(FunctionSymbol function)
        {
            TypeReference functionType = GetTypeReference(function.Type);

            MethodDefinition method = new MethodDefinition(function.Name, CecilMethodAttributes.Static | CecilMethodAttributes.Public, functionType);

            if (function.GetAttribute("inline") is { } inlineAttribute)
            {
                string? mode = inlineAttribute.GetStringArgument("mode", positionalIndex: 0);
                method.ImplAttributes |= string.Equals(mode, "never", StringComparison.Ordinal)
                    ? MethodImplAttributes.NoInlining
                    : MethodImplAttributes.AggressiveInlining;
            }
            else if (function.HasAttribute("noinline"))
            {
                method.ImplAttributes |= MethodImplAttributes.NoInlining;
            }

            foreach (ParameterSymbol parameter in function.Parameters)
            {
                TypeReference parameterType = GetTypeReference(parameter.Type);

                CecilParameterAttributes parameterAttributes = CecilParameterAttributes.None;

                ParameterDefinition parameterDefinition = new ParameterDefinition(parameter.Name, parameterAttributes, parameterType);

                method.Parameters.Add(parameterDefinition);
            }

            ProgramType.Methods.Add(method);

            _methods.Add(function, method);

        }

        /// <summary>
        /// Emits a function used as a value, as a delegate over a null target.
        /// </summary>
        /// <remarks>
        /// <c>ldnull</c> is the delegate's target, and it is what makes function values free of a
        /// garbage collector's involvement in the C and PSP backends: nothing is captured, so there
        /// is no object for the delegate to keep alive. Every referenced function is a static
        /// method already in <c>_methods</c>, because methods are declared in a pass before any
        /// body is emitted.
        /// </remarks>
        private void EmitFunctionReference(MethodBodyScope scope, BoundFunctionReference node)
        {
            TypeReference delegateType = GetTypeReference(node.Type);
            MethodReference constructor = _references.GetGenericMethod(delegateType, ".ctor", 2);

            scope.IL.Emit(OpCodes.Ldnull);
            scope.IL.Emit(OpCodes.Ldftn, _methods[node.Function]);
            scope.IL.Emit(OpCodes.Newobj, constructor);
        }

        /// <summary>
        /// Declares one static field on <c>Program</c> per <c>global</c> variable.
        /// </summary>
        /// <remarks>
        /// These are the assembly's first static fields — everything else in a compiled program
        /// lives in locals or parameters. Globals are the exception because their lifetime is the
        /// whole program, not one call.
        /// </remarks>
        private void EmitGlobalFields(ImmutableArray<VariableSymbol> globalVariables)
        {
            foreach (VariableSymbol variable in globalVariables)
            {
                TypeReference fieldType = GetTypeReference(variable.Type);

                FieldDefinition field = new FieldDefinition(
                    variable.Name,
                    FieldAttributes.Static | FieldAttributes.Public,
                    fieldType);

                ProgramType.Fields.Add(field);

                _globalFields[variable] = field;
            }
        }

        /// <summary>
        /// Emits the synthetic <c>__GlobalsInit</c> method that runs every
        /// <c>global</c> initializer, and wires up library initialization.
        /// </summary>
        /// <remarks>
        /// For executables the entry point calls this before user code. For libraries there is no
        /// entry point, so a static constructor on <c>Program</c> runs it on first use instead —
        /// the CLR guarantees a type's cctor executes before its members are touched.
        /// </remarks>
        private void EmitGlobalsInitMethod(BoundProgram program)
        {
            FunctionSymbol? initFunction = program.Functions.Keys.FirstOrDefault(f => f.Name == SyntheticNames.GlobalsInit);

            if (initFunction is null || !program.Functions.TryGetValue(initFunction, out BoundBlockStatement? body))
            {
                return;
            }

            TypeReference voidType = GetTypeReference(TypeSymbol.Void);

            MethodDefinition initMethod = new MethodDefinition(SyntheticNames.GlobalsInit,
                CecilMethodAttributes.Static | CecilMethodAttributes.Public,
                voidType);

            ProgramType.Methods.Add(initMethod);
            _methods[initFunction] = initMethod;

            MethodBodyScope scope = new MethodBodyScope(initMethod);

            foreach (BoundStatement statement in body.Statements)
            {
                EmitStatement(scope, statement);
            }

            scope.IL.Emit(OpCodes.Ret);

            scope.PatchBranches();
            initMethod.Body.OptimizeMacros();

            // A library has no entry point to call __GlobalsInit from, so hook it into the type's
            // static constructor. The CLR runs it exactly once, before any member of Program.
            if (program.MainFunction is null)
            {
                EmitLibraryStaticConstructor(initMethod);
            }
        }

        private void EmitGotoStatement(MethodBodyScope scope, BoundGotoStatement node)
        {
            // Create a placeholder instruction - we'll fixup the target later
            Instruction instruction = scope.IL.Create(OpCodes.Br, Instruction.Create(OpCodes.Nop));
            scope.IL.Append(instruction);
            scope.RecordFixup(node.BoundLabel, instruction);
        }

        private void EmitIndexAssignmentExpression(MethodBodyScope scope, BoundIndexAssignmentExpression node)
        {
            if (node.LHS.Type is PointerTypeSymbol pointerType)
            {
                EmitPointerOffset(scope, node.LHS, node.Index, isSubtract: false, pointerType.ElementType);
                EmitExpressionForDestination(scope, node.RHS, pointerType.ElementType);
                EmitStindForType(scope, pointerType.ElementType);
                scope.IL.Emit(OpCodes.Ldnull);
                return;
            }

            if (node.LHS.Type is SliceTypeSymbol sliceType)
            {
                EmitExpression(scope, node.LHS);
                EmitExpression(scope, node.Index);
                EmitExpressionForDestination(scope, node.RHS, sliceType.ElementType);
                MethodReference setMethod = GetSliceMethod(sliceType.ElementType, "Set", 3);
                scope.IL.Emit(OpCodes.Call, setMethod);
                scope.IL.Emit(OpCodes.Ldnull);
                return;
            }

            if (node.LHS.Type is FixedArrayTypeSymbol || node.LHS.Type.Name == "array")
            {
                TypeSymbol elementSymbol = node.LHS.Type is FixedArrayTypeSymbol fa
                    ? fa.ElementType
                    : (node.LHS.Type.TypeArguments.Length > 0 ? node.LHS.Type.TypeArguments[0] : TypeSymbol.Any);
                TypeReference elementTypeRef = GetTypeReference(elementSymbol);
                EmitExpression(scope, node.LHS);
                EmitExpression(scope, node.Index);
                EmitExpressionForDestination(scope, node.RHS, elementSymbol);
                EmitStelemForType(scope, elementTypeRef);
                // stelem is void; push null as dummy return value
                scope.IL.Emit(OpCodes.Ldnull);
            }
            else
            {
                EmitExpression(scope, node.LHS);
                EmitExpression(scope, node.Index);
                EmitExpression(scope, node.RHS);
                TypeReference collectionType = GetTypeReference(node.LHS.Type);
                MethodReference setMethod = GetGenericMethod(collectionType, "set_Item", 2);
                scope.IL.Emit(OpCodes.Callvirt, setMethod);
                scope.IL.Emit(OpCodes.Ldnull);
            }
        }

        private void EmitIndexExpression(MethodBodyScope scope, BoundIndexExpression node)
        {
            if (node.Expression.Type is PointerTypeSymbol pointerType)
            {
                EmitPointerOffset(scope, node.Expression, node.Index, isSubtract: false, pointerType.ElementType);
                EmitLdindForType(scope, pointerType.ElementType);
                return;
            }

            EmitExpression(scope, node.Expression);
            EmitExpression(scope, node.Index);

            if (node.Expression.Type is SliceTypeSymbol sliceType)
            {
                MethodReference getMethod = GetSliceMethod(sliceType.ElementType, "Get", 2);
                scope.IL.Emit(OpCodes.Call, getMethod);
                return;
            }

            if (node.Expression.Type is FixedArrayTypeSymbol || node.Expression.Type.Name == "array")
            {
                TypeReference elementTypeRef = node.Expression.Type.TypeArguments.Length > 0
                    ? GetTypeReference(node.Expression.Type.TypeArguments[0])
                    : GetCachedType("System.Object");
                EmitLdelemForType(scope, elementTypeRef);
            }
            else
            {
                TypeReference collectionType = GetTypeReference(node.Expression.Type);
                MethodReference getMethod = GetGenericMethod(collectionType, "get_Item", 1);
                scope.IL.Emit(OpCodes.Callvirt, getMethod);
            }
        }

        private void EmitHashExpression(MethodBodyScope scope, BoundHashExpression node)
        {
            EmitExpression(scope, node.Operand);

            (string methodName, string paramType) = node.ValueType switch
            {
                _ when node.ValueType == TypeSymbol.String => ("HashString", "System.String"),
                _ when node.ValueType == TypeSymbol.Bool => ("HashBool", "System.Boolean"),
                _ when node.ValueType == TypeSymbol.Char => ("HashChar", "System.Char"),
                _ when node.ValueType == TypeSymbol.UInt32 => ("HashUInt", "System.UInt32"),
                _ when node.ValueType == TypeSymbol.Int64 => ("HashLong", "System.Int64"),
                _ when node.ValueType == TypeSymbol.UInt64 => ("HashULong", "System.UInt64"),
                _ when node.ValueType == TypeSymbol.Float32 => ("HashFloat32", "System.Single"),
                _ when node.ValueType == TypeSymbol.Float64 || node.ValueType == TypeSymbol.Float => ("HashFloat64", "System.Double"),
                _ => ("HashInt", "System.Int32"),
            };

            MethodReference? hashMethod = ResolveMethod(RuntimeLibrary.HashOps, methodName, [paramType]);
            if (hashMethod is not null)
            {
                scope.IL.Emit(OpCodes.Call, hashMethod);
            }
        }

        private void EmitLengthExpression(MethodBodyScope scope, BoundLengthExpression node)
        {
            if (node.Target.Type is FixedArrayTypeSymbol fixedArray)
            {
                EmitExpression(scope, node.Target);
                scope.IL.Emit(OpCodes.Pop);
                scope.IL.Emit(OpCodes.Ldc_I4, fixedArray.Length);
                return;
            }

            if (node.Target.Type is SliceTypeSymbol sliceType)
            {
                EmitExpression(scope, node.Target);
                MethodReference getLen = GetSliceMethod(sliceType.ElementType, "GetLength", 1);
                scope.IL.Emit(OpCodes.Call, getLen);
                return;
            }

            EmitExpression(scope, node.Target);
            scope.IL.Emit(OpCodes.Ldlen);
            scope.IL.Emit(OpCodes.Conv_I4);
        }

        private void EmitSliceAllocExpression(MethodBodyScope scope, BoundSliceAllocExpression node)
        {
            TypeReference elementTypeRef = GetTypeReference(node.ElementType);
            EmitExpression(scope, node.SizeExpression);
            scope.IL.Emit(OpCodes.Newarr, elementTypeRef);
            scope.IL.Emit(OpCodes.Call, GetSliceMethod(node.ElementType, "FromArray", 1));
        }

        private void EmitSliceExpression(MethodBodyScope scope, BoundSliceExpression node)
        {
            EmitExpression(scope, node.Target);
            TypeSymbol elem = node.SliceType.ElementType;

            if (node.Target.Type is SliceTypeSymbol)
            {
                if (node.Start is null && node.End is null)
                {
                    return;
                }

                if (node.Start is not null && node.End is not null)
                {
                    EmitExpression(scope, node.Start);
                    EmitExpression(scope, node.End);
                    scope.IL.Emit(OpCodes.Call, GetSliceMethod(elem, "SubSlice", 3));
                }
                else if (node.Start is not null)
                {
                    EmitExpression(scope, node.Start);
                    scope.IL.Emit(OpCodes.Call, GetSliceMethod(elem, "SubSliceFrom", 2));
                }
                else
                {
                    EmitExpression(scope, node.End!);
                    scope.IL.Emit(OpCodes.Call, GetSliceMethod(elem, "SubSliceTo", 2));
                }

                return;
            }

            if (node.Start is null && node.End is null)
            {
                scope.IL.Emit(OpCodes.Call, GetSliceMethod(elem, "FromArray", 1));
            }
            else if (node.Start is not null && node.End is not null)
            {
                EmitExpression(scope, node.Start);
                EmitExpression(scope, node.End);
                scope.IL.Emit(OpCodes.Call, GetSliceMethod(elem, "FromArrayRange", 3));
            }
            else if (node.Start is not null)
            {
                EmitExpression(scope, node.Start);
                scope.IL.Emit(OpCodes.Call, GetSliceMethod(elem, "FromArrayFrom", 2));
            }
            else
            {
                EmitExpression(scope, node.End!);
                scope.IL.Emit(OpCodes.Call, GetSliceMethod(elem, "FromArrayTo", 2));
            }
        }

        private void EmitExpressionForDestination(MethodBodyScope scope, BoundExpression expr, TypeSymbol destinationType)
        {
            EmitExpression(scope, expr);

            if (destinationType is FixedArrayTypeSymbol fixedDest
                && expr is not (BoundArrayExpression or BoundArrayRepeatExpression))
            {
                scope.IL.Emit(OpCodes.Ldc_I4, fixedDest.Length);
                MethodReference cloneMethod = GetSliceMethod(fixedDest.ElementType, "CloneFixed", 2);
                scope.IL.Emit(OpCodes.Call, cloneMethod);
            }
        }

        private MethodReference GetSliceMethod(TypeSymbol elementType, string methodName, int parameterCount)
        {
            TypeReference sliceInstanceType = GetTypeReference(new SliceTypeSymbol(elementType, false));

            return GetGenericMethod(sliceInstanceType, methodName, parameterCount);
        }

        /// <summary>
        /// Emits a call through a function value: push the delegate, push the arguments, then
        /// <c>Invoke</c>.
        /// </summary>
        private void EmitIndirectCallExpression(MethodBodyScope scope, BoundIndirectCallExpression node)
        {
            EmitExpression(scope, node.Target);

            for (int i = 0; i < node.Arguments.Length; i++)
            {
                BoundExpression argument = node.Arguments[i];
                TypeSymbol destType = i < node.FunctionType.ParameterTypes.Length
                    ? node.FunctionType.ParameterTypes[i]
                    : argument.Type;
                EmitExpressionForDestination(scope, argument, destType);
            }

            TypeReference delegateType = GetTypeReference(node.FunctionType);
            MethodReference invoke = _references.GetGenericMethod(delegateType, "Invoke", node.Arguments.Length);

            scope.IL.Emit(OpCodes.Callvirt, invoke);
        }

        private void EmitLabelStatement(MethodBodyScope scope, BoundLabelStatement node)
        {
            Instruction instruction = scope.IL.Create(OpCodes.Nop);
            scope.IL.Append(instruction);
            scope.MarkLabel(node.BoundLabel, instruction);
        }

        private void EmitLdelemForType(MethodBodyScope scope, TypeReference elementType)
        {
            switch (elementType.FullName)
            {
                case "System.Boolean":
                case "System.Int32":
                    scope.IL.Emit(OpCodes.Ldelem_I4); break;
                case "System.UInt32":
                    scope.IL.Emit(OpCodes.Ldelem_U4); break;
                case "System.Byte":
                    scope.IL.Emit(OpCodes.Ldelem_U1); break;
                case "System.SByte":
                    scope.IL.Emit(OpCodes.Ldelem_I1); break;
                case "System.Int16":
                    scope.IL.Emit(OpCodes.Ldelem_I2); break;
                case "System.UInt16":
                case "System.Char":
                    scope.IL.Emit(OpCodes.Ldelem_U2); break;
                case "System.Int64":
                    scope.IL.Emit(OpCodes.Ldelem_I8); break;
                case "System.UInt64":
                    scope.IL.Emit(OpCodes.Ldelem_I8); break; // CLR has no Ldelem_U8; use I8 (same bits)
                case "System.Single":
                    scope.IL.Emit(OpCodes.Ldelem_R4); break;
                case "System.Double":
                    scope.IL.Emit(OpCodes.Ldelem_R8); break;
                default:
                    // See EmitStelemForType: ldelem.ref is invalid for a value-type element.
                    if (IsValueTypeElement(elementType))
                    {
                        scope.IL.Emit(OpCodes.Ldelem_Any, elementType);
                    }
                    else
                    {
                        scope.IL.Emit(OpCodes.Ldelem_Ref);
                    }
                    break;
            }
        }

        /// <summary>
        /// Emits a static constructor on <c>Program</c> that calls <paramref name="initMethod"/>.
        /// </summary>
        private void EmitLibraryStaticConstructor(MethodDefinition initMethod)
        {
            TypeReference voidType = GetTypeReference(TypeSymbol.Void);

            MethodDefinition cctor = new MethodDefinition(".cctor",
                CecilMethodAttributes.Static | CecilMethodAttributes.Private,
                voidType);

            MethodBodyScope scope = new MethodBodyScope(cctor);

            scope.IL.Emit(OpCodes.Call, initMethod);
            scope.IL.Emit(OpCodes.Ret);

            cctor.Body.InitLocals = true;
            cctor.Body.OptimizeMacros();
            ProgramType.Methods.Add(cctor);
        }

        private void EmitLiteralExpression(MethodBodyScope scope, BoundLiteralExpression node)
        {
            if (node.Type == TypeSymbol.Bool)
            {
                bool value = (bool)node.Value;

                OpCode instruction = value ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0;

                scope.IL.Emit(instruction);
            }
            else if (node.Type == TypeSymbol.Int
            || node.Type == TypeSymbol.UInt32
            || node.Type == TypeSymbol.Int16
            || node.Type == TypeSymbol.UInt16
            || node.Type == TypeSymbol.UInt8
            || node.Type == TypeSymbol.Char)
            {
                // A char rides the stack in int32 form, as everything narrower than int32 does.
                int value = node.Value is char ch
                    ? ch
                    : node.Value is uint u32
                        ? unchecked((int)u32)
                        : Convert.ToInt32(node.Value);

                scope.IL.Emit(OpCodes.Ldc_I4, value);
            }
            else if (node.Type == TypeSymbol.Int8)//Chosen the more efficient instruction
            {
                sbyte value = (sbyte)node.Value;

                scope.IL.Emit(OpCodes.Ldc_I4_S, value);
            }
            else if (node.Type == TypeSymbol.Int64
            || node.Type == TypeSymbol.UInt64)
            {
                long value = node.Value is ulong u64
                    ? unchecked((long)u64)
                    : Convert.ToInt64(node.Value);

                scope.IL.Emit(OpCodes.Ldc_I8, value);
            }
            else if (node.Type == TypeSymbol.Float32)
            {
                scope.IL.Emit(OpCodes.Ldc_R4, (float)node.Value);
            }
            else if (node.Type == TypeSymbol.Float64 || node.Type == TypeSymbol.Float)
            {
                scope.IL.Emit(OpCodes.Ldc_R8, (double)node.Value);
            }
            else if (node.Type == TypeSymbol.String)
            {
                string value = (string)node.Value;

                scope.IL.Emit(OpCodes.Ldstr, value);
            }
            else
            {
                throw new NotImplementedException($"Unexpected literal type: {node.Type}");
            }
        }

        private void EmitMapExpression(MethodBodyScope scope, BoundMapExpression node)
        {
            TypeReference mapType = GetTypeReference(node.Type);
            MethodReference constructor = GetGenericMethod(mapType, ".ctor", 0);
            MethodReference addMethod = GetGenericMethod(mapType, "Add", 2);

            scope.IL.Emit(OpCodes.Newobj, constructor);
            foreach ((BoundExpression Key, BoundExpression Value) entry in node.Entries)
            {
                scope.IL.Emit(OpCodes.Dup);
                EmitExpression(scope, entry.Key);
                EmitExpression(scope, entry.Value);
                scope.IL.Emit(OpCodes.Callvirt, addMethod);
            }
        }

        /// <summary>
        /// Emits a <c>print</c> call, choosing an overload that does not box.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <c>print</c> declares its parameter as <c>any</c>, so the binder wraps every argument
        /// in a conversion to <see cref="object"/>. Emitting that conversion literally boxes each
        /// value. Looking through it recovers the static type, which was never actually lost, and
        /// lets a typed <c>Output.Write</c> overload take the value directly.
        /// </para>
        /// <para>
        /// This mirrors what the C backend has always done — see <c>CEmitter.UnwrapAny</c>, whose
        /// comment describes the same insight.
        /// </para>
        /// </remarks>
        private void EmitPrint(MethodBodyScope scope, BoundExpression argument)
        {
            if (_outputAppendMethod is null)
            {
                throw new InvalidOperationException(
                    "Output infrastructure must be resolved before any call to print().");
            }

            BoundExpression value = RuntimeOverloads.UnwrapConversionToAny(argument);
            string? parameterType = RuntimeOverloads.ParameterTypeFor(value.Type);

            if (parameterType is null)
            {
                // No typed overload — emit the original argument, boxing included, and take the
                // object overload resolved during setup.
                EmitExpression(scope, argument);
                scope.IL.Emit(OpCodes.Call, _outputAppendMethod);

                return;
            }

            MethodReference? write = ResolveMethod(RuntimeLibrary.Output, "Write", [parameterType]);

            if (write is null)
            {
                return;
            }

            EmitExpression(scope, value);
            scope.IL.Emit(OpCodes.Call, write);
        }

        private void EmitReturnStatement(MethodBodyScope scope, BoundReturnStatement node)
        {
            if (node.Expression is not null)
            {
                EmitExpressionForDestination(scope, node.Expression, node.Expression.Type);
            }

            scope.IL.Emit(OpCodes.Ret);
        }

        private void EmitStatement(MethodBodyScope scope, BoundStatement node)
        {
            switch (node.Kind)
            {
                case BoundNodeKind.VariableDeclaration:
                    EmitVariableDeclaration(scope, (BoundVariableDeclaration)node);
                    break;
                case BoundNodeKind.LabelStatement:
                    EmitLabelStatement(scope, (BoundLabelStatement)node);
                    break;
                case BoundNodeKind.GotoStatement:
                    EmitGotoStatement(scope, (BoundGotoStatement)node);
                    break;
                case BoundNodeKind.ConditionalGotoStatement:
                    EmitConditionalGotoStatement(scope, (BoundConditionalGotoStatement)node);
                    break;
                case BoundNodeKind.ReturnStatement:
                    EmitReturnStatement(scope, (BoundReturnStatement)node);
                    break;
                case BoundNodeKind.ExpressionStatement:
                    EmitExpressionStatement(scope, (BoundExpressionStatement)node);
                    break;
                case BoundNodeKind.AsmStatement:
                    _diagnostics.ReportUnsupportedAsmOnBackend(default, ".NET MSIL");
                    break;
                default:
                    throw new Exception($"Unexpected node kind {node.Kind}");
            }
        }

        private void EmitLdindForType(MethodBodyScope scope, TypeSymbol elementType)
        {
            if (elementType == TypeSymbol.Bool || elementType == TypeSymbol.UInt8)
            {
                scope.IL.Emit(OpCodes.Ldind_U1);
            }
            else if (elementType == TypeSymbol.Int8)
            {
                scope.IL.Emit(OpCodes.Ldind_I1);
            }
            else if (elementType == TypeSymbol.Int16)
            {
                scope.IL.Emit(OpCodes.Ldind_I2);
            }
            else if (elementType == TypeSymbol.UInt16 || elementType == TypeSymbol.Char)
            {
                scope.IL.Emit(OpCodes.Ldind_U2);
            }
            else if (elementType == TypeSymbol.Int || elementType is EnumSymbol)
            {
                scope.IL.Emit(OpCodes.Ldind_I4);
            }
            else if (elementType == TypeSymbol.UInt32)
            {
                scope.IL.Emit(OpCodes.Ldind_U4);
            }
            else if (elementType == TypeSymbol.Int64 || elementType == TypeSymbol.UInt64)
            {
                scope.IL.Emit(OpCodes.Ldind_I8);
            }
            else if (elementType == TypeSymbol.Float32)
            {
                scope.IL.Emit(OpCodes.Ldind_R4);
            }
            else if (elementType == TypeSymbol.Float || elementType == TypeSymbol.Float64)
            {
                scope.IL.Emit(OpCodes.Ldind_R8);
            }
            else if (elementType is PointerTypeSymbol)
            {
                scope.IL.Emit(OpCodes.Ldind_I);
            }
            else
            {
                TypeReference typeRef = GetTypeReference(elementType);
                if (typeRef.IsValueType)
                {
                    scope.IL.Emit(OpCodes.Ldobj, typeRef);
                }
                else
                {
                    scope.IL.Emit(OpCodes.Ldind_Ref);
                }
            }
        }

        private void EmitPointerArithmeticExpression(MethodBodyScope scope, BoundPointerArithmeticExpression node)
        {
            EmitPointerOffset(scope, node.Pointer, node.Offset, node.IsSubtract, node.PointerType.ElementType);
        }

        private void EmitPointerOffset(
            MethodBodyScope scope,
            BoundExpression pointer,
            BoundExpression offset,
            bool isSubtract,
            TypeSymbol elementType)
        {
            TypeReference elementTypeRef = GetTypeReference(elementType);

            EmitExpression(scope, pointer);
            EmitExpression(scope, offset);
            scope.IL.Emit(OpCodes.Conv_I);
            scope.IL.Emit(OpCodes.Sizeof, elementTypeRef);
            scope.IL.Emit(OpCodes.Conv_I);
            scope.IL.Emit(OpCodes.Mul);
            scope.IL.Emit(isSubtract ? OpCodes.Sub : OpCodes.Add);
        }

        private void EmitStindForType(MethodBodyScope scope, TypeSymbol elementType)
        {
            if (elementType == TypeSymbol.Bool || elementType == TypeSymbol.Int8 || elementType == TypeSymbol.UInt8)
            {
                scope.IL.Emit(OpCodes.Stind_I1);
            }
            else if (elementType == TypeSymbol.Int16 || elementType == TypeSymbol.UInt16 || elementType == TypeSymbol.Char)
            {
                scope.IL.Emit(OpCodes.Stind_I2);
            }
            else if (elementType == TypeSymbol.Int || elementType == TypeSymbol.UInt32 || elementType is EnumSymbol)
            {
                scope.IL.Emit(OpCodes.Stind_I4);
            }
            else if (elementType == TypeSymbol.Int64 || elementType == TypeSymbol.UInt64)
            {
                scope.IL.Emit(OpCodes.Stind_I8);
            }
            else if (elementType == TypeSymbol.Float32)
            {
                scope.IL.Emit(OpCodes.Stind_R4);
            }
            else if (elementType == TypeSymbol.Float || elementType == TypeSymbol.Float64)
            {
                scope.IL.Emit(OpCodes.Stind_R8);
            }
            else if (elementType is PointerTypeSymbol)
            {
                scope.IL.Emit(OpCodes.Stind_I);
            }
            else
            {
                TypeReference typeRef = GetTypeReference(elementType);
                if (typeRef.IsValueType)
                {
                    scope.IL.Emit(OpCodes.Stobj, typeRef);
                }
                else
                {
                    scope.IL.Emit(OpCodes.Stind_Ref);
                }
            }
        }

        private ModuleReference GetOrAddModuleReference(string moduleName)
        {
            if (_moduleReferences.TryGetValue(moduleName, out ModuleReference? existing))
            {
                return existing;
            }

            ModuleReference created = new ModuleReference(moduleName);
            _assemblyDefinition.MainModule.ModuleReferences.Add(created);
            _moduleReferences[moduleName] = created;

            return created;
        }

        private void EmitStelemForType(MethodBodyScope scope, TypeReference elementType)
        {
            switch (elementType.FullName)
            {
                case "System.Boolean":
                case "System.Int32":
                case "System.UInt32":
                    scope.IL.Emit(OpCodes.Stelem_I4); break;
                case "System.Byte":
                case "System.SByte":
                    scope.IL.Emit(OpCodes.Stelem_I1); break;
                case "System.Int16":
                case "System.UInt16":
                case "System.Char":
                    scope.IL.Emit(OpCodes.Stelem_I2); break;
                case "System.Int64":
                case "System.UInt64":
                    scope.IL.Emit(OpCodes.Stelem_I8); break;
                case "System.Single":
                    scope.IL.Emit(OpCodes.Stelem_R4); break;
                case "System.Double":
                    scope.IL.Emit(OpCodes.Stelem_R8); break;
                default:
                    // stelem.ref stores an *object reference* and is invalid for a value type.
                    // Using it for a struct element produced IL that passed every check the
                    // compiler makes — the evaluation stack stays balanced, so
                    // AssemblyValidityTests could not see it — and then killed the runtime with
                    // "Internal CLR error" the first time the JIT reached the method.
                    if (IsValueTypeElement(elementType))
                    {
                        scope.IL.Emit(OpCodes.Stelem_Any, elementType);
                    }
                    else
                    {
                        scope.IL.Emit(OpCodes.Stelem_Ref);
                    }
                    break;
            }
        }

        /// <summary>
        /// Converts the value on top of the stack to a string, without boxing where possible.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <c>string(x)</c> used to compile to <c>box</c> plus a virtual
        /// <c>Object::ToString()</c>, allocating once per conversion. That was 72% of all boxing
        /// in the compiled corpus and a per-iteration allocation in any loop that formats a
        /// number, even though the operand's type is statically known right here.
        /// </para>
        /// <para>
        /// Each overload calls the same <c>ToString()</c> the virtual dispatch would have
        /// reached, so the resulting text is unchanged.
        /// </para>
        /// </remarks>
        private void EmitStringConversion(MethodBodyScope scope, TypeSymbol fromType)
        {
            if (fromType == TypeSymbol.String)
            {
                return;
            }

            string? parameterType = RuntimeOverloads.ParameterTypeFor(fromType);

            // A struct or anything else without a dedicated overload still goes through object.
            if (parameterType is null)
            {
                if (IsEmittedAsValueType(fromType))
                {
                    scope.IL.Emit(OpCodes.Box, GetTypeReference(fromType));
                }

                parameterType = "System.Object";
            }

            MethodReference? from = ResolveMethod(RuntimeLibrary.StringOps, "From", [parameterType]);

            if (from is null)
            {
                // ResolveMethod reported the failure; emitting a partial sequence here would
                // leave the operand stranded on the stack.
                return;
            }

            scope.IL.Emit(OpCodes.Call, from);
        }

        private void EmitStructCreationExpression(MethodBodyScope scope, BoundStructCreationExpression node)
        {
            StructSymbol structSymbol = node.StructType;
            TypeDefinition typeDef = ResolveStructDefinition(structSymbol);
            TypeReference typeRef = _assemblyDefinition.MainModule.ImportReference(typeDef);

            // A class is allocated and initialised through the reference on the stack; a struct is
            // built in place in a temporary, because a value type has no allocation to speak of and
            // `stfld` needs its address.
            bool isReference = !typeRef.IsValueType;
            VariableDefinition? localVar = null;

            if (isReference)
            {
                scope.IL.Emit(OpCodes.Newobj,
                    _assemblyDefinition.MainModule.ImportReference(TypeEmitter.GetDefaultConstructor(typeDef)));
            }
            else
            {
                localVar = scope.DeclareTemporary(typeRef);
            }

            foreach (StructField field in structSymbol.Fields)
            {
                if (isReference)
                {
                    scope.IL.Emit(OpCodes.Dup);
                }
                else
                {
                    scope.IL.Emit(OpCodes.Ldloca, localVar);
                }

                int fieldIndex = structSymbol.Fields.IndexOf(field);
                BoundExpression fieldValue = node.FieldValues[fieldIndex];
                EmitExpressionForDestination(scope, fieldValue, field.Type);

                TypeReference fieldType = GetTypeReference(field.Type);

                // Box only when storing a value type into an `any` field, which is
                // System.Object at the IL level. The condition here used to be inverted —
                // `field.Type != any && !fieldType.IsValueType` — which boxed *reference* types
                // into non-`any` fields, emitting `box string` and `box Object[]`.
                if (field.Type == TypeSymbol.Any && GetTypeReference(fieldValue.Type).IsValueType)
                {
                    scope.IL.Emit(OpCodes.Box, GetTypeReference(fieldValue.Type));
                }

                FieldReference fieldRef = new FieldReference(field.Name, fieldType);
                fieldRef.DeclaringType = typeRef;
                scope.IL.Emit(OpCodes.Stfld, fieldRef);
            }

            // The reference is already on the stack, left there by `newobj` and preserved by the
            // `dup` before each field store.
            if (!isReference)
            {
                scope.IL.Emit(OpCodes.Ldloc, localVar);
            }
        }

        private void EmitSyntheticMainMethod(BoundProgram program)
        {
            // Find the __UserMain function
            FunctionSymbol? userMainFunction = program.Functions.Keys.FirstOrDefault(f => f.Name == SyntheticNames.UserMain);
            if (userMainFunction is null)
            {
                return;
            }

            TypeReference voidType = GetTypeReference(TypeSymbol.Void);
            TypeReference? stringType = ResolveType("System.String");
            ArrayType? stringArrayType = stringType?.MakeArrayType();

            // Create __Main(string[] args) method
            MethodDefinition mainMethod = new MethodDefinition(SyntheticNames.Main,
                CecilMethodAttributes.Static | CecilMethodAttributes.Public,
                voidType);

            // Add string[] args parameter
            mainMethod.Parameters.Add(new ParameterDefinition("args",
                CecilParameterAttributes.None,
                stringArrayType));

            MethodBodyScope scope = new MethodBodyScope(mainMethod);

            // 1. Start the runtime's output buffer
            scope.IL.Emit(OpCodes.Call, _outputInitMethod);

            // 2. Run global initializers, so every global is ready before user code runs
            FunctionSymbol? globalsInitFunction = program.Functions.Keys.FirstOrDefault(f => f.Name == SyntheticNames.GlobalsInit);
            if (globalsInitFunction is not null)
            {
                scope.IL.Emit(OpCodes.Call, _methods[globalsInitFunction]);
            }

            // 3. Prepare to call __UserMain
            // If __UserMain expects args, pass the string[] directly
            // If __UserMain takes no args, don't pass anything

            if (userMainFunction.Parameters.Any())
            {
                scope.IL.Emit(OpCodes.Ldarg_0);
                if (userMainFunction.Parameters[0].Type is SliceTypeSymbol)
                {
                    scope.IL.Emit(OpCodes.Call, GetSliceMethod(TypeSymbol.String, "FromArray", 1));
                }

                scope.IL.Emit(OpCodes.Call, _methods[userMainFunction]);
            }
            else
            {
                // __UserMain takes no parameters - just call it
                scope.IL.Emit(OpCodes.Call, _methods[userMainFunction]);
            }

            // 4. Call __FlushOutput() to print accumulated output
            scope.IL.Emit(OpCodes.Call, _outputFlushMethod);

            // 5. Return void
            scope.IL.Emit(OpCodes.Ret);

            mainMethod.Body.OptimizeMacros();
            ProgramType.Methods.Add(mainMethod);

            if (program.MainFunction is not null)
            {
                _methods[program.MainFunction] = mainMethod;
            }
        }

        private void EmitUnaryExpression(MethodBodyScope scope, BoundUnaryExpression node)
        {
            EmitExpression(scope, node.Operand);

            if (node.Op.Kind == BoundUnaryOperatorKind.Identity)
            {
                //do nothing
            }
            else if (node.Op.Kind == BoundUnaryOperatorKind.Negation)
            {
                scope.IL.Emit(OpCodes.Neg);
            }
            else if (node.Op.Kind == BoundUnaryOperatorKind.LogicalNegation)
            {
                scope.IL.Emit(OpCodes.Ldc_I4_0);
                scope.IL.Emit(OpCodes.Ceq);
            }
            else
            {
                throw new Exception($"Unexpected unary operator {node.Op.Kind}");
            }
        }

        private void EmitVariableDeclaration(MethodBodyScope scope, BoundVariableDeclaration node)
        {
            // A `global` has static storage declared once for the whole assembly; only its
            // initializer runs here, storing into the field rather than a local.
            if (node.Variable is GlobalVariableSymbol)
            {
                EmitExpressionForDestination(scope, node.Initializer, node.Variable.Type);
                scope.IL.Emit(OpCodes.Stsfld, MakeGlobalFieldReference(node.Variable));
                return;
            }

            TypeReference typeReference = GetTypeReference(node.Variable.Type);

            VariableDefinition variableDefinition = scope.DeclareLocal(node.Variable, typeReference);

            // Only a value type needs zeroing here. A class local is assigned the reference the
            // initializer produces, and `initobj` on one would merely null the slot first.
            if (node.Variable.Type is StructSymbol && typeReference.IsValueType)
            {
                scope.IL.Emit(OpCodes.Ldloca, variableDefinition);
                scope.IL.Emit(OpCodes.Initobj, typeReference);
            }

            EmitExpressionForDestination(scope, node.Initializer, node.Variable.Type);

            if (node.Variable.Type == TypeSymbol.Any && typeReference.IsValueType)
            {
                scope.IL.Emit(OpCodes.Box, typeReference);
            }

            scope.IL.Emit(OpCodes.Stloc, variableDefinition);
        }

        private void EmitVariableExpression(MethodBodyScope scope, BoundVariableExpression node)
        {
            if (node.Variable is ParameterSymbol parameter)
            {
                scope.IL.Emit(OpCodes.Ldarg, scope.Method.Parameters[parameter.Ordinal]);
            }
            else if (node.Variable is GlobalVariableSymbol)
            {
                scope.IL.Emit(OpCodes.Ldsfld, MakeGlobalFieldReference(node.Variable));
            }
            else
            {
                VariableDefinition variableDefinition = scope.GetLocal(node.Variable);

                scope.IL.Emit(OpCodes.Ldloc, variableDefinition);
            }
        }

        /// <inheritdoc cref="ReferenceResolver.GetRequiredType"/>
        private TypeReference GetCachedType(string metaDataName) => _references.GetRequiredType(metaDataName);

        /// <inheritdoc cref="ReferenceResolver.GetGenericMethod"/>
        private MethodReference GetGenericMethod(TypeReference type, string methodName, int parameterCount) =>
            _references.GetGenericMethod(type, methodName, parameterCount);

        /// <inheritdoc cref="TypeEmitter.GetReference"/>
        private TypeReference GetTypeReference(TypeSymbol type) => _types.GetReference(type);

        /// <summary>
        /// Whether <paramref name="type"/> is emitted as a value type, and so needs boxing to
        /// reach anything typed <see cref="object"/>.
        /// </summary>
        /// <remarks>
        /// The test is on the emitted Cecil type rather than on a list of ProLang type names.
        /// An enumerated list cannot know about types that come from .NET — a
        /// <c>DotNetTypeSymbol</c> for <c>System.Guid</c> is a value type and must be boxed,
        /// but one for <c>StringBuilder</c> must not be.
        /// </remarks>
        private bool IsEmittedAsValueType(TypeSymbol type) => GetTypeReference(type).IsValueType;

        private static bool IsNumericType(TypeSymbol type) =>
            type == TypeSymbol.Int || type == TypeSymbol.Int8 || type == TypeSymbol.Int16 || type == TypeSymbol.Int64 ||
            type == TypeSymbol.UInt8 || type == TypeSymbol.UInt16 || type == TypeSymbol.UInt32 || type == TypeSymbol.UInt64 ||
            type == TypeSymbol.Float32 || type == TypeSymbol.Float64 || type == TypeSymbol.Float ||
            type == TypeSymbol.Char;

        private static bool IsUnsignedIntegerType(TypeSymbol type) =>
            type == TypeSymbol.UInt8 || type == TypeSymbol.UInt16 || type == TypeSymbol.UInt32 || type == TypeSymbol.UInt64;

        /// <summary>
        /// Whether an array element needs the typed <c>ldelem</c>/<c>stelem</c> form.
        /// </summary>
        /// <remarks>
        /// Reference elements keep the <c>.ref</c> opcodes they have always used, so the IL for
        /// <c>array&lt;string&gt;</c> and friends is unchanged. Only the case that was broken
        /// moves.
        /// <para>
        /// The flag is read from the reference first because a struct declared in the program
        /// being compiled is a <see cref="TypeDefinition"/> and carries it directly.
        /// <see cref="TypeReference.Resolve"/> is the fallback for an imported type, and is
        /// allowed to fail: a type that cannot be resolved is treated as a reference type, which
        /// is what the emitter assumed for every non-primitive before this.
        /// </para>
        /// </remarks>
        private static bool IsValueTypeElement(TypeReference elementType)
        {
            if (elementType.IsValueType)
            {
                return true;
            }

            try
            {
                return elementType.Resolve()?.IsValueType ?? false;
            }
            catch (AssemblyResolutionException)
            {
                return false;
            }
        }

        /// <summary>Builds a reference to a field of a ProLang struct.</summary>
        private FieldReference MakeFieldReference(TypeSymbol ownerType, string fieldName, TypeSymbol fieldType)
        {
            TypeDefinition typeDefinition = ResolveStructDefinition((StructSymbol)ownerType);

            return new FieldReference(fieldName, GetTypeReference(fieldType))
            {
                DeclaringType = _assemblyDefinition.MainModule.ImportReference(typeDefinition),
            };
        }

        /// <summary>Builds a reference to the static field backing a <c>global</c>.</summary>
        private FieldReference MakeGlobalFieldReference(VariableSymbol variable)
        {
            FieldDefinition field = _globalFields[variable];

            return new FieldReference(field.Name, field.FieldType)
            {
                DeclaringType = ProgramType,
            };
        }

        private static OpCode NumericConvOpCode(TypeSymbol to)
        {
            if (to == TypeSymbol.Int8)
            {
                return OpCodes.Conv_I1;
            }

            if (to == TypeSymbol.Int16)
            {
                return OpCodes.Conv_I2;
            }

            if (to == TypeSymbol.Int)
            {
                return OpCodes.Conv_I4;
            }

            if (to == TypeSymbol.Int64)
            {
                return OpCodes.Conv_I8;
            }

            if (to == TypeSymbol.UInt8)
            {
                return OpCodes.Conv_U1;
            }

            if (to == TypeSymbol.UInt16)
            {
                return OpCodes.Conv_U2;
            }

            if (to == TypeSymbol.Char)
            {
                return OpCodes.Conv_U2;
            }

            if (to == TypeSymbol.UInt32)
            {
                return OpCodes.Conv_U4;
            }

            if (to == TypeSymbol.UInt64)
            {
                return OpCodes.Conv_U8;
            }

            if (to == TypeSymbol.Float32)
            {
                return OpCodes.Conv_R4;
            }

            if (to == TypeSymbol.Float64 || to == TypeSymbol.Float)
            {
                return OpCodes.Conv_R8;
            }

            return OpCodes.Nop;
        }

        /// <inheritdoc cref="ReferenceResolver.ResolveMethod"/>
        private MethodReference? ResolveMethod(string typeName, string methodName, string[] parameterTypeNames) =>
            _references.ResolveMethod(typeName, methodName, parameterTypeNames);

        /// <summary>
        /// Resolves the output-buffering entry points in <c>ProLang.Runtime</c>.
        /// </summary>
        /// <remarks>
        /// These were three methods and a <c>StringBuilder</c> field synthesised into every
        /// compiled assembly as hand-written IL. They are now ordinary C# in
        /// <see cref="RuntimeLibrary.Output"/>, and all this has to do is find them.
        /// <para>
        /// A failure to resolve reports a diagnostic through <see cref="ReferenceResolver"/>,
        /// which stops the assembly being written — a program whose <c>print()</c> calls emit
        /// nothing would otherwise silently produce no output.
        /// </para>
        /// </remarks>
        private void ResolveOutputHelpers()
        {
            if (_outputInfrastructureGenerated)
            {
                return;
            }

            _outputInitMethod = ResolveMethod(RuntimeLibrary.Output, "Initialize", []);
            _outputAppendMethod = ResolveMethod(RuntimeLibrary.Output, "Write", ["System.Object"]);
            _outputFlushMethod = ResolveMethod(RuntimeLibrary.Output, "Flush", []);

            _outputInfrastructureGenerated = true;
        }

        /// <summary>
        /// The emitted definition for a struct, emitting it first if it has not been seen.
        /// </summary>
        /// <remarks>
        /// A field access or struct creation can be the first thing that mentions a
        /// monomorphised generic struct, since those are not in <c>BoundProgram.StructTypes</c>.
        /// This used to be an unguarded dictionary indexer, which threw
        /// <see cref="KeyNotFoundException"/> instead of emitting the missing type.
        /// </remarks>
        private TypeDefinition ResolveStructDefinition(StructSymbol structSymbol) =>
            _types.TryGetStruct(structSymbol.Name, out TypeDefinition? definition)
                ? definition
                : _types.EmitStruct(structSymbol);

        /// <inheritdoc cref="ReferenceResolver.ResolveType"/>
        private TypeReference? ResolveType(string metaDataName) => _references.ResolveType(metaDataName);

        /// <summary>
        /// Whether both operands of a string concatenation can be converted to <c>string</c>
        /// without boxing, allowing <c>Concat(string, string)</c> instead of the object overload.
        /// </summary>
        /// <summary>
        /// <c>String.Concat(string, string)</c>, resolved once and reused.
        /// </summary>
        /// <remarks>
        /// Preferred over the <c>object</c> overload wherever both operands are already strings:
        /// it skips the boxing and also the runtime <c>ToString</c> dispatch <c>Concat</c> would
        /// otherwise perform on each argument.
        /// </remarks>
        private MethodReference StringConcatOfStrings() =>
            _stringConcatStringsReference ??=
                ResolveMethod("System.String", "Concat", ["System.String", "System.String"])
                ?? _stringConcatReference;

        /// <summary>Maps the compiler's target kind onto Cecil's.</summary>
        private static ModuleKind ToModuleKind(EmitTargetKind kind) => kind switch
        {
            EmitTargetKind.ConsoleApplication => ModuleKind.Console,
            EmitTargetKind.WindowsApplication => ModuleKind.Windows,
            _ => ModuleKind.Dll,
        };

        /// <summary>
        /// Pushes a receiver that <c>stfld</c> can store through.
        /// </summary>
        /// <returns>
        /// False when <paramref name="expression"/> has no storage location — the result of a
        /// call returning a struct, for instance — in which case nothing has been emitted.
        /// </returns>
        /// <remarks>
        /// <para>
        /// For a value type that means an <em>address</em>, and the walk is recursive so that a chain
        /// such as <c>outer.inner.leaf = x</c> resolves to <c>ldloca outer; ldflda inner; stfld
        /// leaf</c>: each step narrows the address rather than copying the struct out of the one
        /// before it.
        /// </para>
        /// <para>
        /// For a reference type there is nothing to narrow — the reference already designates the
        /// object every writer shares — so the ordinary value of the expression is the receiver.
        /// That single case is what makes <c>node.f = x</c>, <c>arr[i].f = x</c> and even
        /// <c>makeNode().f = x</c> all work for a class, the last of which is a real assignment
        /// rather than a write to a discarded copy.
        /// </para>
        /// </remarks>
        private bool TryEmitStructAddress(MethodBodyScope scope, BoundExpression expression)
        {
            if (expression.Type is StructSymbol { IsReferenceType: true })
            {
                EmitExpression(scope, expression);
                return true;
            }

            switch (expression)
            {
                case BoundVariableExpression variable:
                    if (variable.Variable is ParameterSymbol parameter)
                    {
                        scope.IL.Emit(OpCodes.Ldarga, scope.Method.Parameters[parameter.Ordinal]);
                    }
                    else if (variable.Variable is GlobalVariableSymbol)
                    {
                        // ldsflda yields the address of the static field itself, so a write
                        // through it lands in the global rather than in a copy.
                        scope.IL.Emit(OpCodes.Ldsflda, MakeGlobalFieldReference(variable.Variable));
                    }
                    else
                    {
                        scope.IL.Emit(OpCodes.Ldloca, scope.GetLocal(variable.Variable));
                    }

                    return true;

                // ldelema yields the address of the element in the array itself, so the write
                // lands in the array rather than in a copy of the element.
                case BoundIndexExpression index when index.Expression.Type is FixedArrayTypeSymbol || index.Expression.Type.Name == "array":
                    TypeReference elementType = index.Expression.Type.TypeArguments.Length > 0
                        ? GetTypeReference(index.Expression.Type.TypeArguments[0])
                        : GetCachedType("System.Object");

                    EmitExpression(scope, index.Expression);
                    EmitExpression(scope, index.Index);
                    scope.IL.Emit(OpCodes.Ldelema, elementType);
                    return true;

                case BoundIndexExpression sliceIndex when sliceIndex.Expression.Type is SliceTypeSymbol sliceType:
                    EmitExpression(scope, sliceIndex.Expression);
                    EmitExpression(scope, sliceIndex.Index);
                    scope.IL.Emit(OpCodes.Call, GetSliceMethod(sliceType.ElementType, "GetRef", 2));
                    return true;

                case BoundIndexExpression ptrIndex when ptrIndex.Expression.Type is PointerTypeSymbol ptrType:
                    EmitPointerOffset(scope, ptrIndex.Expression, ptrIndex.Index, isSubtract: false, ptrType.ElementType);
                    return true;

                case BoundDereferenceExpression deref:
                    EmitExpression(scope, deref.Operand);
                    return true;

                case BoundFieldAccessExpression field when field.Expression.Type is StructSymbol:
                    if (!TryEmitStructAddress(scope, field.Expression))
                    {
                        return false;
                    }

                    scope.IL.Emit(OpCodes.Ldflda, MakeFieldReference(field.Expression.Type, field.FieldName, field.Field.Type));
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Writes the <c>.runtimeconfig.json</c> that lets <c>dotnet &lt;output&gt;.dll</c> resolve a
        /// shared framework. A null path means the caller does not want one (stream emit).
        /// </summary>
        private void WriteRuntimeConfig(string? runtimeConfigPath)
        {
            if (runtimeConfigPath is null)
            {
                return;
            }

            string runtimeConfig = $$"""
                {
                  "runtimeOptions": {
                    "tfm": "net11.0",
                    "framework": {
                      "name": "{{_options.FrameworkName}}",
                      "version": "{{_options.FrameworkVersion}}"
                    }
                  }
                }
                """;
            File.WriteAllText(runtimeConfigPath, runtimeConfig);
        }

        #endregion

    }
}
