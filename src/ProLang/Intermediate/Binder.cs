using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

using ProLang.Documentation;
using ProLang.Interop;
using ProLang.Lowering;
using ProLang.Parse;
using ProLang.Symbols;
using ProLang.Symbols.Modules;
using ProLang.Syntax;
using ProLang.Text;

namespace ProLang.Intermediate
{
    internal sealed class Binder
    {

        #region Fields

        /// <summary>The parameter name that makes an imp member callable on a value.</summary>
        internal const string SelfParameterName = "self";

        private static readonly FrozenDictionary<string, (TypeSymbol ReturnType, TypeSymbol[] ParameterTypes)> AllegrexIntrinsics =
            new Dictionary<string, (TypeSymbol ReturnType, TypeSymbol[] ParameterTypes)>(StringComparer.Ordinal)
            {
                { "allegrex_bitrev", (TypeSymbol.UInt32, [TypeSymbol.UInt32]) },
                { "allegrex_clo", (TypeSymbol.UInt32, [TypeSymbol.UInt32]) },
                { "allegrex_clz", (TypeSymbol.UInt32, [TypeSymbol.UInt32]) },
                { "allegrex_ext", (TypeSymbol.UInt32, [TypeSymbol.UInt32, TypeSymbol.Int, TypeSymbol.Int]) },
                { "allegrex_ins", (TypeSymbol.UInt32, [TypeSymbol.UInt32, TypeSymbol.UInt32, TypeSymbol.Int, TypeSymbol.Int]) },
                { "allegrex_madd", (TypeSymbol.Int64, [TypeSymbol.Int64, TypeSymbol.Int, TypeSymbol.Int]) },
                { "allegrex_max", (TypeSymbol.Int, [TypeSymbol.Int, TypeSymbol.Int]) },
                { "allegrex_min", (TypeSymbol.Int, [TypeSymbol.Int, TypeSymbol.Int]) },
                { "allegrex_msub", (TypeSymbol.Int64, [TypeSymbol.Int64, TypeSymbol.Int, TypeSymbol.Int]) },
                { "allegrex_rotr", (TypeSymbol.UInt32, [TypeSymbol.UInt32, TypeSymbol.Int]) },
                { "allegrex_seb", (TypeSymbol.Int, [TypeSymbol.Int]) },
                { "allegrex_seh", (TypeSymbol.Int, [TypeSymbol.Int]) },
                { "allegrex_wsbh", (TypeSymbol.UInt32, [TypeSymbol.UInt32]) },
                { "allegrex_wsbw", (TypeSymbol.UInt32, [TypeSymbol.UInt32]) },
            }.ToFrozenDictionary(StringComparer.Ordinal);

        private static readonly FrozenDictionary<string, FunctionSymbol> ArrayMethods =
            new Dictionary<string, FunctionSymbol>(StringComparer.Ordinal)
            {
                { "length", BuiltInFunctions.ArrayLength },
            }.ToFrozenDictionary(StringComparer.Ordinal);

        private static readonly FrozenDictionary<string, FunctionSymbol> StringMethods =
            new Dictionary<string, FunctionSymbol>(StringComparer.Ordinal)
            {
                { "length", BuiltInFunctions.StringLength },
                { "charAt", BuiltInFunctions.StringCharAt },
                { "charCode", BuiltInFunctions.StringCharCode },
                { "substring", BuiltInFunctions.StringSubstring },
                { "indexOf", BuiltInFunctions.StringIndexOf },
            }.ToFrozenDictionary(StringComparer.Ordinal);

        private ImmutableArray<AttributeMetadataRecord> _attributeMetadata = ImmutableArray<AttributeMetadataRecord>.Empty;

        private ImmutableArray<AttributeSymbol>.Builder? _attributeTypes;

        private bool _canHoistCompoundTemps;

        private int _compoundTempCounter;

        private readonly DiagnosticBag _diagnostics = new();

        private static readonly FrozenSet<string> _dynamicArrayMethods =
            new HashSet<string>(StringComparer.Ordinal) { "push", "pop", "getAt" }.ToFrozenSet(StringComparer.Ordinal);

        private ImmutableArray<EnumSymbol>.Builder? _enumTypes;

        private readonly FunctionSymbol? _function;

        private List<BoundStatement>? _hoistedStatements;

        private readonly bool _isScript;

        private int _labelCounter;

        private readonly Stack<(BoundLabel BreakLabel, BoundLabel ContinueLabel)> _loopStack = new();

        /// <summary>
        /// Where resolved names are written down for an editor to query, or null for a plain compile.
        /// </summary>
        /// <remarks>
        /// Shared by every binder in one compilation, and read by nothing during binding — it only
        /// ever accumulates. Null unless a caller asked for it, so the cost of it not being wanted is
        /// a null check.
        /// </remarks>
        private readonly BindingRecorder? _recorder;

        private BoundScope _scope;

        private readonly Dictionary<string, FunctionSymbol>? _sharedAttrHelpers;

        // Shared across all binders in one compilation — maps concrete function name → (symbol, body).
        private readonly Dictionary<string, (FunctionSymbol Symbol, BoundBlockStatement Body)>? _sharedInstantiations;

        private ImmutableArray<StructSymbol>.Builder? _structTypes;

        #endregion

        #region Properties

        private DiagnosticBag Diagnostics => _diagnostics;

        #endregion

        #region Constructors

        public Binder(bool isScript, BoundScope parent, FunctionSymbol? function,
            Dictionary<string, TypeSymbol>? typeBindings = null,
            Dictionary<string, (FunctionSymbol Symbol, BoundBlockStatement Body)>? sharedInstantiations = null,
            BindingRecorder? recorder = null,
            ImmutableArray<AttributeMetadataRecord> attributeMetadata = default,
            Dictionary<string, FunctionSymbol>? sharedAttrHelpers = null)
        {
            _scope = new BoundScope(parent);
            _isScript = isScript;
            _function = function;
            _sharedInstantiations = sharedInstantiations;
            _recorder = recorder;
            _attributeMetadata = attributeMetadata.IsDefault ? ImmutableArray<AttributeMetadataRecord>.Empty : attributeMetadata;
            _sharedAttrHelpers = sharedAttrHelpers;

            if (typeBindings is not null)
            {
                foreach (var (alias, concrete) in typeBindings)
                {
                    _scope.DeclareTypeBinding(alias, concrete);
                }
            }

            if (function is not null)
            {
                foreach (ParameterSymbol parameter in function.Parameters)
                {
                    _scope.TryDeclareVariable(parameter);
                }
            }
        }

        #endregion

        #region Public Methods

        public static BoundGlobalScope BindGlobalScope(bool isScript, BoundGlobalScope? previous, ImmutableArray<SyntaxTree> syntaxTrees, ImmutableHashSet<string>? importedModules = null, BindingRecorder? recorder = null)
        {
            BoundScope parentScope = CreateParentScope(previous, importedModules);

            Dictionary<string, FunctionSymbol> globalAttrHelpers = new Dictionary<string, FunctionSymbol>(StringComparer.Ordinal);
            Binder binder = new Binder(isScript, parentScope, null, recorder: recorder, sharedAttrHelpers: globalAttrHelpers);

            // Single-pass collection of all declarations to avoid multiple SelectMany iterations
            List<DeclarationSyntax> allDeclarations = syntaxTrees.SelectMany(st => st.Root.Declarations).ToList();
            IEnumerable<StructDeclarationSyntax> structDeclarations = allDeclarations.OfType<StructDeclarationSyntax>();
            List<EnumDeclarationSyntax> enumDeclarations = allDeclarations.OfType<EnumDeclarationSyntax>().ToList();
            List<AttributeDeclarationSyntax> attributeDeclarations = allDeclarations.OfType<AttributeDeclarationSyntax>().ToList();
            IEnumerable<FunctionDeclarationSyntax> functionDeclarations = allDeclarations.OfType<FunctionDeclarationSyntax>();
            IEnumerable<GlobalStatementSyntax> globalStatements = allDeclarations.OfType<GlobalStatementSyntax>();
            List<GlobalVariableDeclarationSyntax> globalVariableDeclarations = allDeclarations.OfType<GlobalVariableDeclarationSyntax>().ToList();

            // Pass 1: declare enum names and integer values so custom attribute defaults can reference enum members.
            List<(EnumDeclarationSyntax Syntax, EnumSymbol Symbol)> declaredEnums = new List<(EnumDeclarationSyntax Syntax, EnumSymbol Symbol)>();
            foreach (EnumDeclarationSyntax enumDecl in enumDeclarations)
            {
                EnumSymbol? enumSymbol = binder.DeclareEnumDeclaration(enumDecl);
                if (enumSymbol is not null)
                {
                    declaredEnums.Add((enumDecl, enumSymbol));
                }
            }

            // Pass 2: bind custom attribute declarations before binding attributes on any declaration.
            foreach (AttributeDeclarationSyntax attrDecl in attributeDeclarations)
            {
                binder.BindAttributeDeclaration(attrDecl);
            }

            // Pass 3: bind attributes on enums and enum members now that all custom attributes are declared.
            foreach ((EnumDeclarationSyntax enumDecl, EnumSymbol enumSymbol) in declaredEnums)
            {
                binder.BindEnumAttributes(enumDecl, enumSymbol);
            }

            // Structs are declared in one pass and have their fields bound in a second, so that a field can
            // name a struct declared later in the file, or the struct it is declared in. See
            // Binder.DeclareStructDeclaration.
            List<(StructDeclarationSyntax Syntax, StructSymbol Symbol)> declaredStructs = new List<(StructDeclarationSyntax Syntax, StructSymbol Symbol)>();
            foreach (StructDeclarationSyntax structDecl in structDeclarations)
            {
                StructSymbol? structSymbol = binder.DeclareStructDeclaration(structDecl);
                if (structSymbol is not null)
                {
                    declaredStructs.Add((structDecl, structSymbol));
                }
            }

            foreach (var (structDecl, structSymbol) in declaredStructs)
            {
                binder.BindStructFields(structDecl, structSymbol);
            }

            binder.ReportValueStructCycles(declaredStructs);

            // After struct fields, so `self: Rect` resolves; before free functions, so a colliding member
            // is reported against its imp block.
            foreach (ImpDeclarationSyntax impDecl in allDeclarations.OfType<ImpDeclarationSyntax>())
            {
                binder.BindImpDeclaration(impDecl);
            }

            foreach (FunctionDeclarationSyntax function in functionDeclarations)
            {
                binder.BindFunctionDeclaration(function);
            }

            // Pre-register global variables from all files so they are visible
            // regardless of statement processing order (important for imports)
            binder.RegisterGlobalVariables(syntaxTrees);

            // Snapshot bound attribute metadata across all declarations so `has_attr` / `attr_count` / `attr_get*`
            // work in global initializers, global statements, and function bodies.
            ImmutableArray<AttributeSymbol> declaredAttributeTypes = binder._attributeTypes?.ToImmutable() ?? ImmutableArray<AttributeSymbol>.Empty;
            ImmutableArray<AttributeMetadataRecord> currentMetadata = AttributeMetadataBuilder.Collect(
                binder._enumTypes?.ToImmutable() ?? ImmutableArray<EnumSymbol>.Empty,
                binder._structTypes?.ToImmutable() ?? ImmutableArray<StructSymbol>.Empty,
                binder._scope.GetDeclaredFunctions(),
                binder._scope.GetDeclaredVariables().OfType<GlobalVariableSymbol>().ToImmutableArray<VariableSymbol>(),
                declaredAttributeTypes);
            binder._attributeMetadata = previous is not null && !previous.AttributeMetadata.IsDefaultOrEmpty
                ? previous.AttributeMetadata.AddRange(currentMetadata)
                : currentMetadata;

            // Bind the `global` initializers now that every symbol exists. Done here rather than in
            // RegisterGlobalVariables so an initializer can reference a global declared in any file.
            ImmutableArray<BoundStatement> globalInitializers = binder.BindGlobalInitializers(globalVariableDeclarations.ToImmutableArray());

            ImmutableArray<BoundStatement>.Builder statements = ImmutableArray.CreateBuilder<BoundStatement>();

            foreach (GlobalStatementSyntax statementSyntax in globalStatements)
            {
                BoundStatement statement = binder.BindGlobalStatement(statementSyntax.Statement);

                statements.Add(statement);
            }

            //check any global Statements

            List<GlobalDeclarationSyntax> firstGlobalStatementList = new List<GlobalDeclarationSyntax>();
            foreach (SyntaxTree syntaxTree in syntaxTrees)
            {
                GlobalDeclarationSyntax? globalDecl = syntaxTree.Root.Declarations.OfType<GlobalDeclarationSyntax>().FirstOrDefault();
                if (globalDecl is not null)
                {
                    firstGlobalStatementList.Add(globalDecl);
                }
            }

            if (firstGlobalStatementList.Count > 1)
            {
                foreach (GlobalDeclarationSyntax globalStatement in firstGlobalStatementList)
                {
                    binder.Diagnostics.ReportOnlyOneFileCanHaveGlobalStatements(globalStatement.Location);
                }
            }

            //Check for main/script with global statements

            ImmutableArray<FunctionSymbol> initialFunctions = binder._scope.GetDeclaredFunctions();

            FunctionSymbol? mainFunction;
            FunctionSymbol? userMainFunction;  // Track the user-defined main before renaming to __UserMain

            FunctionSymbol? scriptFunction;

            if (isScript)
            {
                mainFunction = null;
                userMainFunction = null;

                if (globalStatements.Any())
                {
                    scriptFunction = new FunctionSymbol("$eval", ImmutableArray<ParameterSymbol>.Empty, TypeSymbol.Any, null);
                }
                else
                {
                    scriptFunction = null;
                }
            }
            else
            {
                FunctionSymbol? userMain = initialFunctions.FirstOrDefault(f => f.Name == "main");
                scriptFunction = null;

                if (userMain is not null)
                {
                    // Validate main function signature:
                    // - Must return void
                    // - Must have 0 parameters OR 1 parameter of type array<string>
                    bool validSignature = userMain.Type == TypeSymbol.Void;

                    if (validSignature && userMain.Parameters.Any())
                    {
                        if (userMain.Parameters.Length != 1)
                        {
                            validSignature = false;
                        }
                        else
                        {
                            ParameterSymbol param = userMain.Parameters[0];
                            // Accept `[string]`, `mut [string]`, or legacy `array<string>`.
                            TypeSymbol arrayStringType = new TypeSymbol("array", ImmutableArray.Create(TypeSymbol.String));
                            bool isStringSlice = param.Type is SliceTypeSymbol sliceParam && sliceParam.ElementType == TypeSymbol.String;
                            if (param.Type != arrayStringType && !isStringSlice)
                            {
                                validSignature = false;
                            }
                        }
                    }

                    if (!validSignature && userMain.Declaration is not null)
                    {
                        binder.Diagnostics.ReportMainFunctionMustHaveCorrectSignature(userMain.Declaration.Identifier.Location);
                    }

                    // Create __UserMain symbol with the same signature and metadata as main
                    // This internal symbol will be the actual implementation
                    userMainFunction = new FunctionSymbol(SyntheticNames.UserMain, userMain.Parameters, userMain.Type, userMain.Declaration)
                    {
                        Attributes = userMain.Attributes,
                        Documentation = userMain.Documentation,
                    };

                    // Remove the user's "main" from the scope and replace with "__UserMain"
                    // We need to update the scope to use __UserMain instead
                    ImmutableArray<VariableSymbol> declaredVariables = binder._scope.GetDeclaredVariables();
                    binder._scope = new BoundScope(binder._scope.Parent);
                    foreach (FunctionSymbol fn in initialFunctions)
                    {
                        if (fn.Name != "main")
                        {
                            binder._scope.TryDeclareFunction(fn);
                        }
                    }
                    binder._scope.TryDeclareFunction(userMainFunction);

                    // Re-declare the top-level variables the old scope held — they were registered
                    // before this rebuild and must survive it, or every function body would see an
                    // undeclared name.
                    foreach (VariableSymbol variable in declaredVariables)
                    {
                        binder._scope.TryDeclareVariable(variable);
                    }

                    // Now set mainFunction to the user's main (will track as __UserMain)
                    mainFunction = userMainFunction;
                }
                else
                {
                    userMainFunction = null;
                    mainFunction = null;
                }

                if (globalStatements.Any())
                {
                    if (mainFunction is not null)
                    {
                        if (mainFunction.Declaration is not null)
                        {
                            binder.Diagnostics.ReportCannotMixMainAndGlobalStatements(mainFunction.Declaration.Identifier.Location);
                        }

                        foreach (GlobalStatementSyntax globalStatement in globalStatements)
                        {
                            binder.Diagnostics.ReportCannotMixMainAndGlobalStatements(globalStatement.Location);
                        }
                    }
                    else
                    {
                        // Global statements without explicit main() - error
                        // (they need to execute somewhere)
                        binder.Diagnostics.ReportGlobalStatementsRequireMainFunction(globalStatements.First().Location);
                    }
                }
                // If no global statements and no main(), it's a library - this is allowed
                // Libraries can just define functions and types
            }

            // Get the updated functions list (may now contain __UserMain instead of main)
            ImmutableArray<FunctionSymbol> updatedFunctions = binder._scope.GetDeclaredFunctions();

            // Create synthetic __Main entry point if we have a user main function
            FunctionSymbol? syntheticMainFunction = null;
            if (!isScript && mainFunction is not null)
            {
                // Create synthetic __Main that will be the actual entry point
                // It takes string[] args from CLR but doesn't expose them to user
                syntheticMainFunction = new FunctionSymbol(SyntheticNames.Main, ImmutableArray<ParameterSymbol>.Empty, TypeSymbol.Void, null);

                // Add synthetic __Main to scope and functions list
                binder._scope.TryDeclareFunction(syntheticMainFunction);
            }

            // Get final functions list (now includes __Main if it exists)
            ImmutableArray<FunctionSymbol> functions = binder._scope.GetDeclaredFunctions();

            ImmutableArray<Diagnostic> diagnostics = binder.Diagnostics.ToImmutableArray();
            ImmutableArray<VariableSymbol> variables = binder._scope.GetDeclaredVariables();
            ImmutableArray<StructSymbol> structTypes = binder._structTypes?.ToImmutable() ?? ImmutableArray<StructSymbol>.Empty;
            ImmutableArray<EnumSymbol> enumTypes = binder._enumTypes?.ToImmutable() ?? ImmutableArray<EnumSymbol>.Empty;

            if (previous is not null)
            {
                diagnostics = diagnostics.InsertRange(0, previous.Diagnostics);
            }

            // Return the synthetic __Main as the main function (if it exists)
            // This ensures the entry point is properly set to __Main
            FunctionSymbol? finalMainFunction = syntheticMainFunction ?? mainFunction;

            return new BoundGlobalScope(previous, diagnostics, finalMainFunction, scriptFunction, functions, variables, statements.ToImmutableArray(), structTypes, importedModules, enumTypes,
                binder._scope.GetDeclaredVariables().OfType<GlobalVariableSymbol>().ToImmutableArray<VariableSymbol>(), globalInitializers,
                declaredAttributeTypes, binder._attributeMetadata, [.. globalAttrHelpers.Values]);
        }

        public BoundExpression BindInternalExpression(ExpressionSyntax syntax, TypeSymbol? expectedType = null)
        {
            switch (syntax.Kind)
            {
                case SyntaxKind.ParethensisExpression:
                    return BindParenthesizedExpression((ParenthesisExpressionSyntax)syntax);
                case SyntaxKind.NameExpression:
                    return BindNameExpression((NameExpressionSyntax)syntax);
                case SyntaxKind.GenericNameExpression:
                    _diagnostics.ReportUndefinedName(((GenericNameExpressionSyntax)syntax).IdentifierToken.Location, ((GenericNameExpressionSyntax)syntax).IdentifierToken.Text);
                    return new BoundErrorExpression();
                case SyntaxKind.AssignmentExpression:
                    return BindAssignmentExpression((AssignmentExpressionSyntax)syntax);
                case SyntaxKind.LiteralExpression:
                    return BindLiteralExpression((LiteralExpressionSyntax)syntax);
                case SyntaxKind.UnaryExpression:
                    return BindUnaryExpression((UnaryExpressionSyntax)syntax);
                case SyntaxKind.BinaryExpression:
                    return BindBinaryExpression((BinaryExpressionSyntax)syntax);
                case SyntaxKind.CallExpression:
                    return BindCallExpression((CallExpressionSyntax)syntax, expectedType);
                case SyntaxKind.ArrayExpression:
                    return BindArrayExpression((ArrayExpressionSyntax)syntax, expectedType);
                case SyntaxKind.ArrayRepeatExpression:
                    return BindArrayRepeatExpression((ArrayRepeatExpressionSyntax)syntax, expectedType);
                case SyntaxKind.MapExpression:
                    return BindMapExpression((MapExpressionSyntax)syntax, expectedType);
                case SyntaxKind.IndexExpression:
                    return BindIndexExpression((IndexExpressionSyntax)syntax);
                case SyntaxKind.SliceExpression:
                    return BindSliceExpression((SliceExpressionSyntax)syntax);
                case SyntaxKind.MethodCallExpression:
                    return BindMethodCallExpression((MethodCallExpressionSyntax)syntax);
                case SyntaxKind.ArrowCallExpression:
                    return BindArrowCallExpression((ArrowCallExpressionSyntax)syntax, expectedType);
                case SyntaxKind.ArrowAccessExpression:
                    return BindArrowAccessExpression((ArrowAccessExpressionSyntax)syntax);
                case SyntaxKind.StructCreationExpression:
                    return BindStructCreationExpression((StructCreationExpressionSyntax)syntax);
                case SyntaxKind.FieldAccessExpression:
                    return BindFieldAccessExpression((FieldAccessExpressionSyntax)syntax);
                case SyntaxKind.CastExpression:
                    return BindCastExpression((CastExpressionSyntax)syntax);
                case SyntaxKind.AddressOfExpression:
                    return BindAddressOfExpression((AddressOfExpressionSyntax)syntax);
                case SyntaxKind.DereferenceExpression:
                    return BindDereferenceExpression((DereferenceExpressionSyntax)syntax);
                default:
                    throw new Exception($"Unknown syntax kind {syntax.Kind}");
            }
        }

        public static BoundProgram BindProgram(bool isScript, BoundProgram? previous, BoundGlobalScope globalScope, BindingRecorder? recorder = null)
        {
            ArgumentNullException.ThrowIfNull(globalScope);

            BoundScope parentScope = CreateParentScope(globalScope, globalScope.ImportedModules);

            ImmutableDictionary<FunctionSymbol, BoundBlockStatement>.Builder functionBodies = ImmutableDictionary.CreateBuilder<FunctionSymbol, BoundBlockStatement>();

            // The same bodies before lowering, keeping if/while/for intact. Text backends emit from
            // these so their output reads like the source rather than like a jump table; the MSIL
            // emitter uses the lowered form. See BoundProgram.StructuredFunctions.
            ImmutableDictionary<FunctionSymbol, BoundStatement>.Builder structuredBodies = ImmutableDictionary.CreateBuilder<FunctionSymbol, BoundStatement>();

            // Shared registry for monomorphized generic function instantiations.
            // Keys are concrete function names; values are (symbol, lowered body).
            Dictionary<string, (FunctionSymbol Symbol, BoundBlockStatement Body)> sharedInstantiations = new Dictionary<string, (FunctionSymbol Symbol, BoundBlockStatement Body)>(StringComparer.Ordinal);
            Dictionary<string, FunctionSymbol> sharedAttrHelpers = new Dictionary<string, FunctionSymbol>(StringComparer.Ordinal);
            foreach (FunctionSymbol helper in globalScope.GeneratedAttributeHelpers)
            {
                sharedAttrHelpers.TryAdd(helper.Name, helper);
            }

            ImmutableArray<Diagnostic>.Builder diagnostics = ImmutableArray.CreateBuilder<Diagnostic>();
            ImmutableArray<FunctionSymbol>.Builder externFunctions = ImmutableArray.CreateBuilder<FunctionSymbol>();

            foreach (FunctionSymbol function in globalScope.Functions)
            {
                // Skip synthetic functions - they will be handled by the Emitter
                if (function.Declaration is null)
                {
                    continue;
                }

                // Bodyless `extern func` declarations carry FFI / PSP import metadata instead of a body.
                if (function.IsExtern)
                {
                    externFunctions.Add(function);
                    continue;
                }

                // Skip generic templates — they are instantiated on demand
                if (function.IsGeneric)
                {
                    BindGenericTemplateForAnalysis(isScript, parentScope, function, recorder);
                    continue;
                }

                if (function.Declaration.Body is null)
                {
                    continue;
                }

                Binder binder = new Binder(isScript, parentScope, function,
                    sharedInstantiations: sharedInstantiations, recorder: recorder,
                    attributeMetadata: globalScope.AttributeMetadata, sharedAttrHelpers: sharedAttrHelpers);

                BoundStatement body = binder.BindStatement(function.Declaration.Body);

                BoundBlockStatement loweredBody = Lowerer.Lower(body);

                if (function.Type != TypeSymbol.Void && !ControlFlowGraph.AllPathsReturn(loweredBody))
                {
                    binder._diagnostics.ReportAllPathsMustReturn(function.Declaration.Identifier.Location);
                }

                functionBodies.Add(function, loweredBody);
                structuredBodies.Add(function, body);

                diagnostics.AddRange(binder.Diagnostics);
            }

            if (globalScope.MainFunction is not null && globalScope.Statements.Any())
            {
                BoundBlockStatement structured = new BoundBlockStatement(globalScope.Statements);

                functionBodies.Add(globalScope.MainFunction, Lowerer.Lower(structured));
                structuredBodies.Add(globalScope.MainFunction, structured);
            }
            else if (globalScope.ScriptFunction is not null)
            {
                ImmutableArray<BoundStatement> statements = globalScope.Statements;

                if (statements.Length == 1 && statements[0] is BoundExpressionStatement es && es.Expression.Type != TypeSymbol.Void)
                {
                    statements = statements.SetItem(0, new BoundReturnStatement(es.Expression));
                }
                else if (statements.Any() && statements.Last().Kind != BoundNodeKind.ReturnStatement)
                {
                    BoundLiteralExpression nullValue = new BoundLiteralExpression("");

                    statements = statements.Add(new BoundReturnStatement(nullValue));
                }

                BoundBlockStatement structured = new BoundBlockStatement(statements);

                functionBodies.Add(globalScope.ScriptFunction, Lowerer.Lower(structured));
                structuredBodies.Add(globalScope.ScriptFunction, structured);
            }

            // Synthesize __GlobalsInit when the program declares any `global`. It runs the
            // initializers once before user code; backends call it from their entry path.
            if (globalScope.GlobalVariables.Any())
            {
                FunctionSymbol initSymbol = new FunctionSymbol(
                    SyntheticNames.GlobalsInit, ImmutableArray<ParameterSymbol>.Empty, TypeSymbol.Void, null);

                BoundBlockStatement structured = new BoundBlockStatement(globalScope.GlobalInitializers);
                BoundBlockStatement lowered = Lowerer.Lower(structured);

                functionBodies.Add(initSymbol, lowered);
                structuredBodies.Add(initSymbol, structured);
            }

            // Add all collected generic instantiations to the function bodies
            foreach (var (_, (concreteSymbol, instBody)) in sharedInstantiations)
            {
                if (instBody is not null && !functionBodies.ContainsKey(concreteSymbol))
                {
                    functionBodies.Add(concreteSymbol, instBody);
                }
            }

            // Synthesize reflection-free lookup bodies for any dynamic attribute metadata queries used.
            foreach (FunctionSymbol helperSymbol in sharedAttrHelpers.Values)
            {
                if (!functionBodies.ContainsKey(helperSymbol))
                {
                    BoundBlockStatement structuredHelper = AttributeMetadataBuilder.SynthesizeHelperBody(helperSymbol, globalScope.AttributeMetadata);
                    BoundBlockStatement loweredHelper = Lowerer.Lower(structuredHelper);
                    functionBodies.Add(helperSymbol, loweredHelper);
                    structuredBodies.Add(helperSymbol, structuredHelper);
                }
            }

            return new BoundProgram(previous, diagnostics.ToImmutable(), globalScope.MainFunction, globalScope.ScriptFunction, functionBodies.ToImmutable(), globalScope.StructTypes, globalScope.EnumTypes, structuredBodies.ToImmutable(),
                globalScope.GlobalVariables, globalScope.GlobalInitializers, externFunctions.ToImmutable(),
                globalScope.AttributeTypes, globalScope.AttributeMetadata);
        }

        #endregion

        #region Internal Methods

        /// <summary>
        /// The name an imp member is declared under.
        /// </summary>
        /// <remarks>
        /// Qualification lives in the name because a function is identified by its name alone — the scope's
        /// function table, the emitter's method map and both bound-program dictionaries all key off it, so
        /// two types could not otherwise each have a <c>new</c>.
        /// <para>
        /// <c>__</c> rather than <c>::</c> or <c>.</c>: it is a legal identifier in C, C# and CLI metadata,
        /// so it survives all four backends with no sanitizer change and keeps the emitted name identical
        /// across them. <c>::</c> would decompile to invalid C#; <c>.</c> collides with the existing
        /// <c>variable.method</c> lookup.
        /// </para>
        /// </remarks>
        internal static string QualifyImpMember(string typeName, string memberName) => $"{typeName}__{memberName}";

        #endregion

        #region Private Methods

        private ImmutableArray<AttributeData> BindAttributes(
            ImmutableArray<AttributeListSyntax> lists,
            ProLangAttributeTargets target)
        {
            return AttributeBinder.Bind(
                lists,
                target,
                EvaluateAttributeConstant,
                _diagnostics,
                name => _scope.TryLookupAttribute(name, out AttributeSymbol? attr) ? attr : null,
                _recorder);
        }

        private void BindAttributeDeclaration(AttributeDeclarationSyntax syntax)
        {
            string name = syntax.Identifier.Text;

            if (AttributeBinder.IsKnownCompilerAttribute(name))
            {
                _diagnostics.ReportAttributeCannotRedefineBuiltIn(syntax.Identifier.Location, name);
                return;
            }

            ImmutableArray<AttributeData> metaAttributes = BindAttributes(syntax.AttributeLists, ProLangAttributeTargets.Attribute);

            ProLangAttributeTargets validTargets = ProLangAttributeTargets.All;
            bool repeatable = false;

            AttributeData? usageAttr = metaAttributes.FirstOrDefault(
                static a => string.Equals(a.Name, "attribute_usage", StringComparison.Ordinal));
            if (usageAttr is not null)
            {
                string? targetsText = usageAttr.GetStringArgument("targets", positionalIndex: 0);
                if (targetsText is not null && AttributeBinder.TryParseTargets(targetsText, out ProLangAttributeTargets parsedTargets, out _))
                {
                    validTargets = parsedTargets;
                }

                bool? rep = usageAttr.GetBoolArgument("repeatable", positionalIndex: 1);
                if (rep.HasValue)
                {
                    repeatable = rep.Value;
                }
            }

            ImmutableArray<ParameterSymbol>.Builder parameters = ImmutableArray.CreateBuilder<ParameterSymbol>(syntax.Parameters.Count);
            HashSet<string> seenNames = new HashSet<string>(StringComparer.Ordinal);
            bool seenDefault = false;

            foreach (ParameterSyntax parameterSyntax in syntax.Parameters)
            {
                string paramName = parameterSyntax.Identifier.Text;
                TypeSymbol paramType = BindTypeClause(parameterSyntax.Type);

                if (!seenNames.Add(paramName))
                {
                    _diagnostics.ReportParameterAlreadyDeclared(parameterSyntax.Location, paramName);
                    continue;
                }

                if (paramType != TypeSymbol.Error && !IsSupportedCustomAttributeParameterType(paramType))
                {
                    _diagnostics.ReportAttributeUnsupportedParameterType(parameterSyntax.Type.Location, name, paramName, paramType);
                }

                bool hasDefault = parameterSyntax.DefaultValue is not null;
                object? defaultValue = null;

                if (hasDefault)
                {
                    seenDefault = true;
                    defaultValue = BindConstantDefaultValue(parameterSyntax.DefaultValue!, paramName, paramType);
                }
                else if (seenDefault)
                {
                    _diagnostics.ReportRequiredParameterAfterOptional(parameterSyntax.Identifier.Location, paramName);
                }

                parameters.Add(new ParameterSymbol(paramName, paramType, parameters.Count, defaultValue));
            }

            AttributeSymbol symbol = new AttributeSymbol(name, parameters.ToImmutable(), validTargets, repeatable, syntax)
            {
                Documentation = DocumentationFor(syntax),
                Attributes = metaAttributes,
            };

            if (!_scope.TryDeclareAttribute(symbol))
            {
                _diagnostics.ReportAttributeAlreadyDeclared(syntax.Identifier.Location, name);
                return;
            }

            _recorder?.RecordSymbol(syntax.Identifier.Location, symbol, OccurrenceKind.Definition);
            _attributeTypes ??= ImmutableArray.CreateBuilder<AttributeSymbol>();
            _attributeTypes.Add(symbol);
        }

        private static bool IsSupportedCustomAttributeParameterType(TypeSymbol type)
        {
            if (type is EnumSymbol)
            {
                return true;
            }

            return type == TypeSymbol.Int
                || type == TypeSymbol.UInt32
                || type == TypeSymbol.Int64
                || type == TypeSymbol.UInt64
                || type == TypeSymbol.Int8
                || type == TypeSymbol.UInt8
                || type == TypeSymbol.Int16
                || type == TypeSymbol.UInt16
                || type == TypeSymbol.Bool
                || type == TypeSymbol.Char
                || type == TypeSymbol.String
                || type == TypeSymbol.Float32
                || type == TypeSymbol.Float64
                || type == TypeSymbol.Float;
        }

        private BoundExpression BindAttributeQueryCall(
            CallExpressionSyntax syntax,
            ExpressionSyntax[] argumentSyntaxes,
            int namedArgumentCount)
        {
            string name = syntax.Identifier.Text;

            if (namedArgumentCount > 0)
            {
                _diagnostics.ReportWrongArgumentCount(syntax.Location, name, argumentSyntaxes.Length, argumentSyntaxes.Length);
                return new BoundErrorExpression();
            }

            bool isTwoArg = string.Equals(name, "has_attr", StringComparison.Ordinal)
                || string.Equals(name, "attr_count", StringComparison.Ordinal);
            if (isTwoArg)
            {
                if (argumentSyntaxes.Length != 2)
                {
                    _diagnostics.ReportWrongArgumentCount(syntax.Location, name, 2, argumentSyntaxes.Length);
                    return new BoundErrorExpression();
                }

                BoundExpression targetArg = BindConversion(argumentSyntaxes[0], TypeSymbol.String);
                BoundExpression attrArg = BindConversion(argumentSyntaxes[1], TypeSymbol.String);

                object? targetConst = TryFoldConstant(targetArg);
                object? attrConst = TryFoldConstant(attrArg);
                if (targetConst is string targetStr && attrConst is string attrStr)
                {
                    if (string.Equals(name, "has_attr", StringComparison.Ordinal))
                    {
                        return new BoundLiteralExpression(AttributeMetadataBuilder.EvaluateHas(_attributeMetadata, targetStr, attrStr));
                    }

                    return new BoundLiteralExpression(AttributeMetadataBuilder.EvaluateCount(_attributeMetadata, targetStr, attrStr));
                }

                string helperName = string.Equals(name, "has_attr", StringComparison.Ordinal)
                    ? AttributeMetadataBuilder.HelperHasName
                    : AttributeMetadataBuilder.HelperCountName;
                FunctionSymbol helper = GetOrCreateAttrHelper(helperName);

                return new BoundCallExpression(helper, ImmutableArray.Create(targetArg, attrArg));
            }

            if (argumentSyntaxes.Length != 3 && argumentSyntaxes.Length != 4)
            {
                _diagnostics.ReportWrongArgumentCount(syntax.Location, name, 3, argumentSyntaxes.Length);
                return new BoundErrorExpression();
            }

            BoundExpression getTargetArg = BindConversion(argumentSyntaxes[0], TypeSymbol.String);
            BoundExpression getAttrArg = BindConversion(argumentSyntaxes[1], TypeSymbol.String);
            BoundExpression getFieldArg = BindConversion(argumentSyntaxes[2], TypeSymbol.String);
            BoundExpression getIndexArg = argumentSyntaxes.Length == 4
                ? BindConversion(argumentSyntaxes[3], TypeSymbol.Int)
                : new BoundLiteralExpression(0);

            object? getTargetConst = TryFoldConstant(getTargetArg);
            object? getAttrConst = TryFoldConstant(getAttrArg);
            object? getFieldConst = TryFoldConstant(getFieldArg);
            object? getIndexConst = TryFoldConstant(getIndexArg);

            if (getTargetConst is string ts && getAttrConst is string asStr && getFieldConst is string fs && getIndexConst is int idx)
            {
                if (string.Equals(name, "attr_get_int", StringComparison.Ordinal))
                {
                    return new BoundLiteralExpression(AttributeMetadataBuilder.EvaluateGetInt(_attributeMetadata, ts, asStr, fs, idx));
                }

                if (string.Equals(name, "attr_get_bool", StringComparison.Ordinal))
                {
                    return new BoundLiteralExpression(AttributeMetadataBuilder.EvaluateGetBool(_attributeMetadata, ts, asStr, fs, idx));
                }

                return new BoundLiteralExpression(AttributeMetadataBuilder.EvaluateGetString(_attributeMetadata, ts, asStr, fs, idx));
            }

            string getHelperName = name switch
            {
                "attr_get_int" => AttributeMetadataBuilder.HelperGetIntName,
                "attr_get_bool" => AttributeMetadataBuilder.HelperGetBoolName,
                _ => AttributeMetadataBuilder.HelperGetStringName,
            };
            FunctionSymbol getHelper = GetOrCreateAttrHelper(getHelperName);

            return new BoundCallExpression(getHelper, ImmutableArray.Create(getTargetArg, getAttrArg, getFieldArg, getIndexArg));
        }

        private FunctionSymbol GetOrCreateAttrHelper(string helperName)
        {
            if (_sharedAttrHelpers is not null)
            {
                if (!_sharedAttrHelpers.TryGetValue(helperName, out FunctionSymbol? existing))
                {
                    existing = AttributeMetadataBuilder.CreateHelperSymbol(helperName);
                    _sharedAttrHelpers[helperName] = existing;
                }

                return existing;
            }

            return AttributeMetadataBuilder.CreateHelperSymbol(helperName);
        }

        private (object? Value, TypeSymbol Type) EvaluateAttributeConstant(ExpressionSyntax syntax)
        {
            BoundExpression bound = BindExpression(syntax);
            if (bound.Type == TypeSymbol.Error)
            {
                return (null, TypeSymbol.Error);
            }

            return (TryFoldConstant(bound), bound.Type);
        }

        private BoundExpression BindArrayExpression(ArrayExpressionSyntax syntax, TypeSymbol? expectedType = null)
        {
            if (expectedType is FixedArrayTypeSymbol expectedFixed)
            {
                if (syntax.Elements.Count != expectedFixed.Length)
                {
                    _diagnostics.ReportFixedArrayLengthMismatch(syntax.Location, expectedFixed, expectedFixed.Length, syntax.Elements.Count);
                }

                ImmutableArray<BoundExpression>.Builder fixedElements = ImmutableArray.CreateBuilder<BoundExpression>(syntax.Elements.Count);
                foreach (ExpressionSyntax element in syntax.Elements)
                {
                    BoundExpression boundElement = BindExpression(element, expectedFixed.ElementType);
                    fixedElements.Add(BindConversion(element.Location, boundElement, expectedFixed.ElementType));
                }

                return new BoundArrayExpression(fixedElements.ToImmutable(), expectedFixed);
            }

            if (expectedType is SliceTypeSymbol expectedSlice)
            {
                ImmutableArray<BoundExpression>.Builder sliceElements = ImmutableArray.CreateBuilder<BoundExpression>(syntax.Elements.Count);
                foreach (ExpressionSyntax element in syntax.Elements)
                {
                    BoundExpression boundElement = BindExpression(element, expectedSlice.ElementType);
                    sliceElements.Add(BindConversion(element.Location, boundElement, expectedSlice.ElementType));
                }

                FixedArrayTypeSymbol backingFixed = new FixedArrayTypeSymbol(expectedSlice.ElementType, sliceElements.Count);

                return new BoundArrayExpression(sliceElements.ToImmutable(), backingFixed);
            }

            if (expectedType is not null && expectedType.Name == "array" && expectedType.TypeArguments.Length == 1)
            {
                TypeSymbol legacyElementType = expectedType.TypeArguments[0];
                ImmutableArray<BoundExpression>.Builder legacyElements = ImmutableArray.CreateBuilder<BoundExpression>(syntax.Elements.Count);
                foreach (ExpressionSyntax element in syntax.Elements)
                {
                    BoundExpression boundElement = BindExpression(element, legacyElementType);
                    legacyElements.Add(BindConversion(element.Location, boundElement, legacyElementType));
                }

                return new BoundArrayExpression(legacyElements.ToImmutable(), TypeSymbol.Array.WithArgs(legacyElementType));
            }

            if (syntax.Elements.Count == 0)
            {
                _diagnostics.ReportCannotInferEmptyArrayElementType(syntax.Location);

                return new BoundErrorExpression();
            }

            ImmutableArray<BoundExpression>.Builder inferredElements = ImmutableArray.CreateBuilder<BoundExpression>(syntax.Elements.Count);
            BoundExpression first = BindExpression(syntax.Elements[0]);
            TypeSymbol inferredElementType = first.Type == TypeSymbol.Error ? TypeSymbol.Error : first.Type;
            inferredElements.Add(first);

            for (int i = 1; i < syntax.Elements.Count; i++)
            {
                ExpressionSyntax element = syntax.Elements[i];
                BoundExpression boundElement = BindExpression(element, inferredElementType);
                inferredElements.Add(BindConversion(element.Location, boundElement, inferredElementType));
            }

            FixedArrayTypeSymbol inferredFixed = new FixedArrayTypeSymbol(inferredElementType, inferredElements.Count);

            return new BoundArrayExpression(inferredElements.ToImmutable(), inferredFixed);
        }

        private BoundExpression BindArrayRepeatExpression(ArrayRepeatExpressionSyntax syntax, TypeSymbol? expectedType = null)
        {
            (object? countObj, TypeSymbol countType) = EvaluateAttributeConstant(syntax.CountExpression);
            if (countObj is not int count || count < 0)
            {
                if (countType != TypeSymbol.Error)
                {
                    _diagnostics.ReportFixedArrayLengthMustBeNonNegativeConstant(syntax.CountExpression.Location);
                }

                return new BoundErrorExpression();
            }

            TypeSymbol? expectedElemType = expectedType switch
            {
                FixedArrayTypeSymbol fa => fa.ElementType,
                SliceTypeSymbol sl => sl.ElementType,
                _ => null,
            };

            BoundExpression boundValue = expectedElemType is not null
                ? BindExpression(syntax.ValueExpression, expectedElemType)
                : BindExpression(syntax.ValueExpression);
            TypeSymbol elementType = expectedElemType ?? boundValue.Type;

            if (expectedElemType is not null)
            {
                boundValue = BindConversion(syntax.ValueExpression.Location, boundValue, expectedElemType);
            }

            if (expectedType is FixedArrayTypeSymbol expectedFixed && count != expectedFixed.Length)
            {
                _diagnostics.ReportFixedArrayLengthMismatch(syntax.Location, expectedFixed, expectedFixed.Length, count);

                return new BoundArrayRepeatExpression(boundValue, count, expectedFixed);
            }

            FixedArrayTypeSymbol fixedType = new FixedArrayTypeSymbol(elementType, count);

            return new BoundArrayRepeatExpression(boundValue, count, fixedType);
        }

        /// <summary>
        /// <c>Type-&gt;member</c> with no argument list: the function itself, as a value.
        /// </summary>
        private BoundExpression BindArrowAccessExpression(ArrowAccessExpressionSyntax syntax)
        {
            string memberName = syntax.Name.Text;

            if (!TryResolveArrowReceiverAsType(syntax.Expression, out string? typeName, out _))
            {
                // A value on the left would mean a bound method, and a ProLang function value is a bare
                // pointer with a null delegate target — there is nowhere to keep the receiver.
                BoundExpression receiver = BindExpression(syntax.Expression);
                string? owner = receiver.Type == TypeSymbol.Error ? null : ImpKeyFor(receiver.Type);

                if (owner is not null)
                {
                    _diagnostics.ReportCannotTakeBoundMethodReference(syntax.Name.Location, owner, memberName);
                }

                return new BoundErrorExpression();
            }

            if (!_scope.TryLookupFunction(QualifyImpMember(typeName, memberName), out FunctionSymbol? function) || function is null)
            {
                _diagnostics.ReportUndefinedImpFunction(syntax.Name.Location, typeName, memberName);
                return new BoundErrorExpression();
            }

            return BindFunctionReference(function, syntax.Name.Location);
        }

        private BoundExpression BindArrowCallExpression(ArrowCallExpressionSyntax syntax, TypeSymbol? expectedType = null)
        {
            string memberName = syntax.Name.Text;

            ExpressionSyntax[] argumentSyntaxes = new ExpressionSyntax[syntax.Arguments.Count];
            SyntaxToken?[] argumentNames = new SyntaxToken?[syntax.Arguments.Count];
            int namedArgumentCount = 0;

            for (int i = 0; i < syntax.Arguments.Count; i++)
            {
                if (syntax.Arguments[i] is NamedArgumentSyntax named)
                {
                    argumentSyntaxes[i] = named.Expression;
                    argumentNames[i] = named.Identifier;
                    namedArgumentCount++;
                }
                else
                {
                    argumentSyntaxes[i] = syntax.Arguments[i];

                    if (namedArgumentCount > 0)
                    {
                        _diagnostics.ReportPositionalArgumentAfterNamed(syntax.Arguments[i].Location);
                        return new BoundErrorExpression();
                    }
                }
            }

            BoundExpression? receiver = null;
            string typeName;
            TypeSymbol[] receiverTypeArgs = [];

            if (TryResolveArrowReceiverAsType(syntax.Expression, out typeName, out ImmutableArray<TypeSyntax> receiverTypeSyntaxes))
            {
                // `Rect->new(...)` or `List<int>->new(...)` — nothing to bind on the left.
                if (receiverTypeSyntaxes.Length > 0)
                {
                    receiverTypeArgs = receiverTypeSyntaxes.Select(t => BindTypeSyntax(t)).ToArray();
                }
            }
            else
            {
                receiver = BindExpression(syntax.Expression);

                if (receiver.Type == TypeSymbol.Error)
                {
                    return new BoundErrorExpression();
                }

                if (ImpKeyFor(receiver.Type) is not { } key)
                {
                    return new BoundErrorExpression();
                }

                typeName = key;
                if (receiver.Type is StructSymbol { OriginalGeneric: not null } instantiatedReceiver)
                {
                    receiverTypeArgs = instantiatedReceiver.TypeArgs.ToArray();
                }
            }

            if (!_scope.TryLookupFunction(QualifyImpMember(typeName, memberName), out FunctionSymbol? function) || function is null)
            {
                _diagnostics.ReportUndefinedImpFunction(syntax.Name.Location, typeName, memberName);
                return new BoundErrorExpression();
            }

            // Calling an instance method on the type is allowed when the receiver is passed explicitly —
            // `Rect->area(r)` means the same as `r->area()`. It is only an error when the argument count
            // shows the receiver was forgotten.
            if (receiver is null && function.IsInstanceMethod && syntax.Arguments.Count < function.Parameters.Length)
            {
                _diagnostics.ReportInstanceMethodCalledOnType(syntax.Name.Location, typeName, memberName);
                return new BoundErrorExpression();
            }

            if (receiver is not null && !function.IsInstanceMethod)
            {
                _diagnostics.ReportAssociatedFunctionCalledOnValue(syntax.Name.Location, typeName, memberName);
                return new BoundErrorExpression();
            }

            _recorder?.RecordSymbol(syntax.Name.Location, function, OccurrenceKind.Reference);

            ImmutableArray<BoundExpression>.Builder boundArguments = ImmutableArray.CreateBuilder<BoundExpression>();
            foreach (ExpressionSyntax argument in argumentSyntaxes)
            {
                boundArguments.Add(BindExpression(argument));
            }

            return BindResolvedCall(
                syntax.Location,
                syntax.Name.Location,
                function,
                receiver,
                syntax.Expression.Location,
                receiverTypeArgs,
                syntax.TypeArguments,
                [.. argumentSyntaxes.Select(a => a.Location)],
                argumentNames,
                boundArguments,
                namedArgumentCount,
                expectedType);
        }

        private BoundExpression BindAddressOfExpression(AddressOfExpressionSyntax syntax)
        {
            BoundExpression operand = BindExpression(syntax.Operand);
            if (operand.Type == TypeSymbol.Error)
            {
                return new BoundErrorExpression();
            }

            bool isAddressable = operand is BoundVariableExpression
                || operand is BoundFieldAccessExpression
                || operand is BoundDereferenceExpression
                || (operand is BoundIndexExpression idx && idx.Expression.Type.Name != "map");

            if (!isAddressable)
            {
                _diagnostics.ReportCannotTakeAddressOfExpression(syntax.Operand.Location);
                return new BoundErrorExpression();
            }

            if (syntax.IsMutable)
            {
                if (operand is BoundDereferenceExpression deref && !deref.PointerType.IsMutable)
                {
                    _diagnostics.ReportCannotWriteThroughReadOnlyPointer(syntax.Operand.Location, deref.PointerType);
                    return new BoundErrorExpression();
                }

                if (operand is BoundIndexExpression indexExpr)
                {
                    if (indexExpr.Expression.Type is SliceTypeSymbol { IsMutable: false } readOnlySlice)
                    {
                        _diagnostics.ReportCannotMutateReadOnlySlice(syntax.Operand.Location, readOnlySlice);
                        return new BoundErrorExpression();
                    }

                    if (indexExpr.Expression.Type is PointerTypeSymbol { IsMutable: false } readOnlyPointer)
                    {
                        _diagnostics.ReportCannotWriteThroughReadOnlyPointer(syntax.Operand.Location, readOnlyPointer);
                        return new BoundErrorExpression();
                    }
                }

                if (operand is BoundFieldAccessExpression fieldAccess)
                {
                    if (IsThroughReadOnlySlice(fieldAccess.Expression, out SliceTypeSymbol? readOnlySlice))
                    {
                        _diagnostics.ReportCannotMutateReadOnlySlice(syntax.Operand.Location, readOnlySlice!);
                        return new BoundErrorExpression();
                    }

                    if (IsThroughReadOnlyPointer(fieldAccess.Expression, out PointerTypeSymbol? readOnlyPointer))
                    {
                        _diagnostics.ReportCannotWriteThroughReadOnlyPointer(syntax.Operand.Location, readOnlyPointer!);
                        return new BoundErrorExpression();
                    }
                }
            }

            PointerTypeSymbol pointerType = new PointerTypeSymbol(operand.Type, syntax.IsMutable);

            return new BoundAddressOfExpression(operand, pointerType);
        }

        private BoundExpression BindAllegrexIntrinsicCall(
            CallExpressionSyntax syntax,
            (TypeSymbol ReturnType, TypeSymbol[] ParameterTypes) spec,
            ExpressionSyntax[] argumentSyntaxes,
            int namedArgumentCount)
        {
            if (namedArgumentCount > 0)
            {
                _diagnostics.ReportNamedArgumentNotSupported(syntax.Identifier.Location, syntax.Identifier.Text);
                return new BoundErrorExpression();
            }

            if (argumentSyntaxes.Length != spec.ParameterTypes.Length)
            {
                _diagnostics.ReportWrongArgumentCount(
                    syntax.Location,
                    syntax.Identifier.Text,
                    spec.ParameterTypes.Length,
                    argumentSyntaxes.Length);
                return new BoundErrorExpression();
            }

            ImmutableArray<BoundExpression>.Builder boundArguments = ImmutableArray.CreateBuilder<BoundExpression>(argumentSyntaxes.Length);
            for (int i = 0; i < argumentSyntaxes.Length; i++)
            {
                BoundExpression boundArg = BindConversion(argumentSyntaxes[i], spec.ParameterTypes[i]);
                boundArguments.Add(boundArg);
            }

            return new BoundAllegrexIntrinsicExpression(syntax.Identifier.Text, boundArguments.ToImmutable(), spec.ReturnType);
        }

        private BoundStatement BindAsmStatement(AsmStatementSyntax syntax)
        {
            ImmutableArray<string>.Builder instructions = ImmutableArray.CreateBuilder<string>(syntax.Instructions.Length);
            foreach (SyntaxToken instructionToken in syntax.Instructions)
            {
                string text = instructionToken.Value as string ?? instructionToken.Text.Trim('"');
                instructions.Add(text);
            }

            return new BoundAsmStatement(instructions.ToImmutable());
        }

        private BoundExpression BindAssignmentExpression(AssignmentExpressionSyntax syntax)
        {
            BoundExpression boundLhs;
            BoundExpression boundRhs;

            if (syntax.OperatorToken.Kind == SyntaxKind.EqualsToken)
            {
                boundLhs = BindExpression(syntax.Left);
                boundRhs = BindExpression(syntax.Right);
            }
            else
            {
                // Desugar compound operators: x += y  →  x = x + y, freezing any sub-expressions
                // in the target lvalue so they are evaluated once, left to right.
                List<BoundStatement>? outerHoisted = _hoistedStatements;
                _hoistedStatements = null;
                boundLhs = BindExpression(syntax.Left);
                List<BoundStatement>? lhsInnerHoisted = _hoistedStatements;

                _hoistedStatements = null;
                boundRhs = BindExpression(syntax.Right);
                List<BoundStatement>? rhsInnerHoisted = _hoistedStatements;

                _hoistedStatements = outerHoisted;

                if (boundLhs.Type == TypeSymbol.Error || boundRhs.Type == TypeSymbol.Error)
                {
                    return new BoundErrorExpression();
                }

                if (!ValidateAssignableTarget(syntax.Left, boundLhs))
                {
                    return new BoundErrorExpression();
                }

                if (_canHoistCompoundTemps)
                {
                    List<BoundStatement>? freezeHoisted = null;
                    boundLhs = FreezeCompoundTarget(boundLhs, MayHaveSideEffects(boundRhs), ref freezeHoisted);

                    AppendHoistedStatements(lhsInnerHoisted);
                    AppendHoistedStatements(freezeHoisted);
                    AppendHoistedStatements(rhsInnerHoisted);
                }

                SyntaxKind binaryOpKind = syntax.OperatorToken.Kind switch
                {
                    SyntaxKind.PlusEqualsToken => SyntaxKind.PlusToken,
                    SyntaxKind.MinusEqualsToken => SyntaxKind.MinusToken,
                    SyntaxKind.StarEqualsToken => SyntaxKind.StarToken,
                    SyntaxKind.SlashEqualsToken => SyntaxKind.SlashToken,
                    _ => throw new Exception($"Unexpected compound assignment operator {syntax.OperatorToken.Kind}")
                };

                if (boundLhs.Type is PointerTypeSymbol ptrLhs
                    && (binaryOpKind == SyntaxKind.PlusToken || binaryOpKind == SyntaxKind.MinusToken)
                    && IsIntegerType(boundRhs.Type))
                {
                    BoundExpression offset = BindConversion(syntax.Right.Location, boundRhs, TypeSymbol.Int);
                    boundRhs = new BoundPointerArithmeticExpression(
                        boundLhs,
                        offset,
                        isSubtract: binaryOpKind == SyntaxKind.MinusToken,
                        ptrLhs);
                }
                else
                {
                    // Try exact match first, then numeric promotion (e.g. uint8 -= int → int - int)
                    BoundBinaryOperator? boundOp = BoundBinaryOperator.Bind(binaryOpKind, boundLhs.Type, boundRhs.Type);
                    BoundExpression rhsForBinary = boundRhs;
                    if (boundOp is null)
                    {
                        boundOp = BoundBinaryOperator.BindWithPromotion(
                            binaryOpKind, boundLhs.Type, boundRhs.Type,
                            out TypeSymbol? promotedLeft, out TypeSymbol? promotedRight);

                        if (boundOp is not null)
                        {
                            // Promote the operands so the binary expression is well-typed.
                            BoundExpression lhsForBinary = promotedLeft is not null
                                ? (BoundExpression)new BoundConversionExpression(promotedLeft, boundLhs)
                                : boundLhs;
                            rhsForBinary = promotedRight is not null
                                ? new BoundConversionExpression(promotedRight, boundRhs)
                                : boundRhs;
                            boundRhs = new BoundBinaryExpression(lhsForBinary, boundOp, rhsForBinary);
                        }
                    }
                    else
                    {
                        boundRhs = new BoundBinaryExpression(boundLhs, boundOp, rhsForBinary);
                    }

                    if (boundOp is null)
                    {
                        _diagnostics.ReportUndefinedBinaryOperator(syntax.OperatorToken.Location, syntax.OperatorToken.Text, boundLhs.Type, boundRhs.Type);
                        return new BoundErrorExpression();
                    }
                }
            }

            if (boundLhs is BoundVariableExpression variableExpression)
            {
                VariableSymbol variable = variableExpression.Variable;
                BoundExpression convertedExpression = BindConversion(syntax.Right.Location, boundRhs, variable.Type);
                return new BoundAssignmentExpression(variable, convertedExpression);
            }
            else if (boundLhs is BoundDereferenceExpression derefExpression)
            {
                if (!derefExpression.PointerType.IsMutable)
                {
                    _diagnostics.ReportCannotWriteThroughReadOnlyPointer(syntax.Left.Location, derefExpression.PointerType);
                    return new BoundErrorExpression();
                }

                BoundExpression value = BindConversion(syntax.Right.Location, boundRhs, derefExpression.PointerType.ElementType);
                return new BoundDereferenceAssignmentExpression(derefExpression.Operand, derefExpression.PointerType, value);
            }
            else if (boundLhs is BoundIndexExpression indexExpression)
            {
                if (indexExpression.Expression.Type is SliceTypeSymbol { IsMutable: false } readOnlySlice)
                {
                    _diagnostics.ReportCannotMutateReadOnlySlice(syntax.Left.Location, readOnlySlice);
                    return new BoundErrorExpression();
                }

                if (indexExpression.Expression.Type is PointerTypeSymbol { IsMutable: false } readOnlyPointer)
                {
                    _diagnostics.ReportCannotWriteThroughReadOnlyPointer(syntax.Left.Location, readOnlyPointer);
                    return new BoundErrorExpression();
                }

                BoundExpression expression = indexExpression.Expression;
                BoundExpression index = indexExpression.Index;
                TypeSymbol valueType = indexExpression.Type;
                BoundExpression value = BindConversion(syntax.Right.Location, boundRhs, valueType);

                return new BoundIndexAssignmentExpression(expression, index, value);
            }
            else if (boundLhs is BoundFieldAccessExpression fieldAccess)
            {
                if (IsThroughReadOnlySlice(fieldAccess.Expression, out SliceTypeSymbol? readOnlySlice))
                {
                    _diagnostics.ReportCannotMutateReadOnlySlice(syntax.Left.Location, readOnlySlice!);
                    return new BoundErrorExpression();
                }

                if (IsThroughReadOnlyPointer(fieldAccess.Expression, out PointerTypeSymbol? readOnlyPointer))
                {
                    _diagnostics.ReportCannotWriteThroughReadOnlyPointer(syntax.Left.Location, readOnlyPointer!);
                    return new BoundErrorExpression();
                }

                BoundExpression value = BindConversion(syntax.Right.Location, boundRhs, fieldAccess.Field.Type);
                return new BoundFieldAssignmentExpression(fieldAccess.Expression, fieldAccess.FieldName, fieldAccess.Field, value);
            }

            _diagnostics.ReportInvalidAssignmentTarget(syntax.Left.Location);

            return boundRhs;
        }

        private BoundExpression BindBinaryExpression(BinaryExpressionSyntax syntax)
        {
            if (syntax.Left is not BinaryExpressionSyntax)
            {
                BoundExpression left = BindExpression(syntax.Left);
                BoundExpression right = BindExpression(syntax.Right);
                return BindBinaryOperation(syntax, left, right);
            }

            Stack<BinaryExpressionSyntax> frames = new Stack<BinaryExpressionSyntax>();
            ExpressionSyntax current = syntax;
            while (current is BinaryExpressionSyntax binary)
            {
                frames.Push(binary);
                current = binary.Left;
            }

            BoundExpression boundLeft = BindExpression(current);
            while (frames.Count > 0)
            {
                BinaryExpressionSyntax frame = frames.Pop();
                BoundExpression boundRight = BindExpression(frame.Right);
                boundLeft = BindBinaryOperation(frame, boundLeft, boundRight);
            }

            return boundLeft;
        }

        private BoundExpression BindBinaryOperation(BinaryExpressionSyntax syntax, BoundExpression boundLeft, BoundExpression boundRight)
        {
            if (boundLeft.Type == TypeSymbol.Error || boundRight.Type == TypeSymbol.Error)
            {
                return new BoundErrorExpression();
            }

            // Comparing against null is handled ahead of the operator table, which matches on exact
            // operand types and so cannot express "any reference type, against null".
            if (boundLeft.Type == TypeSymbol.Null || boundRight.Type == TypeSymbol.Null)
            {
                return BindNullComparison(syntax, boundLeft, boundRight);
            }

            // Pointer offset arithmetic: ptr + offset, ptr - offset
            if (boundLeft.Type is PointerTypeSymbol leftPtr
                && (syntax.OperatorToken.Kind == SyntaxKind.PlusToken || syntax.OperatorToken.Kind == SyntaxKind.MinusToken)
                && IsIntegerType(boundRight.Type))
            {
                BoundExpression offset = BindConversion(syntax.Right.Location, boundRight, TypeSymbol.Int);
                return new BoundPointerArithmeticExpression(
                    boundLeft,
                    offset,
                    isSubtract: syntax.OperatorToken.Kind == SyntaxKind.MinusToken,
                    leftPtr);
            }

            // Pointer equality: *T == *T, *mut T == *T, etc.
            if (boundLeft.Type is PointerTypeSymbol ptrLeft && boundRight.Type is PointerTypeSymbol ptrRight
                && (syntax.OperatorToken.Kind == SyntaxKind.EqualsEqualsToken || syntax.OperatorToken.Kind == SyntaxKind.BangEqualsToken)
                && ptrLeft.ElementType == ptrRight.ElementType)
            {
                BoundBinaryOperator pointerEq = BoundBinaryOperator.ReferenceEquality(syntax.OperatorToken.Kind, boundLeft.Type, boundRight.Type);
                return new BoundBinaryExpression(boundLeft, pointerEq, boundRight);
            }

            BoundBinaryOperator? boundOperator = BoundBinaryOperator.Bind(syntax.OperatorToken.Kind, boundLeft.Type, boundRight.Type);

            // Fallback: try numeric promotion (e.g. uint8 - int → int - int)
            if (boundOperator is null)
            {
                boundOperator = BoundBinaryOperator.BindWithPromotion(
                    syntax.OperatorToken.Kind,
                    boundLeft.Type,
                    boundRight.Type,
                    out TypeSymbol? promotedLeft,
                    out TypeSymbol? promotedRight);

                if (boundOperator is not null)
                {
                    if (promotedLeft is not null)
                    {
                        boundLeft = new BoundConversionExpression(promotedLeft, boundLeft);
                    }

                    if (promotedRight is not null)
                    {
                        boundRight = new BoundConversionExpression(promotedRight, boundRight);
                    }
                }
            }

            if (boundOperator is null)
            {
                _diagnostics.ReportUndefinedBinaryOperator(syntax.OperatorToken.Location, syntax.OperatorToken.Text, boundLeft.Type, boundRight.Type);
                return new BoundErrorExpression();
            }

            return new BoundBinaryExpression(boundLeft, boundOperator, boundRight);
        }

        private BoundStatement BindBreakStatement(BreakStatementSyntax syntax)
        {
            if (_loopStack.Count == 0)
            {
                _diagnostics.ReportInvalidBreakOrContinue(syntax.Keyword.Location, syntax.Keyword.Text);

                return BindErrorStatement();
            }

            BoundLabel breakLabel = _loopStack.Peek().BreakLabel;

            return new BoundGotoStatement(breakLabel);
        }

        private BoundExpression BindCallExpression(CallExpressionSyntax syntax, TypeSymbol? expectedType = null)
        {
            // Separate `name: value` arguments from positional ones. Everything below works on the
            // unwrapped expressions, so nothing downstream of this method sees a NamedArgumentSyntax.
            ExpressionSyntax[] argumentSyntaxes = new ExpressionSyntax[syntax.Arguments.Count];
            SyntaxToken?[] argumentNames = new SyntaxToken?[syntax.Arguments.Count];
            int namedArgumentCount = 0;

            for (int i = 0; i < syntax.Arguments.Count; i++)
            {
                if (syntax.Arguments[i] is NamedArgumentSyntax named)
                {
                    argumentSyntaxes[i] = named.Expression;
                    argumentNames[i] = named.Identifier;
                    namedArgumentCount++;
                }
                else
                {
                    argumentSyntaxes[i] = syntax.Arguments[i];

                    if (namedArgumentCount > 0)
                    {
                        _diagnostics.ReportPositionalArgumentAfterNamed(syntax.Arguments[i].Location);
                        return new BoundErrorExpression();
                    }
                }
            }

            // Built-in generic hash & equality intrinsics (primitives/strings + structural ->hash()/->equals() hooks).
            if (string.Equals(syntax.Identifier.Text, "prolang_hash", StringComparison.Ordinal))
            {
                return BindProLangHashCall(syntax, argumentSyntaxes, namedArgumentCount);
            }

            if (string.Equals(syntax.Identifier.Text, "prolang_equals", StringComparison.Ordinal))
            {
                return BindProLangEqualsCall(syntax, argumentSyntaxes, namedArgumentCount);
            }

            // Reflection-free custom attribute metadata query builtins.
            if (string.Equals(syntax.Identifier.Text, "has_attr", StringComparison.Ordinal)
                || string.Equals(syntax.Identifier.Text, "attr_count", StringComparison.Ordinal)
                || string.Equals(syntax.Identifier.Text, "attr_get", StringComparison.Ordinal)
                || string.Equals(syntax.Identifier.Text, "attr_get_string", StringComparison.Ordinal)
                || string.Equals(syntax.Identifier.Text, "attr_get_int", StringComparison.Ordinal)
                || string.Equals(syntax.Identifier.Text, "attr_get_bool", StringComparison.Ordinal))
            {
                return BindAttributeQueryCall(syntax, argumentSyntaxes, namedArgumentCount);
            }

            if (AllegrexIntrinsics.TryGetValue(syntax.Identifier.Text, out (TypeSymbol ReturnType, TypeSymbol[] ParameterTypes) allegrexSpec))
            {
                return BindAllegrexIntrinsicCall(syntax, allegrexSpec, argumentSyntaxes, namedArgumentCount);
            }

            // Allocate a zero-initialized mutable slice: slice_alloc<T>(count) : mut [T]
            if (string.Equals(syntax.Identifier.Text, "slice_alloc", StringComparison.Ordinal)
                && syntax.Arguments.Count == 1
                && namedArgumentCount == 0)
            {
                BoundExpression sizeArg = BindConversion(argumentSyntaxes[0], TypeSymbol.Int);
                TypeSymbol? elementType = null;

                if (syntax.TypeArguments.Length == 1)
                {
                    elementType = BindTypeSyntax(syntax.TypeArguments[0]);
                }
                else if (expectedType is SliceTypeSymbol expectedSlice)
                {
                    elementType = expectedSlice.ElementType;
                }

                if (elementType is null || elementType == TypeSymbol.Error)
                {
                    _diagnostics.ReportCouldNotInferTypeArgument(syntax.Identifier.Location, "slice_alloc", "T");
                    return new BoundErrorExpression();
                }

                return new BoundSliceAllocExpression(elementType, sizeArg);
            }

            // Special case: array_new(size) creates a zero-initialized fixed-length array
            if (syntax.Identifier.Text == "array_new" && syntax.Arguments.Count == 1 && namedArgumentCount == 0)
            {
                BoundExpression sizeArg = BindExpression(argumentSyntaxes[0]);
                sizeArg = BindConversion(argumentSyntaxes[0].Location, sizeArg, TypeSymbol.Int);
                TypeSymbol elementType = TypeSymbol.Any;
                if (expectedType is not null && expectedType.Name == "array" && expectedType.TypeArguments.Length == 1)
                {
                    elementType = expectedType.TypeArguments[0];
                }
                // Also check explicit type argument on the call: array_new<int>(8)
                if (elementType == TypeSymbol.Any && syntax.TypeArguments.Length == 1)
                {
                    elementType = BindTypeSyntax(syntax.TypeArguments[0]);
                }

                return new BoundArrayNewExpression(elementType, sizeArg);
            }

            if (syntax.Arguments.Count == 1
                && namedArgumentCount == 0
                && !_scope.TryLookupFunction(syntax.Identifier.Text, out _)
                && LookupType(syntax.Identifier.Text) is TypeSymbol type)
            {
                return BindConversion(argumentSyntaxes[0], type, true);
            }

            // Calling a variable or parameter that holds a function value. Checked before the function
            // table so that a handler named after the function it defaults to still calls the value it
            // was given, not the function that shares its name.
            if (_scope.TryLookupVariable(syntax.Identifier.Text, out VariableSymbol? callee)
                && callee?.Type is FunctionTypeSymbol calleeType)
            {
                return BindIndirectCall(syntax, argumentSyntaxes, argumentNames, namedArgumentCount,
                    callee, calleeType);
            }

            ImmutableArray<BoundExpression>.Builder boundArguments = ImmutableArray.CreateBuilder<BoundExpression>();

            foreach (ExpressionSyntax argument in argumentSyntaxes)
            {
                BoundExpression boundArgument = BindExpression(argument);
                boundArguments.Add(boundArgument);
            }

            if (!_scope.TryLookupFunction(syntax.Identifier.Text, out FunctionSymbol? function))
            {
                DotNetFunctionSymbol? dotNetFunc = TryResolveDotNetFunction(syntax.Identifier.Text, boundArguments.Count);
                if (dotNetFunc is not null)
                {
                    function = dotNetFunc;
                }
                else
                {
                    _diagnostics.ReportUndefinedFunction(syntax.Identifier.Location, syntax.Identifier.Text);
                    return new BoundErrorExpression();
                }
            }

            // Recorded before generic instantiation replaces the symbol, so the occurrence names the
            // function as it is written in the source rather than DynArray_push<int>.
            _recorder?.RecordSymbol(syntax.Identifier.Location, function, OccurrenceKind.Reference);

            return BindResolvedCall(
                syntax.Location,
                syntax.Identifier.Location,
                function!,
                receiver: null,
                receiverLocation: default,
                receiverTypeArgs: [],
                syntax.TypeArguments,
                [.. syntax.Arguments.Select(a => a.Location)],
                argumentNames,
                boundArguments,
                namedArgumentCount,
                expectedType);
        }

        private BoundExpression BindCastExpression(CastExpressionSyntax syntax)
        {
            BoundExpression expression = BindExpression(syntax.Expression);
            TypeSymbol targetType = BindTypeClause(syntax.Type);

            if (expression.Type == TypeSymbol.Error || targetType is null || targetType == TypeSymbol.Error)
            {
                return new BoundErrorExpression();
            }

            // Cast expressions work from `any`, between pointer types (`*T` / `*mut T`), and between pointers and integers.
            bool isPointerCast =
                (expression.Type is PointerTypeSymbol && targetType is PointerTypeSymbol) ||
                (expression.Type is PointerTypeSymbol && IsIntegerType(targetType)) ||
                (IsIntegerType(expression.Type) && targetType is PointerTypeSymbol);

            if (expression.Type != TypeSymbol.Any && !isPointerCast)
            {
                _diagnostics.ReportCanOnlyCastFromAnyType(syntax.Location, expression.Type);
                return new BoundErrorExpression();
            }

            return new BoundCastExpression(expression, targetType);
        }

        private BoundExpression BindDereferenceExpression(DereferenceExpressionSyntax syntax)
        {
            BoundExpression operand = BindExpression(syntax.Operand);
            if (operand.Type == TypeSymbol.Error)
            {
                return new BoundErrorExpression();
            }

            if (operand.Type is not PointerTypeSymbol pointerType)
            {
                _diagnostics.ReportCannotDereferenceType(syntax.Operand.Location, operand.Type);
                return new BoundErrorExpression();
            }

            return new BoundDereferenceExpression(operand, pointerType);
        }

        /// <summary>
        /// Binds a parameter's default value and reduces it to the constant the call site will use.
        /// </summary>
        /// <remarks>
        /// Restricted to constants deliberately. Storing a bound expression instead would mean
        /// re-emitting it in the caller's scope, where the names it referred to may not exist and,
        /// worse, may exist and mean something else. A constant has neither problem, and it is all a
        /// default value needs to be: <c>pad: int = 0</c>, <c>bold: bool = false</c>,
        /// <c>align: int = Align.START</c>.
        /// </remarks>
        private object? BindConstantDefaultValue(ExpressionSyntax syntax, string parameterName, TypeSymbol parameterType)
        {
            BoundExpression bound = BindExpression(syntax);

            if (bound.Type == TypeSymbol.Error)
            {
                return null;
            }

            BoundExpression converted = BindConversion(syntax.Location, bound, parameterType);
            object? value = TryFoldConstant(converted);

            if (value is null)
            {
                _diagnostics.ReportDefaultValueMustBeConstant(syntax.Location, parameterName);
            }

            return value;
        }

        private BoundStatement BindContinueStatement(ContinueStatementSyntax syntax)
        {
            if (_loopStack.Count == 0)
            {
                _diagnostics.ReportInvalidBreakOrContinue(syntax.Keyword.Location, syntax.Keyword.Text);

                return BindErrorStatement();
            }

            BoundLabel continueLabel = _loopStack.Peek().ContinueLabel;

            return new BoundGotoStatement(continueLabel);
        }

        private BoundExpression BindConversion(ExpressionSyntax syntax, TypeSymbol type, bool allowExplicit = false)
        {
            BoundExpression expression = BindExpression(syntax, expectedType: type);

            return BindConversion(syntax.Location, expression, type, allowExplicit);
        }

        private BoundExpression BindConversion(TextLocation diagnosticLocation, BoundExpression expression, TypeSymbol type, bool allowExplicit = false)
        {
            //this is for values that can fit into 32-bit integer
            if (expression is BoundLiteralExpression intLiteral && intLiteral.Value is int)
            {
                int v = Convert.ToInt32(intLiteral.Value);

                if (type == TypeSymbol.Int8 && v >= sbyte.MinValue && v <= sbyte.MaxValue)
                {
                    return new BoundLiteralExpression((sbyte)v);
                }

                if (type == TypeSymbol.UInt8 && v >= byte.MinValue && v <= byte.MaxValue)
                {
                    return new BoundLiteralExpression((byte)v);
                }

                if (type == TypeSymbol.Int16 && v >= short.MinValue && v <= short.MaxValue)
                {
                    return new BoundLiteralExpression((short)v);
                }

                if (type == TypeSymbol.UInt16 && v >= ushort.MinValue && v <= ushort.MaxValue)
                {
                    return new BoundLiteralExpression((ushort)v);
                }

                if (type == TypeSymbol.Char && v >= 0 && v <= char.MaxValue)
                {
                    return new BoundLiteralExpression((char)v);
                }

                if (type == TypeSymbol.UInt32 && v >= 0)
                {
                    return new BoundLiteralExpression((uint)v);
                }

                if (type == TypeSymbol.UInt64 && (ulong)v >= ulong.MinValue && (ulong)v <= ulong.MaxValue)
                {
                    return new BoundLiteralExpression((ulong)v);
                }

                if (type == TypeSymbol.Int64)
                {
                    return new BoundLiteralExpression((long)v);
                }
            }

            // Smart coercion for float64 literals assigned to float32/float targets
            if (expression is BoundLiteralExpression dblLit && dblLit.Value is double dv)
            {
                if (type == TypeSymbol.Float32)
                {
                    return new BoundLiteralExpression((float)dv);
                }

                if (type == TypeSymbol.Float || type == TypeSymbol.Float64)
                {
                    return new BoundLiteralExpression(dv);
                }
            }

            // Smart coercion for float32 literals assigned to float64/float targets
            if (expression is BoundLiteralExpression fltLit && fltLit.Value is float fv)
            {
                if (type == TypeSymbol.Float64 || type == TypeSymbol.Float)
                {
                    return new BoundLiteralExpression((double)fv);
                }

                if (type == TypeSymbol.Float32)
                {
                    return new BoundLiteralExpression(fv);
                }
            }

            if (expression.Type == type)
            {
                return expression;
            }

            // Conversions to and from `any` are always allowed without an explicit cast, because
            // `any` carries no information to lose. A .NET value is System.Object at the IL level and
            // was itself typed `any` until DotNetTypeSymbol existed, so it takes the same path —
            // otherwise giving those values their real type would silently start rejecting programs
            // that compiled before, such as `let g: string = Guid.NewGuid()`.
            if (type == TypeSymbol.Any || type is DotNetTypeSymbol)
            {
                return new BoundConversionExpression(type, expression);
            }

            if (expression.Type == TypeSymbol.Any || expression.Type is DotNetTypeSymbol)
            {
                return new BoundConversionExpression(type, expression);
            }

            Conversion conversion = Conversion.Classify(expression.Type, type);

            if (!conversion.Exists)
            {
                if (expression.Type != TypeSymbol.Error && type != TypeSymbol.Error)
                {
                    _diagnostics.ReportCannotConvert(diagnosticLocation, expression.Type, type);
                }

                return new BoundErrorExpression();
            }

            if (!allowExplicit && conversion.IsExplicit)
            {
                _diagnostics.ReportCannotConvertImplicitly(diagnosticLocation, expression.Type, type);
            }

            if (conversion.IsIdentity)
            {
                return expression;
            }

            return new BoundConversionExpression(type, expression);
        }

        private BoundExpression BindDotNetFunctionCall(
            MethodCallExpressionSyntax syntax,
            DotNetFunctionSymbol function,
            SeparatedSyntaxList<ExpressionSyntax> arguments)
        {
            ImmutableArray<BoundExpression>.Builder boundArguments = ImmutableArray.CreateBuilder<BoundExpression>();

            foreach (ExpressionSyntax argument in arguments)
            {
                BoundExpression boundArgument = BindExpression(argument);
                boundArguments.Add(boundArgument);
            }

            if (arguments.Count != function.Parameters.Length)
            {
                _diagnostics.ReportWrongArgumentCount(syntax.Location, function.Name, function.Parameters.Length,
                    arguments.Count);
                return new BoundErrorExpression();
            }

            for (int i = 0; i < arguments.Count; i++)
            {
                TextLocation argumentLocation = arguments[i].Location;
                BoundExpression argument = boundArguments[i];
                ParameterSymbol parameter = function.Parameters[i];

                boundArguments[i] = BindConversion(argumentLocation, argument, parameter.Type);
            }

            return new BoundCallExpression(function, boundArguments.ToImmutable());
        }

        /// <summary>
        /// Binds a call to a .NET function.
        /// </summary>
        /// <summary>
        /// Binds an instance call on a value whose .NET type is known.
        /// </summary>
        /// <remarks>
        /// The receiver becomes the first argument. <c>callvirt</c> expects it on the stack below the
        /// arguments, and the emitter pushes a call's arguments in order, so putting it first there
        /// produces exactly the right sequence without the emitter needing a separate notion of a
        /// receiver.
        /// </remarks>
        private BoundExpression BindDotNetInstanceCall(
            MethodCallExpressionSyntax syntax,
            BoundExpression receiver,
            DotNetFunctionSymbol method,
            SeparatedSyntaxList<ExpressionSyntax> arguments)
        {
            if (arguments.Count != method.Parameters.Length)
            {
                _diagnostics.ReportWrongMethodArgumentCount(
                    syntax.MethodName.Location, method.Name, method.Parameters.Length, arguments.Count);

                return new BoundErrorExpression();
            }

            ImmutableArray<BoundExpression>.Builder boundArguments = ImmutableArray.CreateBuilder<BoundExpression>(arguments.Count + 1);
            boundArguments.Add(receiver);

            for (int i = 0; i < arguments.Count; i++)
            {
                BoundExpression argument = BindExpression(arguments[i]);
                boundArguments.Add(BindConversion(arguments[i].Location, argument, method.Parameters[i].Type));
            }

            return new BoundCallExpression(method, boundArguments.ToImmutable());
        }

        /// <summary>
        /// Binds a .NET instance method call.
        /// </summary>
        private BoundExpression BindDotNetInstanceMethodCall(
            MethodCallExpressionSyntax syntax,
            BoundExpression receiver,
            DotNetFunctionSymbol function,
            SeparatedSyntaxList<ExpressionSyntax> arguments)
        {
            ImmutableArray<BoundExpression>.Builder boundArguments = ImmutableArray.CreateBuilder<BoundExpression>();

            // First argument is the receiver (the instance)
            boundArguments.Add(receiver);

            foreach (ExpressionSyntax argument in arguments)
            {
                boundArguments.Add(BindExpression(argument));
            }

            return new BoundCallExpression(function, boundArguments.ToImmutable());
        }

        private BoundStatement? BindElIfStatement(ElseIfClauseSyntax syntax)
        {
            BoundExpression condition = BindExpression(syntax.Condition, TypeSymbol.Bool);
            BoundStatement body = BindProLangBlockStatement((BlockStatementSyntax)syntax.Body);

            return new BoundElIfStatement(condition, body);
        }

        private EnumSymbol? DeclareEnumDeclaration(EnumDeclarationSyntax syntax)
        {
            string name = syntax.Identifier.Text;
            ImmutableArray<EnumMember>.Builder members = ImmutableArray.CreateBuilder<EnumMember>();
            HashSet<string> seenNames = new HashSet<string>(StringComparer.Ordinal);
            int nextValue = 0;

            foreach (EnumMemberSyntax memberSyntax in syntax.Members)
            {
                string memberName = memberSyntax.Identifier.Text;

                if (!seenNames.Add(memberName))
                {
                    _diagnostics.ReportSymbolAlreadyDeclared(memberSyntax.Identifier.Location, memberName);
                    continue;
                }

                if (memberSyntax.Initializer is not null)
                {
                    BoundExpression initExpr = BindExpression(memberSyntax.Initializer);
                    if (initExpr is BoundLiteralExpression literal && literal.Value is int explicitValue)
                    {
                        nextValue = explicitValue;
                    }
                }

                members.Add(new EnumMember(memberName, nextValue));
                nextValue++;
            }

            EnumSymbol enumSymbol = new EnumSymbol(name, members.ToImmutable())
            {
                Documentation = DocumentationFor(syntax),
            };

            if (_recorder is not null)
            {
                _recorder.RecordSymbol(syntax.Identifier.Location, enumSymbol, OccurrenceKind.Definition);

                // Members are matched back to their syntax by name rather than by position, because a
                // duplicate member is skipped above and would otherwise shift every one after it.
                foreach (EnumMemberSyntax memberSyntax in syntax.Members)
                {
                    EnumMember? member = enumSymbol.FindMember(memberSyntax.Identifier.Text);

                    if (member is not null)
                    {
                        _recorder.RecordSymbol(memberSyntax.Identifier.Location,
                            _recorder.GetEnumMember(enumSymbol, member), OccurrenceKind.Definition);
                    }
                }
            }

            _enumTypes ??= ImmutableArray.CreateBuilder<EnumSymbol>();

            if (!_scope.TryDeclareEnumType(enumSymbol))
            {
                _diagnostics.ReportSymbolAlreadyDeclared(syntax.Identifier.Location, name);
                return null;
            }

            _enumTypes.Add(enumSymbol);
            return enumSymbol;
        }

        private void BindEnumAttributes(EnumDeclarationSyntax syntax, EnumSymbol enumSymbol)
        {
            ImmutableArray<AttributeData> enumAttributes = BindAttributes(syntax.AttributeLists, ProLangAttributeTargets.Enum);
            ImmutableArray<EnumMember>.Builder updatedMembers = ImmutableArray.CreateBuilder<EnumMember>(enumSymbol.Members.Length);
            Dictionary<string, EnumMemberSyntax> syntaxByName = new Dictionary<string, EnumMemberSyntax>(StringComparer.Ordinal);

            foreach (EnumMemberSyntax memberSyntax in syntax.Members)
            {
                syntaxByName.TryAdd(memberSyntax.Identifier.Text, memberSyntax);
            }

            foreach (EnumMember member in enumSymbol.Members)
            {
                ImmutableArray<AttributeData> memberAttrs = syntaxByName.TryGetValue(member.Name, out EnumMemberSyntax? memberSyntax)
                    ? BindAttributes(memberSyntax.AttributeLists, ProLangAttributeTargets.EnumMember)
                    : ImmutableArray<AttributeData>.Empty;
                updatedMembers.Add(new EnumMember(member.Name, member.Value, memberAttrs));
            }

            enumSymbol.CompleteAttributes(enumAttributes, updatedMembers.ToImmutable());
        }

        private BoundStatement BindErrorStatement()
        {
            return new BoundExpressionStatement(new BoundErrorExpression());
        }

        private BoundExpression BindExpression(ExpressionSyntax syntax, bool canBeVoid = false)
        {
            return BindExpression(syntax, null, canBeVoid);
        }

        private BoundExpression BindExpression(ExpressionSyntax syntax, TypeSymbol? expectedType, bool canBeVoid = false)
        {
            BoundExpression result = BindInternalExpression(syntax, expectedType);

            // Every expression in the program passes through here, which is the whole reason the type
            // map is recorded at this one point: it gives a type to spans no symbol occurrence covers.
            // Completion after a `.` needs the type of whatever is to its left, and that is as often
            // `getBox(i)` or `arr[0]` as it is a plain name.
            _recorder?.RecordExpressionType(syntax.Location, result.Type);

            if (!canBeVoid && result.Type == TypeSymbol.Void)
            {
                _diagnostics.ReportExpressionMustHaveValue(syntax.Location);
                return new BoundErrorExpression();
            }

            return result;
        }

        private BoundExpression BindExpression(ExpressionSyntax syntax, TypeSymbol targetType)
        {
            return BindConversion(syntax, targetType);
        }

        private BoundStatement BindExpressionSyntax(ExpressionStatementSyntax syntax)
        {
            BoundExpression expression = BindExpression(syntax.Expression, true);

            return new BoundExpressionStatement(expression);
        }

        private BoundExpression BindFieldAccessExpression(FieldAccessExpressionSyntax syntax)
        {
            // Check if left side is an enum type name — must intercept before binding as variable
            if (syntax.Expression is NameExpressionSyntax nameExpr)
            {
                string candidateName = nameExpr.IdentifierToken.Text;
                if (_scope.TryLookupEnumType(candidateName, out EnumSymbol? enumSym) && enumSym is not null)
                {
                    string memberName = syntax.FieldName.Text;
                    EnumMember? member = enumSym.FindMember(memberName);
                    if (member is null)
                    {
                        _diagnostics.ReportUndefinedField(syntax.FieldName.Location, enumSym.Name, memberName);
                        return new BoundErrorExpression();
                    }

                    if (_recorder is not null)
                    {
                        _recorder.RecordSymbol(nameExpr.IdentifierToken.Location, enumSym, OccurrenceKind.TypeReference);
                        _recorder.RecordSymbol(syntax.FieldName.Location,
                            _recorder.GetEnumMember(enumSym, member), OccurrenceKind.Reference);
                    }

                    return new BoundEnumMemberExpression(enumSym, member);
                }

                // A .NET static property or field read as `Type.Member`, e.g. DateTime.Now or
                // String.Empty. DotNetInteropModule registers these as zero-argument functions named
                // "Type.Member"; without this they fell through to variable binding and were
                // reported as "Variable 'DateTime' does not exist", which named the wrong problem.
                //
                // A real variable of the same name wins, so a local cannot be shadowed by a .NET type.
                if (!_scope.TryLookupVariable(candidateName, out _)
                    && TryBindDotNetStaticMember(candidateName, syntax.FieldName.Text) is { } staticMember)
                {
                    return staticMember;
                }
            }

            BoundExpression expression = BindExpression(syntax.Expression);

            if (expression.Type == TypeSymbol.Error)
            {
                return new BoundErrorExpression();
            }

            string fieldName = syntax.FieldName.Text;

            if (string.Equals(fieldName, "len", StringComparison.Ordinal)
                && (expression.Type is FixedArrayTypeSymbol or SliceTypeSymbol || expression.Type.Name == "array"))
            {
                return new BoundLengthExpression(expression);
            }

            // If the expression type is already a StructSymbol (e.g., a concrete generic instantiation),
            // use it directly without going through the scope name lookup.
            StructSymbol? structType;
            if (expression.Type is StructSymbol directStruct)
            {
                structType = directStruct;
            }
            else if (!_scope.TryLookupType(expression.Type.Name, out structType) || structType is null)
            {
                _diagnostics.ReportInvalidFieldAccess(syntax.Expression.Location, expression.Type);
                return new BoundErrorExpression();
            }

            StructField? field = structType!.Fields.FirstOrDefault(f => f.Name == fieldName);
            if (field is null)
            {
                _diagnostics.ReportUndefinedField(syntax.FieldName.Location, structType.Name, fieldName);
                return new BoundErrorExpression();
            }

            _recorder?.RecordSymbol(syntax.FieldName.Location, field, OccurrenceKind.Reference);

            return new BoundFieldAccessExpression(expression, fieldName, field);
        }

        private BoundStatement BindForStatementSyntax(ForStatementSyntax syntax)
        {
            BoundExpression lowerBound = BindExpression(syntax.LowerBound, TypeSymbol.Int);
            BoundExpression upperBound = BindExpression(syntax.UpBound, TypeSymbol.Int);

            _scope = new BoundScope(_scope);

            VariableSymbol variable = BindVariable(syntax.Identifier, true, TypeSymbol.Int);

            BoundStatement body = BindLoopBody(syntax.Body, out BoundLabel? breakLabel, out BoundLabel? continueLabel);

            return new BoundForStatement(variable, lowerBound, upperBound, body, breakLabel, continueLabel);
        }

        /// <summary>
        /// Binds a function call by function symbol.
        /// </summary>
        private BoundExpression BindFunctionCall(
            MethodCallExpressionSyntax syntax,
            FunctionSymbol function,
            SeparatedSyntaxList<ExpressionSyntax> arguments)
        {
            ImmutableArray<BoundExpression>.Builder boundArguments = ImmutableArray.CreateBuilder<BoundExpression>();

            foreach (ExpressionSyntax argument in arguments)
            {
                BoundExpression boundArgument = BindExpression(argument);
                boundArguments.Add(boundArgument);
            }

            if (arguments.Count != function.Parameters.Length)
            {
                _diagnostics.ReportWrongArgumentCount(syntax.Location, function.Name, function.Parameters.Length,
                    arguments.Count);
                return new BoundErrorExpression();
            }

            for (int i = 0; i < arguments.Count; i++)
            {
                TextLocation argumentLocation = arguments[i].Location;
                BoundExpression argument = boundArguments[i];
                ParameterSymbol parameter = function.Parameters[i];

                boundArguments[i] = BindConversion(argumentLocation, argument, parameter.Type);
            }

            return new BoundCallExpression(function, boundArguments.ToImmutable());
        }

        private void BindFunctionDeclaration(FunctionDeclarationSyntax syntax) =>
            BindFunctionDeclaration(syntax, containingType: null);

        private void BindFunctionDeclaration(
            FunctionDeclarationSyntax syntax,
            TypeSymbol? containingType,
            ImmutableArray<TypeParameterSymbol> impTypeParameters = default)
        {
            ImmutableArray<TypeParameterSymbol>.Builder typeParamSymbols = ImmutableArray.CreateBuilder<TypeParameterSymbol>();
            int impTypeParamCount = 0;

            if (!impTypeParameters.IsDefaultOrEmpty)
            {
                foreach (TypeParameterSymbol impTp in impTypeParameters)
                {
                    typeParamSymbols.Add(impTp);
                }

                impTypeParamCount = impTypeParameters.Length;
            }

            foreach (SyntaxToken tp in syntax.TypeParameters)
            {
                typeParamSymbols.Add(new TypeParameterSymbol(tp.Text, typeParamSymbols.Count));
            }

            BoundScope savedScope = _scope;
            if (typeParamSymbols.Count > 0)
            {
                _scope = new BoundScope(_scope);
                foreach (TypeParameterSymbol tp in typeParamSymbols)
                {
                    _scope.TryDeclareTypeSymbol(tp);
                }
            }

            ImmutableArray<ParameterSymbol>.Builder parameters = ImmutableArray.CreateBuilder<ParameterSymbol>();
            HashSet<string> seenParameterNames = new HashSet<string>(StringComparer.Ordinal);

            bool sawOptionalParameter = false;

            foreach (ParameterSyntax parameterSyntax in syntax.Parameters)
            {
                string parameterName = parameterSyntax.Identifier.Text;
                TypeSymbol parameterType = BindTypeClause(parameterSyntax.Type);

                object? defaultValue = null;

                if (parameterSyntax.DefaultValue is not null)
                {
                    defaultValue = BindConstantDefaultValue(parameterSyntax.DefaultValue, parameterName, parameterType);
                    sawOptionalParameter = true;
                }
                else if (sawOptionalParameter)
                {
                    // Optional parameters have to be a suffix of the list, or omitting one in the middle
                    // would silently shift every positional argument after it.
                    _diagnostics.ReportRequiredParameterAfterOptional(parameterSyntax.Location, parameterName);
                }

                ImmutableArray<AttributeData> parameterAttributes = BindAttributes(parameterSyntax.AttributeLists, ProLangAttributeTargets.Parameter);

                if (!seenParameterNames.Add(parameterName))
                {
                    _diagnostics.ReportParameterAlreadyDeclared(parameterSyntax.Location, parameterName);
                }
                else
                {
                    ParameterSymbol parameter = new ParameterSymbol(parameterName, parameterType, parameters.Count, defaultValue)
                    {
                        Attributes = parameterAttributes,
                    };
                    parameters.Add(parameter);

                    _recorder?.RecordSymbol(parameterSyntax.Identifier.Location, parameter, OccurrenceKind.Definition);
                }
            }

            TypeSymbol type = BindTypeClause(syntax.Type) ?? TypeSymbol.Void;

            _scope = savedScope;

            string simpleName = syntax.Identifier.Text;
            ImmutableArray<ParameterSymbol> boundParameters = parameters.ToImmutable();

            // A parameter named `self` anywhere but first would be bound as an ordinary parameter and the
            // function would silently not be callable on a value, so it is rejected rather than ignored.
            for (int i = 1; i < boundParameters.Length; i++)
            {
                if (boundParameters[i].Name == SelfParameterName)
                {
                    _diagnostics.ReportSelfParameterMustBeFirst(syntax.Parameters[i].Location);
                }
            }

            bool isInstanceMethod = containingType is not null
                && boundParameters.Length > 0
                && boundParameters[0].Name == SelfParameterName;

            TypeSymbol? expectedSelfType = containingType;
            if (containingType is StructSymbol { IsGeneric: true } genericTarget && impTypeParamCount > 0)
            {
                TypeSymbol[] selfTypeArgs = impTypeParameters.Cast<TypeSymbol>().ToArray();
                expectedSelfType = genericTarget.InstantiateGeneric(selfTypeArgs);
            }

            if (isInstanceMethod && boundParameters[0].Type != expectedSelfType)
            {
                _diagnostics.ReportSelfParameterTypeMismatch(
                    syntax.Parameters[0].Location, expectedSelfType!.ToString(), boundParameters[0].Type);
            }

            if (containingType is null && boundParameters.Length > 0 && boundParameters[0].Name == SelfParameterName)
            {
                _diagnostics.ReportSelfParameterOutsideImpBlock(syntax.Parameters[0].Location);
            }

            string name = containingType is null ? simpleName : QualifyImpMember(containingType.Name, simpleName);

            ImmutableArray<AttributeData> functionAttributes = BindAttributes(syntax.AttributeLists, ProLangAttributeTargets.Function);

            if (syntax.IsExtern)
            {
                if (typeParamSymbols.Count > 0)
                {
                    _diagnostics.ReportExternFunctionCannotBeGeneric(syntax.Identifier.Location, simpleName);
                }

                bool hasExternOrPspImport = false;
                foreach (AttributeData attr in functionAttributes)
                {
                    if (string.Equals(attr.Name, "extern", StringComparison.Ordinal)
                        || string.Equals(attr.Name, "psp_import", StringComparison.Ordinal))
                    {
                        hasExternOrPspImport = true;
                        break;
                    }
                }

                if (!hasExternOrPspImport)
                {
                    _diagnostics.ReportExternFunctionRequiresAttribute(syntax.Identifier.Location, simpleName);
                }
            }

            FunctionSymbol function = new FunctionSymbol(name, boundParameters, type, syntax,
                typeParamSymbols.ToImmutable())
            {
                Documentation = DocumentationFor(syntax),
                ContainingTypeName = containingType?.Name,
                SimpleName = simpleName,
                IsInstanceMethod = isInstanceMethod,
                IsExtern = syntax.IsExtern,
                ImpTypeParameterCount = impTypeParamCount,
                Attributes = functionAttributes,
            };

            _recorder?.RecordSymbol(syntax.Identifier.Location, function, OccurrenceKind.Definition);

            if (!_scope.TryDeclareFunction(function))
            {
                if (containingType is not null)
                {
                    _diagnostics.ReportImpMemberAlreadyDeclared(syntax.Identifier.Location, containingType.Name, simpleName);
                }
                else
                {
                    _diagnostics.ReportSymbolAlreadyDeclared(syntax.Identifier.Location, function.Name);
                }
            }
        }

        /// <summary>
        /// Turns a named function into a value of its own signature's type.
        /// </summary>
        /// <remarks>
        /// A generic function has no single signature to take a reference to, and a .NET method is not
        /// something the backends can produce a plain function pointer for, so both are refused here
        /// rather than producing something only the .NET backend could emit.
        /// </remarks>
        private BoundExpression BindFunctionReference(FunctionSymbol function, TextLocation location)
        {
            if (function.IsGeneric || function is DotNetFunctionSymbol)
            {
                _diagnostics.ReportCannotUseAsFunctionValue(location, function.Name);
                return new BoundErrorExpression();
            }

            _recorder?.RecordSymbol(location, function, OccurrenceKind.Reference);

            ImmutableArray<TypeSymbol> parameterTypes = function.Parameters.Select(p => p.Type).ToImmutableArray();
            FunctionTypeSymbol functionType = new FunctionTypeSymbol(parameterTypes, function.Type);

            return new BoundFunctionReference(function, functionType);
        }

        /// <summary>
        /// Binds a generic function's body once, purely so its contents can be navigated.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Code generation never binds a template — only its instantiations, one per set of type
        /// arguments. That is right for emitting and useless for an editor: a generic function nobody
        /// calls yet would have no symbols recorded inside it at all, so hovering anything in the body
        /// of <c>dynarray_push</c> would return nothing until somewhere else in the program happened
        /// to call it.
        /// </para>
        /// <para>
        /// So bind it with its type parameters standing for themselves, and throw everything away
        /// except what the recorder wrote down. The diagnostics in particular are discarded — they are
        /// reported against each real instantiation, and reporting them twice would double every error
        /// in a generic function.
        /// </para>
        /// </remarks>
        private static void BindGenericTemplateForAnalysis(bool isScript, BoundScope parentScope,
            FunctionSymbol function, BindingRecorder? recorder)
        {
            if (recorder is null || function.Declaration?.Body is null)
            {
                return;
            }

            Dictionary<string, TypeSymbol> typeBindings = function.TypeParameters.ToDictionary(p => p.Name, p => (TypeSymbol)p);

            try
            {
                Binder binder = new Binder(isScript, parentScope, function, typeBindings, recorder: recorder);

                binder.BindStatement(function.Declaration.Body);
            }
            catch (Exception e) when (e is not OutOfMemoryException and not StackOverflowException)
            {
                // Analysing a template is a convenience, never a requirement. If a body only makes
                // sense once its type arguments are known, the instantiations still bind normally and
                // the editor is merely thinner inside this one function.
            }
        }

        /// <summary>
        /// Binds one assignment statement per <c>global</c>, in declaration order.
        /// </summary>
        /// <remarks>
        /// Called after <see cref="RegisterGlobalVariables"/> has declared every symbol across all
        /// files, so an initializer may reference a global declared earlier — including one from
        /// another file. The statements are emitted by the backends as the body of
        /// <see cref="SyntheticNames.GlobalsInit"/>, which runs once before user code.
        /// </remarks>
        private ImmutableArray<BoundStatement> BindGlobalInitializers(
            ImmutableArray<GlobalVariableDeclarationSyntax> declarations)
        {
            ImmutableArray<BoundStatement>.Builder statements = ImmutableArray.CreateBuilder<BoundStatement>();

            foreach (GlobalVariableDeclarationSyntax decl in declarations)
            {
                // The symbol was declared during registration; look it up rather than minting a new
                // one so that references inside other initializers and function bodies see the same
                // symbol.
                if (!_scope.TryLookupVariable(decl.Identifier.Text ?? "?", out VariableSymbol? variable) || variable is null)
                {
                    continue;
                }

                if (decl.Expression is null)
                {
                    continue;
                }

                BoundExpression initializer = BindExpression(decl.Expression, variable.Type);
                BoundExpression converted = BindConversion(decl.Expression.Location, initializer, variable.Type);

                statements.Add(new BoundExpressionStatement(
                    new BoundAssignmentExpression(variable, converted)));
            }

            return statements.ToImmutable();
        }

        private BoundStatement BindGlobalStatement(StatementSyntax syntax)
        {
            return BindStatement(syntax, isGlobal: true);
        }

        private BoundStatement BindIfStatementSyntax(IfStatementSyntax syntax)
        {
            List<(BoundExpression Condition, BoundStatement Body, BoundStatement? ElseIf)> chain =
                new List<(BoundExpression, BoundStatement, BoundStatement?)>();
            IfStatementSyntax? current = syntax;
            BoundStatement? finalElse = null;

            while (current is not null)
            {
                BoundExpression condition = BindExpression(current.Condition, TypeSymbol.Bool);
                BoundStatement body = current.Statement is BlockStatementSyntax blockStmt
                    ? BindProLangBlockStatement(blockStmt)
                    : BindStatement(current.Statement);
                BoundStatement? elseIfStatement = current.ElseIf is null ? null : BindElIfStatement(current.ElseIf);
                chain.Add((condition, body, elseIfStatement));

                if (current.Else is null)
                {
                    current = null;
                }
                else if (current.Else.Body is BlockStatementSyntax { Statements.Length: 1 } elseBlock
                    && elseBlock.Statements[0] is IfStatementSyntax nestedIf)
                {
                    current = nestedIf;
                }
                else
                {
                    finalElse = BindStatement(current.Else.Body);
                    current = null;
                }
            }

            BoundStatement? tail = finalElse;
            for (int i = chain.Count - 1; i >= 0; i--)
            {
                (BoundExpression cond, BoundStatement body, BoundStatement? elseIf) = chain[i];
                BoundStatement? elseBranch = i == chain.Count - 1
                    ? tail
                    : new BoundBlockStatement(ImmutableArray.Create(tail!));
                tail = new BoundIfStatement(cond, body, elseIf, elseBranch);
            }

            return tail!;
        }

        /// <summary>
        /// Declares the members of an <c>imp</c> block against the type they belong to.
        /// </summary>
        /// <remarks>
        /// Runs after struct fields are bound, so <c>self: Rect</c> resolves, and before the free-function
        /// pass, so a member colliding with an earlier one is reported at the imp block rather than at some
        /// unrelated function.
        /// <para>
        /// Several imp blocks may target one type, in any file. That falls out of declaring into the same
        /// flat function table under a qualified name: two blocks contributing the same member simply
        /// collide, and are diagnosed.
        /// </para>
        /// </remarks>
        private void BindImpDeclaration(ImpDeclarationSyntax syntax)
        {
            BindAttributes(syntax.AttributeLists, ProLangAttributeTargets.Imp);
            string typeName = syntax.Identifier.Text;

            // Enums live in their own table rather than with structs, and they erase to int, so they are
            // reached separately here.
            TypeSymbol? target = LookupType(typeName);

            if (target is not StructSymbol && _scope.TryLookupEnumType(typeName, out EnumSymbol? enumType))
            {
                target = enumType;
            }

            if (target is not (StructSymbol or EnumSymbol))
            {
                _diagnostics.ReportImpTargetNotAType(syntax.Identifier.Location, typeName);
                return;
            }

            int expectedTypeParamCount = target is StructSymbol structTarget ? structTarget.TypeParameters.Length : 0;

            if (syntax.TypeParameters.Count != expectedTypeParamCount)
            {
                _diagnostics.ReportGenericImpArityMismatch(
                    syntax.Identifier.Location,
                    typeName,
                    expectedTypeParamCount,
                    syntax.TypeParameters.Count);
                return;
            }

            ImmutableArray<TypeParameterSymbol>.Builder impTypeParams = ImmutableArray.CreateBuilder<TypeParameterSymbol>(syntax.TypeParameters.Count);
            foreach (SyntaxToken tp in syntax.TypeParameters)
            {
                impTypeParams.Add(new TypeParameterSymbol(tp.Text, impTypeParams.Count));
            }

            ImmutableArray<TypeParameterSymbol> boundImpTypeParams = impTypeParams.ToImmutable();

            _recorder?.RecordSymbol(syntax.Identifier.Location, target, OccurrenceKind.Reference);

            foreach (FunctionDeclarationSyntax member in syntax.Functions)
            {
                BindFunctionDeclaration(member, target, boundImpTypeParams);
            }
        }

        private BoundExpression BindIndexExpression(IndexExpressionSyntax syntax)
        {
            BoundExpression expression = BindExpression(syntax.Expression);
            BoundExpression index = BindExpression(syntax.Index);

            if (expression.Type == TypeSymbol.Error)
            {
                return new BoundErrorExpression();
            }

            TypeSymbol resultType = TypeSymbol.Any;

            if (expression.Type is FixedArrayTypeSymbol fixedArray)
            {
                index = BindConversion(syntax.Index.Location, index, TypeSymbol.Int);
                resultType = fixedArray.ElementType;
            }
            else if (expression.Type is SliceTypeSymbol slice)
            {
                index = BindConversion(syntax.Index.Location, index, TypeSymbol.Int);
                resultType = slice.ElementType;
            }
            else if (expression.Type is PointerTypeSymbol pointer)
            {
                index = BindConversion(syntax.Index.Location, index, TypeSymbol.Int);
                resultType = pointer.ElementType;
            }
            else if (expression.Type.Name == "array")
            {
                index = BindConversion(syntax.Index.Location, index, TypeSymbol.Int);
                if (expression.Type.TypeArguments.Length == 1)
                {
                    resultType = expression.Type.TypeArguments[0];
                }
            }
            else if (expression.Type.Name == "map")
            {
                TypeSymbol keyType = TypeSymbol.Any;
                if (expression.Type.TypeArguments.Length == 2)
                {
                    keyType = expression.Type.TypeArguments[0];
                    resultType = expression.Type.TypeArguments[1];
                }
                index = BindConversion(syntax.Index.Location, index, keyType);
            }

            return new BoundIndexExpression(expression, index, resultType);
        }

        private BoundExpression BindSliceExpression(SliceExpressionSyntax syntax)
        {
            BoundExpression target = BindExpression(syntax.Expression);
            if (target.Type == TypeSymbol.Error)
            {
                return new BoundErrorExpression();
            }

            TypeSymbol elementType;
            bool isMutable;

            if (target.Type is FixedArrayTypeSymbol fixedArray)
            {
                elementType = fixedArray.ElementType;
                isMutable = true;
            }
            else if (target.Type is SliceTypeSymbol slice)
            {
                elementType = slice.ElementType;
                isMutable = slice.IsMutable;
            }
            else if (target.Type.Name == "array")
            {
                elementType = target.Type.TypeArguments.Length == 1 ? target.Type.TypeArguments[0] : TypeSymbol.Any;
                isMutable = true;
            }
            else
            {
                _diagnostics.ReportCannotSliceType(syntax.Expression.Location, target.Type);
                return new BoundErrorExpression();
            }

            BoundExpression? start = null;
            if (syntax.StartExpression is not null)
            {
                BoundExpression boundStart = BindExpression(syntax.StartExpression, TypeSymbol.Int);
                start = BindConversion(syntax.StartExpression.Location, boundStart, TypeSymbol.Int);
            }

            BoundExpression? end = null;
            if (syntax.EndExpression is not null)
            {
                BoundExpression boundEnd = BindExpression(syntax.EndExpression, TypeSymbol.Int);
                end = BindConversion(syntax.EndExpression.Location, boundEnd, TypeSymbol.Int);
            }

            SliceTypeSymbol resultType = new SliceTypeSymbol(elementType, isMutable);

            return new BoundSliceExpression(target, start, end, resultType);
        }

        /// <summary>
        /// Binds a call through a function value.
        /// </summary>
        /// <remarks>
        /// A function type records parameter types but not their names or defaults — a value can be
        /// assigned from any function with a matching signature, and two of those may disagree about
        /// both. Named arguments and omitted parameters are therefore only available when calling a
        /// function by name.
        /// </remarks>
        private BoundExpression BindIndirectCall(
            CallExpressionSyntax syntax,
            ExpressionSyntax[] argumentSyntaxes,
            SyntaxToken?[] argumentNames,
            int namedArgumentCount,
            VariableSymbol callee,
            FunctionTypeSymbol calleeType)
        {
            if (namedArgumentCount > 0)
            {
                SyntaxToken firstName = argumentNames.First(n => n is not null)!;
                _diagnostics.ReportNamedArgumentThroughFunctionValue(firstName.Location, callee.Name);
                return new BoundErrorExpression();
            }

            if (argumentSyntaxes.Length != calleeType.ParameterTypes.Length)
            {
                _diagnostics.ReportWrongArgumentCount(syntax.Location, callee.Name,
                    calleeType.ParameterTypes.Length, argumentSyntaxes.Length);
                return new BoundErrorExpression();
            }

            ImmutableArray<BoundExpression>.Builder arguments = ImmutableArray.CreateBuilder<BoundExpression>(argumentSyntaxes.Length);

            for (int i = 0; i < argumentSyntaxes.Length; i++)
            {
                BoundExpression bound = BindExpression(argumentSyntaxes[i]);
                arguments.Add(BindConversion(argumentSyntaxes[i].Location, bound, calleeType.ParameterTypes[i]));
            }

            return new BoundIndirectCallExpression(new BoundVariableExpression(callee), calleeType,
                arguments.ToImmutable());
        }

        private BoundExpression BindLiteralExpression(LiteralExpressionSyntax syntax)
        {
            // Tested on the token rather than on a null Value, so that a malformed literal whose value
            // failed to parse cannot be mistaken for someone having written `null`. This used to read
            // `syntax.Value ?? 0`, which bound every `null` in the language to the integer 0.
            if (syntax.LiteralToken.Kind == SyntaxKind.NullKeyword)
            {
                return new BoundNullExpression();
            }

            object value = syntax.Value ?? 0;

            return new BoundLiteralExpression(value);
        }

        private BoundStatement BindLoopBody(StatementSyntax body, out BoundLabel breakLabel, out BoundLabel continueLabel)
        {
            _labelCounter++;

            breakLabel = new BoundLabel($"break{_labelCounter}");
            continueLabel = new BoundLabel($"countinue{_labelCounter}");

            _loopStack.Push((breakLabel, continueLabel));

            BoundStatement boundBody = BindStatement(body);
            _loopStack.Pop();

            return boundBody;
        }

        private BoundExpression BindMapExpression(MapExpressionSyntax syntax, TypeSymbol? expectedType = null)
        {
            TypeSymbol keyType = TypeSymbol.Any;
            TypeSymbol valueType = TypeSymbol.Any;

            if (expectedType is not null && expectedType.Name == "map" && expectedType.TypeArguments.Length == 2)
            {
                keyType = expectedType.TypeArguments[0];
                valueType = expectedType.TypeArguments[1];
            }

            ImmutableArray<(BoundExpression Key, BoundExpression Value)>.Builder boundEntries = ImmutableArray.CreateBuilder<(BoundExpression Key, BoundExpression Value)>();
            foreach (MapEntrySyntax entry in syntax.Entries)
            {
                BoundExpression key = BindExpression(entry.Key);
                BoundExpression convertedKey = BindConversion(entry.Key.Location, key, keyType);
                BoundExpression value = BindExpression(entry.Value);
                BoundExpression convertedValue = BindConversion(entry.Value.Location, value, valueType);
                boundEntries.Add((convertedKey, convertedValue));
            }

            TypeSymbol resultType = TypeSymbol.Map.WithArgs(keyType, valueType);

            return new BoundMapExpression(boundEntries.ToImmutable(), resultType);
        }

        private BoundExpression BindMethodCallExpression(MethodCallExpressionSyntax syntax)
        {
            string methodName = syntax.MethodName.Text;

            // First check if the expression is a NameExpression that could be a .NET type name.
            // Only attempt .NET type resolution when the name is NOT a declared variable —
            // variable names (json, arr, pos, …) are never .NET type names, and scanning all
            // loaded assemblies for every one of them is the primary compilation bottleneck.
            if (syntax.Expression is NameExpressionSyntax nameExpr)
            {
                string typeName = nameExpr.IdentifierToken.Text;

                if (!_scope.TryLookupVariable(typeName, out _))
                {
                    // Construction is written Type.new(args), matching how the interop module
                    // registers constructors.
                    if (methodName == "new")
                    {
                        DotNetFunctionSymbol? constructor = ResolveDotNetConstructor(typeName, syntax.Arguments.Count);

                        if (constructor is not null)
                        {
                            return BindDotNetFunctionCall(syntax, constructor, syntax.Arguments);
                        }
                    }

                    DotNetFunctionSymbol? dotNetFunc = ResolveDotNetStaticMethod(typeName, methodName, syntax.Arguments.Count);
                    if (dotNetFunc is not null)
                    {
                        return BindDotNetFunctionCall(syntax, dotNetFunc, syntax.Arguments);
                    }
                }
            }

            // Otherwise, bind the expression normally
            BoundExpression receiver = BindExpression(syntax.Expression);

            if (receiver.Type == TypeSymbol.Error)
            {
                return new BoundErrorExpression();
            }

            // An instance call on a value whose .NET type is known. Values used to be typed `any`,
            // which erased the type and left nothing to resolve the member against.
            if (receiver.Type is DotNetTypeSymbol dotNetReceiver)
            {
                // A value-type receiver needs its *address* for the call, which the bound tree has no
                // way to express — IL's `constrained.` prefix exists precisely for this. Boxing it
                // instead produces IL that verifies and then reads the object header as if it were
                // the struct's data, silently returning wrong answers. Refusing is the honest
                // outcome until an address-of node exists.
                if (dotNetReceiver.ClrType.IsValueType)
                {
                    _diagnostics.ReportValueTypeInstanceCallUnsupported(
                        syntax.MethodName.Location, methodName, dotNetReceiver.Name);

                    return new BoundErrorExpression();
                }

                DotNetFunctionSymbol? instanceMethod = ResolveDotNetInstanceMethod(dotNetReceiver.ClrType, methodName, syntax.Arguments.Count);

                if (instanceMethod is not null)
                {
                    return BindDotNetInstanceCall(syntax, receiver, instanceMethod, syntax.Arguments);
                }

                _diagnostics.ReportUndefinedMethod(syntax.MethodName.Location, methodName, receiver.Type);
                return new BoundErrorExpression();
            }

            // Handle fixed array and slice `.length()`
            if (receiver.Type is FixedArrayTypeSymbol or SliceTypeSymbol)
            {
                if (string.Equals(methodName, "length", StringComparison.Ordinal))
                {
                    if (syntax.Arguments.Count != 0)
                    {
                        _diagnostics.ReportWrongMethodArgumentCount(syntax.Location, methodName, 0, syntax.Arguments.Count);
                        return new BoundErrorExpression();
                    }

                    return new BoundLengthExpression(receiver);
                }

                _diagnostics.ReportUndefinedMethod(syntax.MethodName.Location, methodName, receiver.Type);
                return new BoundErrorExpression();
            }

            // Handle array methods
            if (receiver.Type.Name == "array")
            {
                if (_dynamicArrayMethods.Contains(methodName))
                {
                    _diagnostics.ReportMethodNotAvailableOnFixedArray(syntax.MethodName.Location, methodName);
                    return new BoundErrorExpression();
                }

                if (!ArrayMethods.TryGetValue(methodName, out FunctionSymbol? function))
                {
                    _diagnostics.ReportUndefinedMethod(syntax.MethodName.Location, methodName, receiver.Type);
                    return new BoundErrorExpression();
                }

                int expectedArgCount = function.Parameters.Length - 1;

                if (syntax.Arguments.Count != expectedArgCount)
                {
                    _diagnostics.ReportWrongMethodArgumentCount(syntax.Location, methodName, expectedArgCount, syntax.Arguments.Count);
                    return new BoundErrorExpression();
                }

                ImmutableArray<BoundExpression>.Builder boundArguments = ImmutableArray.CreateBuilder<BoundExpression>();

                ParameterSymbol receiverParam = function.Parameters[0];
                boundArguments.Add(BindConversion(syntax.Expression.Location, receiver, receiverParam.Type));

                for (int i = 0; i < syntax.Arguments.Count; i++)
                {
                    BoundExpression argument = BindExpression(syntax.Arguments[i]);
                    ParameterSymbol parameter = function.Parameters[i + 1];
                    boundArguments.Add(BindConversion(syntax.Arguments[i].Location, argument, parameter.Type));
                }

                _recorder?.RecordSymbol(syntax.MethodName.Location, function, OccurrenceKind.Reference);

                return new BoundCallExpression(function, boundArguments.ToImmutable());
            }

            // Handle string methods
            if (receiver.Type == TypeSymbol.String)
            {
                if (!StringMethods.TryGetValue(methodName, out FunctionSymbol? function))
                {
                    _diagnostics.ReportUndefinedMethod(syntax.MethodName.Location, methodName, receiver.Type);
                    return new BoundErrorExpression();
                }

                int expectedArgCount = function.Parameters.Length - 1;

                if (syntax.Arguments.Count != expectedArgCount)
                {
                    _diagnostics.ReportWrongMethodArgumentCount(syntax.Location, methodName, expectedArgCount, syntax.Arguments.Count);
                    return new BoundErrorExpression();
                }

                ImmutableArray<BoundExpression>.Builder boundArguments = ImmutableArray.CreateBuilder<BoundExpression>();

                ParameterSymbol receiverParam = function.Parameters[0];
                boundArguments.Add(BindConversion(syntax.Expression.Location, receiver, receiverParam.Type));

                for (int i = 0; i < syntax.Arguments.Count; i++)
                {
                    BoundExpression argument = BindExpression(syntax.Arguments[i]);
                    ParameterSymbol parameter = function.Parameters[i + 1];
                    boundArguments.Add(BindConversion(syntax.Arguments[i].Location, argument, parameter.Type));
                }

                _recorder?.RecordSymbol(syntax.MethodName.Location, function, OccurrenceKind.Reference);

                return new BoundCallExpression(function, boundArguments.ToImmutable());
            }

            // Handle qualified function names registered in scope (e.g., "Math.Max").
            // Do NOT call ResolveDotNetStaticMethod here — the receiver is already a bound
            // variable, so it is definitely not a .NET type name.
            if (receiver is BoundVariableExpression varExpr)
            {
                string qualifiedName = $"{varExpr.Variable.Name}.{methodName}";
                if (_scope.TryLookupFunction(qualifiedName, out FunctionSymbol? func))
                {
                    return BindFunctionCall(syntax, func!, syntax.Arguments);
                }
            }

            // A receiver typed `any` has genuinely lost its .NET type — it came from a cast, a
            // map<string, any>, or a parameter declared `any` — so there is nothing to resolve the
            // member against. Values that came directly from .NET keep their type and are handled
            // above as DotNetTypeSymbol.
            _diagnostics.ReportUndefinedMethod(syntax.MethodName.Location, methodName, receiver.Type);

            return new BoundErrorExpression();
        }

        private BoundExpression BindNameExpression(NameExpressionSyntax syntax)
        {
            string name = syntax.IdentifierToken.Text;

            if (syntax.IdentifierToken.IsMissing)
            {
                return new BoundErrorExpression();
            }

            if (!_scope.TryLookupVariable(name, out VariableSymbol? variable))
            {
                // A bare name that is not a variable but is a function is that function used as a
                // value. Purely additive: before function values this was always "does not exist".
                if (_scope.TryLookupFunction(name, out FunctionSymbol? function) && function is not null)
                {
                    return BindFunctionReference(function, syntax.IdentifierToken.Location);
                }

                _diagnostics.ReportUndefinedName(syntax.IdentifierToken.Location, name);
                return new BoundErrorExpression();
            }

            _recorder?.RecordSymbol(syntax.IdentifierToken.Location, variable, OccurrenceKind.Reference);

            return new BoundVariableExpression(variable!);
        }

        /// <summary>
        /// Binds <c>x == null</c> / <c>x != null</c> (in either order) as a reference comparison.
        /// </summary>
        /// <remarks>
        /// <see cref="BoundBinaryOperator.Bind"/> scans a static table keyed on exact operand types, so
        /// it can say "int == int" but not "any reference type == null". Nothing needs to change in the
        /// emitter: it already falls through to a bare <c>ceq</c> for operands that are not strings, and
        /// <c>ceq</c> against <c>ldnull</c> is precisely a reference comparison.
        /// <para>
        /// <c>any</c> is allowed as the other operand because an `any`-typed value genuinely can hold a
        /// null reference, and a boxed zero is not reference-equal to one.
        /// </para>
        /// </remarks>
        private BoundExpression BindNullComparison(BinaryExpressionSyntax syntax, BoundExpression boundLeft, BoundExpression boundRight)
        {
            SyntaxKind operatorKind = syntax.OperatorToken.Kind;

            if (operatorKind != SyntaxKind.EqualsEqualsToken && operatorKind != SyntaxKind.BangEqualsToken)
            {
                _diagnostics.ReportUndefinedBinaryOperator(
                    syntax.OperatorToken.Location, syntax.OperatorToken.Text, boundLeft.Type, boundRight.Type);

                return new BoundErrorExpression();
            }

            TypeSymbol otherType = boundLeft.Type == TypeSymbol.Null ? boundRight.Type : boundLeft.Type;

            bool comparable =
                otherType == TypeSymbol.Null ||
                otherType == TypeSymbol.Any ||
                otherType is DotNetTypeSymbol ||
                otherType is PointerTypeSymbol ||
                otherType is StructSymbol { IsReferenceType: true };

            if (!comparable)
            {
                _diagnostics.ReportCannotCompareWithNull(syntax.OperatorToken.Location, otherType);
                return new BoundErrorExpression();
            }

            BoundBinaryOperator boundOperator = BoundBinaryOperator.ReferenceEquality(operatorKind, boundLeft.Type, boundRight.Type);

            return new BoundBinaryExpression(boundLeft, boundOperator, boundRight);
        }

        private BoundExpression BindParenthesizedExpression(ParenthesisExpressionSyntax syntax)
        {
            return BindExpression(syntax.Expression);
        }

        private BoundStatement BindProLangBlockStatement(BlockStatementSyntax syntax)
        {
            ImmutableArray<BoundStatement>.Builder statements = ImmutableArray.CreateBuilder<BoundStatement>();
            BoundScope previousScope = _scope;
            _scope = new BoundScope(_scope);

            foreach (StatementSyntax statementSyntax in syntax.Statements)
            {
                BoundStatement statement = BindStatement(statementSyntax);
                statements.Add(statement);
            }

            _scope = previousScope;

            return new BoundBlockStatement(statements.ToImmutableArray());
        }

        /// <summary>
        /// The tail shared by every by-name call: named arguments, defaults, generic instantiation and
        /// per-argument conversion.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Extracted so that a call through <c>-&gt;</c> gets all four, rather than routing to a simpler
        /// path that silently supports none of them.
        /// </para>
        /// <para>
        /// <paramref name="receiver"/> is prepended as argument 0 <em>before</em> reordering, which is what
        /// makes <c>self</c> an ordinary parameter from here on: arity checks, named-argument matching,
        /// default filling and type inference all see a complete positional list and need no special case.
        /// </para>
        /// </remarks>
        private BoundExpression BindProLangEqualsCall(
            CallExpressionSyntax syntax,
            ExpressionSyntax[] argumentSyntaxes,
            int namedArgumentCount)
        {
            if (namedArgumentCount > 0)
            {
                _diagnostics.ReportNamedArgumentNotSupported(syntax.Identifier.Location, "prolang_equals");
                return new BoundErrorExpression();
            }

            if (argumentSyntaxes.Length != 2)
            {
                _diagnostics.ReportWrongArgumentCount(syntax.Location, "prolang_equals", 2, argumentSyntaxes.Length);
                return new BoundErrorExpression();
            }

            TypeSymbol? explicitType = null;
            if (syntax.TypeArguments.Length == 1)
            {
                explicitType = BindTypeSyntax(syntax.TypeArguments[0]);
            }
            else if (syntax.TypeArguments.Length > 1)
            {
                _diagnostics.ReportWrongArgumentCount(syntax.Location, "prolang_equals", 1, syntax.TypeArguments.Length);
                return new BoundErrorExpression();
            }

            BoundExpression left = explicitType is not null ? BindExpression(argumentSyntaxes[0], explicitType) : BindExpression(argumentSyntaxes[0]);
            BoundExpression right = explicitType is not null ? BindExpression(argumentSyntaxes[1], explicitType) : BindExpression(argumentSyntaxes[1]);
            TypeSymbol valueType = explicitType ?? left.Type;

            if (valueType == TypeSymbol.Error || left.Type == TypeSymbol.Error || right.Type == TypeSymbol.Error)
            {
                return new BoundErrorExpression();
            }

            left = BindConversion(argumentSyntaxes[0].Location, left, valueType);
            right = BindConversion(argumentSyntaxes[1].Location, right, valueType);

            if (valueType is TypeParameterSymbol)
            {
                return new BoundLiteralExpression(false);
            }

            if (IsBuiltInHashableType(valueType))
            {
                BoundBinaryOperator? eqOp = BoundBinaryOperator.Bind(SyntaxKind.EqualsEqualsToken, valueType, valueType);
                if (eqOp is not null)
                {
                    return new BoundBinaryExpression(left, eqOp, right);
                }
            }

            if (valueType is StructSymbol structType)
            {
                string impKey = ImpKeyFor(structType) ?? structType.Name;
                if (_scope.TryLookupFunction(QualifyImpMember(impKey, "equals"), out FunctionSymbol? eqMethod)
                    && eqMethod is not null
                    && eqMethod.IsInstanceMethod
                    && eqMethod.Parameters.Length == 2)
                {
                    FunctionSymbol concrete = eqMethod;
                    if (eqMethod.IsGeneric)
                    {
                        TypeSymbol[] typeArgs = structType.OriginalGeneric is not null ? structType.TypeArgs.ToArray() : [];
                        if (typeArgs.Length == eqMethod.TypeParameters.Length)
                        {
                            concrete = eqMethod.InstantiateGeneric(typeArgs);
                            if (!ContainsAnyTypeParameter(typeArgs))
                            {
                                if (_sharedInstantiations is not null && _sharedInstantiations.TryGetValue(concrete.Name, out (FunctionSymbol Symbol, BoundBlockStatement Body) cached) && cached.Symbol is not null)
                                {
                                    concrete = cached.Symbol;
                                }
                                else
                                {
                                    EnsureInstantiated(concrete);
                                }
                            }
                        }
                    }

                    if (concrete.Type == TypeSymbol.Bool
                        && concrete.Parameters[0].Type == structType
                        && concrete.Parameters[1].Type == structType)
                    {
                        return new BoundCallExpression(concrete, ImmutableArray.Create(left, right));
                    }
                }

                _diagnostics.ReportMissingEqualsHook(syntax.Location, structType);
                return new BoundErrorExpression();
            }

            _diagnostics.ReportUnsupportedHashOrEqualsType(syntax.Location, "prolang_equals", valueType);

            return new BoundErrorExpression();
        }

        private BoundExpression BindProLangHashCall(
            CallExpressionSyntax syntax,
            ExpressionSyntax[] argumentSyntaxes,
            int namedArgumentCount)
        {
            if (namedArgumentCount > 0)
            {
                _diagnostics.ReportNamedArgumentNotSupported(syntax.Identifier.Location, "prolang_hash");
                return new BoundErrorExpression();
            }

            if (argumentSyntaxes.Length != 1)
            {
                _diagnostics.ReportWrongArgumentCount(syntax.Location, "prolang_hash", 1, argumentSyntaxes.Length);
                return new BoundErrorExpression();
            }

            TypeSymbol? explicitType = null;
            if (syntax.TypeArguments.Length == 1)
            {
                explicitType = BindTypeSyntax(syntax.TypeArguments[0]);
            }
            else if (syntax.TypeArguments.Length > 1)
            {
                _diagnostics.ReportWrongArgumentCount(syntax.Location, "prolang_hash", 1, syntax.TypeArguments.Length);
                return new BoundErrorExpression();
            }

            BoundExpression operand = explicitType is not null ? BindExpression(argumentSyntaxes[0], explicitType) : BindExpression(argumentSyntaxes[0]);
            TypeSymbol valueType = explicitType ?? operand.Type;

            if (valueType == TypeSymbol.Error || operand.Type == TypeSymbol.Error)
            {
                return new BoundErrorExpression();
            }

            operand = BindConversion(argumentSyntaxes[0].Location, operand, valueType);

            if (valueType is TypeParameterSymbol)
            {
                return new BoundHashExpression(operand, valueType);
            }

            if (IsBuiltInHashableType(valueType))
            {
                return new BoundHashExpression(operand, valueType);
            }

            if (valueType is StructSymbol structType)
            {
                string impKey = ImpKeyFor(structType) ?? structType.Name;
                if (_scope.TryLookupFunction(QualifyImpMember(impKey, "hash"), out FunctionSymbol? hashMethod)
                    && hashMethod is not null
                    && hashMethod.IsInstanceMethod
                    && hashMethod.Parameters.Length == 1)
                {
                    FunctionSymbol concrete = hashMethod;
                    if (hashMethod.IsGeneric)
                    {
                        TypeSymbol[] typeArgs = structType.OriginalGeneric is not null ? structType.TypeArgs.ToArray() : [];
                        if (typeArgs.Length == hashMethod.TypeParameters.Length)
                        {
                            concrete = hashMethod.InstantiateGeneric(typeArgs);
                            if (!ContainsAnyTypeParameter(typeArgs))
                            {
                                if (_sharedInstantiations is not null && _sharedInstantiations.TryGetValue(concrete.Name, out (FunctionSymbol Symbol, BoundBlockStatement Body) cached) && cached.Symbol is not null)
                                {
                                    concrete = cached.Symbol;
                                }
                                else
                                {
                                    EnsureInstantiated(concrete);
                                }
                            }
                        }
                    }

                    if (concrete.Type == TypeSymbol.Int && concrete.Parameters[0].Type == structType)
                    {
                        return new BoundCallExpression(concrete, ImmutableArray.Create(operand));
                    }
                }

                _diagnostics.ReportMissingHashHook(syntax.Location, structType);
                return new BoundErrorExpression();
            }

            _diagnostics.ReportUnsupportedHashOrEqualsType(syntax.Location, "prolang_hash", valueType);

            return new BoundErrorExpression();
        }

        private static bool IsBuiltInHashableType(TypeSymbol type)
        {
            return type == TypeSymbol.Int
                || type == TypeSymbol.Int8
                || type == TypeSymbol.UInt8
                || type == TypeSymbol.Int16
                || type == TypeSymbol.UInt16
                || type == TypeSymbol.UInt32
                || type == TypeSymbol.Int64
                || type == TypeSymbol.UInt64
                || type == TypeSymbol.Bool
                || type == TypeSymbol.Char
                || type == TypeSymbol.Float32
                || type == TypeSymbol.Float64
                || type == TypeSymbol.Float
                || type == TypeSymbol.String
                || type is EnumSymbol;
        }

        private BoundExpression BindResolvedCall(
            TextLocation callLocation,
            TextLocation nameLocation,
            FunctionSymbol function,
            BoundExpression? receiver,
            TextLocation receiverLocation,
            TypeSymbol[] receiverTypeArgs,
            ImmutableArray<TypeSyntax> explicitTypeArguments,
            TextLocation[] argumentLocations,
            SyntaxToken?[] argumentNames,
            ImmutableArray<BoundExpression>.Builder boundArguments,
            int namedArgumentCount,
            TypeSymbol? expectedType = null)
        {
            // Named arguments are a ProLang-function feature. Interop overloads are picked by metadata
            // signature, where a parameter's name is not part of the contract it publishes.
            if (namedArgumentCount > 0 && function is DotNetFunctionSymbol)
            {
                _diagnostics.ReportNamedArgumentNotSupported(nameLocation, function.DisplayName);
                return new BoundErrorExpression();
            }

            if (receiver is not null)
            {
                boundArguments.Insert(0, receiver);
                argumentLocations = [receiverLocation, .. argumentLocations];
                argumentNames = [null, .. argumentNames];
            }

            // Put the arguments in parameter order and fill in the defaults, so that everything past
            // this point — generic inference included — sees a complete, positional argument list.
            if (!TryReorderArguments(callLocation, argumentLocations, function, argumentNames, boundArguments,
                    out ImmutableArray<BoundExpression>.Builder? orderedArguments, out TextLocation[]? orderedLocations))
            {
                return new BoundErrorExpression();
            }

            // Generic function instantiation
            if (function.IsGeneric)
            {
                int totalParams = function.TypeParameters.Length;
                TypeSymbol?[] resolved = new TypeSymbol?[totalParams];

                if (receiverTypeArgs.Length > 0)
                {
                    if (receiverTypeArgs.Length != function.ImpTypeParameterCount)
                    {
                        _diagnostics.ReportWrongArgumentCount(callLocation, function.DisplayName,
                            function.ImpTypeParameterCount, receiverTypeArgs.Length);
                        return new BoundErrorExpression();
                    }

                    for (int i = 0; i < receiverTypeArgs.Length; i++)
                    {
                        resolved[i] = receiverTypeArgs[i];
                    }
                }

                if (explicitTypeArguments.Length > 0)
                {
                    int startOffset;
                    if (receiverTypeArgs.Length == 0 && explicitTypeArguments.Length == totalParams)
                    {
                        startOffset = 0;
                    }
                    else if (receiverTypeArgs.Length + explicitTypeArguments.Length == totalParams)
                    {
                        startOffset = receiverTypeArgs.Length;
                    }
                    else
                    {
                        int expectedExplicit = receiverTypeArgs.Length == 0
                            ? totalParams
                            : totalParams - receiverTypeArgs.Length;
                        _diagnostics.ReportWrongArgumentCount(callLocation, function.DisplayName,
                            expectedExplicit, explicitTypeArguments.Length);
                        return new BoundErrorExpression();
                    }

                    for (int i = 0; i < explicitTypeArguments.Length; i++)
                    {
                        resolved[startOffset + i] = BindTypeSyntax(explicitTypeArguments[i]);
                    }
                }

                bool hasMissing = false;
                for (int i = 0; i < totalParams; i++)
                {
                    if (resolved[i] is null)
                    {
                        hasMissing = true;
                        break;
                    }
                }

                if (hasMissing)
                {
                    InferTypeArguments(function, orderedArguments.ToImmutable(), expectedType, resolved);
                }

                TypeSymbol[] typeArgs = new TypeSymbol[totalParams];
                for (int i = 0; i < totalParams; i++)
                {
                    if (resolved[i] is null)
                    {
                        _diagnostics.ReportCouldNotInferTypeArgument(callLocation, function.DisplayName, function.TypeParameters[i].Name);
                        return new BoundErrorExpression();
                    }

                    typeArgs[i] = resolved[i]!;
                }

                function = function.InstantiateGeneric(typeArgs);
                if (!ContainsAnyTypeParameter(typeArgs))
                {
                    // Reuse cached symbol if already instantiated (ensures reference equality for emitter)
                    if (_sharedInstantiations is not null && _sharedInstantiations.TryGetValue(function.Name, out (FunctionSymbol Symbol, BoundBlockStatement Body) cached) && cached.Symbol is not null)
                    {
                        function = cached.Symbol;
                    }
                    else
                    {
                        EnsureInstantiated(function);
                    }
                }
            }

            // Instantiation substitutes types but preserves arity and order, so the ordered list built
            // above still lines up with the parameters here.
            for (int i = 0; i < orderedArguments.Count; i++)
            {
                orderedArguments[i] = BindConversion(orderedLocations[i], orderedArguments[i],
                    function.Parameters[i].Type);
            }

            return new BoundCallExpression(function, orderedArguments.ToImmutable());
        }

        private BoundStatement BindReturnStatement(ReturnStatementSyntax syntax)
        {
            BoundExpression? expression = null;

            if (_function is null)
            {
                expression = syntax.Expression is null ? null : BindExpression(syntax.Expression);

                if (_isScript)
                {
                    if (expression is null)
                    {
                        expression = new BoundLiteralExpression("");
                    }
                }
                else if (expression is not null)
                {
                    _diagnostics.ReportInvalidReturnExpression(syntax.Expression!.Location, "<global>");
                }
            }
            else if (_function.Type == TypeSymbol.Void)
            {
                expression = syntax.Expression is null ? null : BindExpression(syntax.Expression);

                // Bare "return;" is valid in a void function — nothing to do.
                // "return <expr>;" in a void function is an error.
                if (expression is not null)
                {
                    _diagnostics.ReportInvalidReturnExpression(syntax.Expression!.Location, _function.Name);
                }
            }
            else
            {
                if (syntax.Expression is null)
                {
                    _diagnostics.ReportMissingReturnExpression(syntax.ReturnKeyword.Location, _function.Type);
                }
                else
                {
                    expression = BindConversion(syntax.Expression, _function.Type);
                }
            }

            return new BoundReturnStatement(expression);
        }

        private BoundStatement BindStatement(StatementSyntax syntax, bool isGlobal = false)
        {
            bool canHoist = syntax.Kind is SyntaxKind.ExpressionStatement
                or SyntaxKind.VariableDeclaration
                or SyntaxKind.ReturnStatement;
            bool previousCanHoist = _canHoistCompoundTemps;
            List<BoundStatement>? previousHoisted = _hoistedStatements;

            _canHoistCompoundTemps = canHoist;
            _hoistedStatements = null;

            BoundStatement result;
            List<BoundStatement>? hoisted;
            try
            {
                result = BindStatementInternal(syntax);
                hoisted = _hoistedStatements;
            }
            finally
            {
                _canHoistCompoundTemps = previousCanHoist;
                _hoistedStatements = previousHoisted;
            }

            if (!_isScript || !isGlobal)
            {
                if (result is BoundExpressionStatement es)
                {
                    bool isAllowedExpression = es.Expression.Kind == BoundNodeKind.BoundErrorExpression ||
                                                es.Expression.Kind == BoundNodeKind.BoundCallExpression ||
                                                es.Expression.Kind == BoundNodeKind.BoundIndirectCallExpression ||
                                                es.Expression.Kind == BoundNodeKind.BoundAssignmentExpression ||
                                                es.Expression.Kind == BoundNodeKind.BoundDereferenceAssignmentExpression ||
                                                es.Expression.Kind == BoundNodeKind.BoundIndexAssignmentExpression ||
                                                es.Expression.Kind == BoundNodeKind.BoundFieldAssignmentExpression;

                    if (!isAllowedExpression)
                    {
                        _diagnostics.ReportInvalidExpressionStatement(syntax.Location);
                    }
                }
            }

            if (hoisted is { Count: > 0 })
            {
                hoisted.Add(result);
                return new BoundBlockStatement(hoisted.ToImmutableArray());
            }

            return result;
        }

        private BoundStatement BindStatementInternal(StatementSyntax syntax)
        {
            switch (syntax.Kind)
            {
                case SyntaxKind.BlockStatement:
                    {
                        return BindProLangBlockStatement((BlockStatementSyntax)syntax);
                    }
                case SyntaxKind.VariableDeclaration:
                    {
                        return BindVariableSyntax((VariableStatementSyntax)syntax);
                    }
                case SyntaxKind.ExpressionStatement:
                    {
                        return BindExpressionSyntax((ExpressionStatementSyntax)syntax);
                    }
                case SyntaxKind.IfStatement:
                    {
                        return BindIfStatementSyntax((IfStatementSyntax)syntax);
                    }
                case SyntaxKind.WhileStatement:
                    {
                        return BindWhileStatementSyntax((WhileStatementSyntax)syntax);
                    }
                case SyntaxKind.ForStatement:
                    {
                        return BindForStatementSyntax((ForStatementSyntax)syntax);
                    }
                case SyntaxKind.BreakStatement:
                    {
                        return BindBreakStatement((BreakStatementSyntax)syntax);
                    }
                case SyntaxKind.ContinueStatement:
                    {
                        return BindContinueStatement((ContinueStatementSyntax)syntax);
                    }
                case SyntaxKind.ReturnStatement:
                    {
                        return BindReturnStatement((ReturnStatementSyntax)syntax);
                    }
                case SyntaxKind.AsmStatement:
                    {
                        return BindAsmStatement((AsmStatementSyntax)syntax);
                    }
                default:
                    throw new Exception($"Unexpected syntax {syntax.Kind}");
            }
        }

        private BoundExpression BindStructCreationExpression(StructCreationExpressionSyntax syntax)
        {
            string typeName = syntax.TypeName.Text;
            StructSymbol? structType = LookupType(typeName) as StructSymbol;

            if (structType is null)
            {
                _diagnostics.ReportUndefinedType(syntax.TypeName.Location, typeName);
                return new BoundErrorExpression();
            }

            // Instantiate generic struct if type arguments are provided: DynArray<int> { ... }
            if (syntax.TypeArguments.Length > 0)
            {
                TypeSymbol[] typeArgs = syntax.TypeArguments.Select(t => BindTypeSyntax(t)).ToArray();
                structType = structType.InstantiateGeneric(typeArgs) as StructSymbol ?? structType;
            }

            _recorder?.RecordSymbol(syntax.TypeName.Location, structType, OccurrenceKind.TypeReference);

            ImmutableArray<BoundExpression>.Builder fieldValues = ImmutableArray.CreateBuilder<BoundExpression>();

            foreach (FieldInitializerSyntax initializer in syntax.Initializers)
            {
                string fieldName = initializer.FieldName.Text;
                StructField? matchedField = structType.Fields.FirstOrDefault(f => f.Name == fieldName);
                TypeSymbol? expectedFieldType = matchedField?.Type;
                BoundExpression value = BindExpression(initializer.Expression, expectedType: expectedFieldType);
                if (matchedField is not null)
                {
                    value = BindConversion(initializer.Expression.Location, value, matchedField.Type);
                }

                fieldValues.Add(value);

                _recorder?.RecordSymbol(initializer.FieldName.Location, matchedField, OccurrenceKind.Reference);
            }

            return new BoundStructCreationExpression(structType, fieldValues.ToImmutable());
        }

        /// <summary>
        /// Second pass: binds the field types of a struct declared by <see cref="DeclareStructDeclaration"/>
        /// and completes the same symbol instance.
        /// </summary>
        /// <remarks>
        /// Completing the instance created in the first pass, rather than building a second symbol, is what
        /// makes a forward reference whole: a field bound here may already hold the placeholder for a
        /// struct whose own fields are bound later, and because it is the same object that reference is
        /// retroactively complete.
        /// </remarks>
        private void BindStructFields(StructDeclarationSyntax syntax, StructSymbol structSymbol)
        {
            string name = syntax.Identifier.Text;

            BoundScope savedScope = _scope;
            if (structSymbol.TypeParameters.Length > 0)
            {
                _scope = new BoundScope(_scope);
                foreach (TypeParameterSymbol typeParam in structSymbol.TypeParameters)
                {
                    _scope.TryDeclareTypeSymbol(typeParam);
                }
            }

            ImmutableArray<StructField>.Builder fields = ImmutableArray.CreateBuilder<StructField>();
            HashSet<string> seenFieldNames = new HashSet<string>(StringComparer.Ordinal);

            foreach (FieldDeclarationSyntax fieldSyntax in syntax.Fields)
            {
                string fieldName = fieldSyntax.Identifier.Text;
                TypeSymbol fieldType = BindTypeClause(fieldSyntax.Type);

                ImmutableArray<AttributeData> fieldAttributes = BindAttributes(fieldSyntax.AttributeLists, ProLangAttributeTargets.Field);

                if (!seenFieldNames.Add(fieldName))
                {
                    _diagnostics.ReportDuplicateFieldName(fieldSyntax.Identifier.Location, name, fieldName);
                }
                else
                {
                    StructField field = new StructField(fieldName, fieldType)
                    {
                        Attributes = fieldAttributes,
                    };
                    fields.Add(field);

                    _recorder?.RecordSymbol(fieldSyntax.Identifier.Location, field, OccurrenceKind.Definition);
                }
            }

            _scope = savedScope;

            structSymbol.CompleteFields(fields.ToImmutable());
        }

        [return: NotNullIfNotNull(nameof(syntax))]
        private TypeSymbol? BindTypeClause(TypeClauseSyntax? syntax)
        {
            if (syntax is null)
            {
                return null;
            }

            return BindTypeSyntax(syntax.Type);
        }

        private TypeSymbol BindTypeSyntax(TypeSyntax syntax)
        {
            if (syntax is NameTypeSyntax nameSyntax)
            {
                string name = nameSyntax.Identifier.Text;
                TypeSymbol? type = LookupType(name);
                if (type is null)
                {
                    _diagnostics.ReportUndefinedType(nameSyntax.Identifier.Location, name);
                    return TypeSymbol.Error;
                }

                // This is the occurrence that makes `let p: Point` navigable, and it is only
                // obtainable here: a type clause produces a TypeSymbol and never a bound node, so
                // there is nowhere else in the pipeline that knows both this span and this symbol.
                _recorder?.RecordSymbol(nameSyntax.Identifier.Location, type, OccurrenceKind.TypeReference);

                return type;
            }

            if (syntax is GenericTypeSyntax genericSyntax)
            {
                string name = genericSyntax.Identifier.Text;
                TypeSymbol? baseType = LookupType(name);
                if (baseType is null)
                {
                    _diagnostics.ReportUndefinedType(genericSyntax.Identifier.Location, name);
                    return TypeSymbol.Error;
                }

                // The template, before instantiation below — `DynArray` in `DynArray<int>` is written
                // once in the source and declared once, however many element types it is used with.
                _recorder?.RecordSymbol(genericSyntax.Identifier.Location, baseType, OccurrenceKind.TypeReference);

                ImmutableArray<TypeSymbol>.Builder arguments = ImmutableArray.CreateBuilder<TypeSymbol>();
                foreach (TypeSyntax argSyntax in genericSyntax.Arguments)
                {
                    arguments.Add(BindTypeSyntax(argSyntax));
                }

                if (baseType is StructSymbol structSymbol)
                {
                    return structSymbol.InstantiateGeneric(arguments.ToArray());
                }

                return baseType.WithArgs(arguments.ToArray());
            }

            if (syntax is ArrayTypeSyntax arraySyntax)
            {
                TypeSymbol elementType = BindTypeSyntax(arraySyntax.ElementType);
                return TypeSymbol.Array.WithArgs(elementType);
            }

            if (syntax is FixedArrayTypeSyntax fixedArraySyntax)
            {
                TypeSymbol elementType = BindTypeSyntax(fixedArraySyntax.ElementType);
                (object? lengthObj, TypeSymbol lengthType) = EvaluateAttributeConstant(fixedArraySyntax.LengthExpression);

                if (lengthObj is not int length || length < 0)
                {
                    if (lengthType != TypeSymbol.Error)
                    {
                        _diagnostics.ReportFixedArrayLengthMustBeNonNegativeConstant(fixedArraySyntax.LengthExpression.Location);
                    }

                    return TypeSymbol.Error;
                }

                return new FixedArrayTypeSymbol(elementType, length);
            }

            if (syntax is SliceTypeSyntax sliceSyntax)
            {
                TypeSymbol elementType = BindTypeSyntax(sliceSyntax.ElementType);
                return new SliceTypeSymbol(elementType, sliceSyntax.IsMutable);
            }

            if (syntax is PointerTypeSyntax pointerSyntax)
            {
                TypeSymbol elementType = BindTypeSyntax(pointerSyntax.ElementType);
                return new PointerTypeSymbol(elementType, pointerSyntax.IsMutable);
            }

            if (syntax is FunctionTypeSyntax functionSyntax)
            {
                ImmutableArray<TypeSymbol>.Builder parameterTypes = ImmutableArray.CreateBuilder<TypeSymbol>();

                foreach (TypeSyntax parameterSyntax in functionSyntax.ParameterTypes)
                {
                    parameterTypes.Add(BindTypeSyntax(parameterSyntax));
                }

                TypeSymbol returnType = functionSyntax.ReturnType is null
                    ? TypeSymbol.Void
                    : BindTypeSyntax(functionSyntax.ReturnType.Type);

                if (parameterTypes.Count > FunctionTypeSymbol.MaxParameterCount)
                {
                    _diagnostics.ReportFunctionValueTooManyParameters(functionSyntax.Location,
                        FunctionTypeSymbol.MaxParameterCount);
                    return TypeSymbol.Error;
                }

                return new FunctionTypeSymbol(parameterTypes.ToImmutable(), returnType);
            }

            throw new Exception($"Unexpected type syntax {syntax.Kind}");
        }

        private BoundExpression BindUnaryExpression(UnaryExpressionSyntax syntax)
        {
            BoundExpression boundOperand = BindExpression(syntax.Operand);

            if (boundOperand.Type == TypeSymbol.Error)
            {
                return new BoundErrorExpression();
            }

            BoundUnaryOperator? boundOperator = BoundUnaryOperator.Bind(syntax.OperatorToken.Kind, boundOperand.Type);

            if (boundOperator is null)
            {
                _diagnostics.ReportUndefinedUnaryOperator(syntax.OperatorToken.Location, syntax.OperatorToken.Text, boundOperand.Type);
                return new BoundErrorExpression();
            }

            return new BoundUnaryExpression(boundOperator, boundOperand);
        }

        private VariableSymbol BindVariable(
            SyntaxToken identifier,
            bool isReadonly,
            TypeSymbol type,
            ImmutableArray<AttributeData> attributes = default)
        {
            string name = identifier.Text ?? "?";
            bool declare = !identifier.IsMissing;
            ImmutableArray<AttributeData> boundAttributes = attributes.IsDefault ? ImmutableArray<AttributeData>.Empty : attributes;
            VariableSymbol variable = _function is null ?
                (VariableSymbol)new GlobalVariableSymbol(name, isReadonly, type) { Attributes = boundAttributes } :
                new LocalVariableSymbol(name, isReadonly, type) { Attributes = boundAttributes };

            if (declare && !_scope.TryDeclareVariable(variable))
            {
                // Variable already declared — try to look up the existing one
                if (_scope.TryLookupVariable(name, out VariableSymbol? existing))
                {
                    // Recorded against the symbol that survived, so that both spellings of the name
                    // belong to the same symbol and rename reaches both.
                    _recorder?.RecordSymbol(identifier.Location, existing, OccurrenceKind.Definition);

                    return existing!;
                }
                _diagnostics.ReportVariableAlreadyDeclared(identifier.Location, name);
            }

            _recorder?.RecordSymbol(identifier.Location, variable, OccurrenceKind.Definition);

            return variable;
        }

        private BoundStatement BindVariableSyntax(VariableStatementSyntax syntax)
        {
            TypeSymbol? type = BindTypeClause(syntax.TypeClause);
            BoundExpression initializer = type is not null ? BindExpression(syntax.Expression, type) : BindExpression(syntax.Expression);

            TypeSymbol variableType = type ?? initializer.Type;

            // `let x = null` would otherwise give x the null type, which nothing can be assigned to and
            // no backend can represent. The type has to be written down.
            if (variableType == TypeSymbol.Null)
            {
                _diagnostics.ReportCannotInferTypeFromNull(syntax.Identifier.Location, syntax.Identifier.Text);
                variableType = TypeSymbol.Error;
            }

            VariableSymbol variable = BindVariable(syntax.Identifier, false, variableType);

            BoundExpression convertedInitializer = BindConversion(syntax.Expression.Location, initializer, variableType);

            return new BoundVariableDeclaration(variable, convertedInitializer);
        }

        private BoundStatement BindWhileStatementSyntax(WhileStatementSyntax syntax)
        {
            BoundExpression condition = BindExpression(syntax.Condition, TypeSymbol.Bool);
            BoundStatement body = BindLoopBody(syntax.Body, out BoundLabel? breakLabel, out BoundLabel? continueLabel);

            return new BoundWhileStatement(condition, body, breakLabel, continueLabel);
        }

        private static BoundScope CreateParentScope(BoundGlobalScope? previous, ImmutableHashSet<string>? importedModules = null)
        {
            Stack<BoundGlobalScope> stack = new Stack<BoundGlobalScope>();

            while (previous is not null)
            {
                stack.Push(previous);
                previous = previous.Previous;
            }

            BoundScope parent = CreateRootScope(importedModules);

            while (stack.Count > 0)
            {
                previous = stack.Pop();
                BoundScope scope = new BoundScope(parent);

                foreach (FunctionSymbol function in previous.Functions)
                {
                    scope.TryDeclareFunction(function);
                }

                foreach (VariableSymbol variable in previous.Variables)
                {
                    scope.TryDeclareVariable(variable);
                }

                foreach (EnumSymbol enumType in previous.EnumTypes)
                {
                    scope.TryDeclareEnumType(enumType);
                }

                foreach (StructSymbol structType in previous.StructTypes)
                {
                    scope.TryDeclareType(structType);
                }

                foreach (AttributeSymbol attrType in previous.AttributeTypes)
                {
                    scope.TryDeclareAttribute(attrType);
                }
                parent = scope;
            }

            return parent;
        }

        private static BoundScope CreateRootScope(ImmutableHashSet<string>? importedModules = null)
        {
            BoundScope result = new BoundScope(null!);

            if (importedModules is null)
            {
                return result;
            }

            foreach (string moduleName in importedModules)
            {
                if (BuiltInModule.TryGetModule(moduleName, out BuiltInModule? module) && module is not null)
                {
                    foreach (FunctionSymbol f in module.Functions)
                    {
                        result.TryDeclareFunction(f);
                    }

                    // For .NET modules, also register types that can be used as type names
                    if (module is DotNetInteropModule dotNetModule)
                    {
                        foreach (Type type in dotNetModule.GetDotNetTypes())
                        {
                            // Register static methods with qualified names like "Math.Max"
                            foreach (FunctionSymbol func in module.Functions)
                            {
                                result.TryDeclareFunction(func);
                            }
                        }
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// First pass: declares the struct's name, with its fields left unbound.
        /// </summary>
        /// <remarks>
        /// Field types are bound separately by <see cref="BindStructFields"/> once every struct name is in
        /// scope. Binding them here — as this did — resolves a field's type before its own struct exists,
        /// so a struct could not name itself, name a struct declared later in the file, or take part in a
        /// cycle of mutual references. Both emitters already tolerate all three: <c>TypeEmitter</c>
        /// registers the definition before adding fields, and <c>CEmitter</c> emits forward typedefs.
        /// </remarks>
        private StructSymbol? DeclareStructDeclaration(StructDeclarationSyntax syntax)
        {
            string name = syntax.Identifier.Text;

            ImmutableArray<TypeParameterSymbol>.Builder typeParameters = ImmutableArray.CreateBuilder<TypeParameterSymbol>();
            foreach (SyntaxToken paramSyntax in syntax.TypeParameters)
            {
                string paramName = paramSyntax.Text;
                TypeParameterSymbol typeParam = new TypeParameterSymbol(paramName, typeParameters.Count);
                typeParameters.Add(typeParam);
            }

            ProLangAttributeTargets target = syntax.IsReferenceType
                ? ProLangAttributeTargets.Class
                : ProLangAttributeTargets.Struct;
            ImmutableArray<AttributeData> structAttributes = BindAttributes(syntax.AttributeLists, target);

            StructSymbol structSymbol = StructSymbol.Declaring(
                name,
                typeParameters.ToImmutable(),
                syntax.IsReferenceType,
                DocumentationFor(syntax),
                structAttributes);

            _recorder?.RecordSymbol(syntax.Identifier.Location, structSymbol, OccurrenceKind.Definition);

            if (_structTypes is null)
            {
                _structTypes = ImmutableArray.CreateBuilder<StructSymbol>();
            }

            if (!_scope.TryDeclareType(structSymbol))
            {
                _diagnostics.ReportSymbolAlreadyDeclared(syntax.Identifier.Location, name);
                return null;
            }

            _structTypes.Add(structSymbol);

            return structSymbol;
        }

        /// <summary>
        /// The comment written above a declaration, as its documentation.
        /// </summary>
        /// <remarks>
        /// Done for every compile rather than only when tooling asks, because it costs a short
        /// backwards scan per declaration and it is what lets everything downstream read documentation
        /// from one place — <see cref="Symbol.Documentation"/> — without knowing or caring whether the
        /// symbol came from a <c>.prl</c> file or from the builtin table.
        /// </remarks>
        private static string? DocumentationFor(DeclarationSyntax syntax) =>
            DocumentationExtractor.ForDeclaration(syntax.SyntaxTree.Text, syntax.Span.Start);

        private void EnsureInstantiated(FunctionSymbol concrete)
        {
            if (_sharedInstantiations is null)
            {
                return;
            }

            if (_sharedInstantiations.ContainsKey(concrete.Name))
            {
                return;
            }

            FunctionSymbol? generic = concrete.OriginalGeneric;
            if (generic?.Declaration?.Body is null)
            {
                return;
            }

            // Reserve the slot with the concrete symbol so self-recursive generic calls reuse the same FunctionSymbol instance.
            _sharedInstantiations[concrete.Name] = (concrete, null!);

            Dictionary<string, TypeSymbol> typeBindings = generic.TypeParameters
                .Zip(concrete.TypeArguments)
                .ToDictionary(p => p.First.Name, p => p.Second);

            Binder instBinder = new Binder(_isScript, _scope!, concrete, typeBindings, _sharedInstantiations,
                attributeMetadata: _attributeMetadata, sharedAttrHelpers: _sharedAttrHelpers);
            BoundStatement body = instBinder.BindStatement(generic.Declaration.Body);
            BoundBlockStatement lowered = Lowerer.Lower(body);
            _sharedInstantiations[concrete.Name] = (concrete, lowered);
            _diagnostics.AddRange(instBinder.Diagnostics);
        }

        private static bool ContainsAnyTypeParameter(TypeSymbol[] types)
        {
            foreach (TypeSymbol type in types)
            {
                if (ContainsTypeParameter(type))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ContainsTypeParameter(TypeSymbol type)
        {
            if (type is TypeParameterSymbol)
            {
                return true;
            }

            if (type is StructSymbol { OriginalGeneric: not null } structSym)
            {
                foreach (TypeSymbol arg in structSym.TypeArgs)
                {
                    if (ContainsTypeParameter(arg))
                    {
                        return true;
                    }
                }
            }

            if (type is FunctionTypeSymbol funcType)
            {
                foreach (TypeSymbol p in funcType.ParameterTypes)
                {
                    if (ContainsTypeParameter(p))
                    {
                        return true;
                    }
                }

                return ContainsTypeParameter(funcType.ReturnType);
            }

            foreach (TypeSymbol arg in type.TypeArguments)
            {
                if (ContainsTypeParameter(arg))
                {
                    return true;
                }
            }

            return false;
        }

        private static void ExtractTypeArgs(TypeSymbol paramType, TypeSymbol argType,
            ImmutableArray<TypeParameterSymbol> typeParams, TypeSymbol?[] result)
        {
            if (argType == TypeSymbol.Error || argType == TypeSymbol.Null)
            {
                return;
            }

            if (paramType is TypeParameterSymbol tp)
            {
                int idx = tp.Index;
                if (idx >= 0 && idx < result.Length && result[idx] is null)
                {
                    result[idx] = argType;
                }

                return;
            }

            // Generic struct/class instantiation: match `Struct<T>` against `Struct<int>` using TypeArgs.
            if (paramType is StructSymbol paramStruct && argType is StructSymbol argStruct
                && paramStruct.OriginalGeneric is not null && argStruct.OriginalGeneric is not null
                && paramStruct.OriginalGeneric == argStruct.OriginalGeneric
                && paramStruct.TypeArgs.Length == argStruct.TypeArgs.Length)
            {
                for (int i = 0; i < paramStruct.TypeArgs.Length; i++)
                {
                    ExtractTypeArgs(paramStruct.TypeArgs[i], argStruct.TypeArgs[i], typeParams, result);
                }

                return;
            }

            // Slice parameter `[T]` or `mut [T]` matched against `[E; N]`, `[E]`, `mut [E]`, or legacy `array<E>`.
            if (paramType is SliceTypeSymbol paramSlice)
            {
                if (argType is SliceTypeSymbol argSlice)
                {
                    ExtractTypeArgs(paramSlice.ElementType, argSlice.ElementType, typeParams, result);
                }
                else if (argType is FixedArrayTypeSymbol argFixed)
                {
                    ExtractTypeArgs(paramSlice.ElementType, argFixed.ElementType, typeParams, result);
                }
                else if (argType.Name == "array" && argType.TypeArguments.Length == 1)
                {
                    ExtractTypeArgs(paramSlice.ElementType, argType.TypeArguments[0], typeParams, result);
                }

                return;
            }

            // Fixed array parameter `[T; N]` matched against `[E; N]`.
            if (paramType is FixedArrayTypeSymbol paramFixed && argType is FixedArrayTypeSymbol argFixedExact)
            {
                ExtractTypeArgs(paramFixed.ElementType, argFixedExact.ElementType, typeParams, result);
                return;
            }

            // Pointer parameter `*T` or `*mut T` matched against `*E` or `*mut E`.
            if (paramType is PointerTypeSymbol paramPtr && argType is PointerTypeSymbol argPtr)
            {
                ExtractTypeArgs(paramPtr.ElementType, argPtr.ElementType, typeParams, result);
                return;
            }

            // Function type parameter `func(T) : U` matched against `func(int) : string`.
            if (paramType is FunctionTypeSymbol paramFunc && argType is FunctionTypeSymbol argFunc
                && paramFunc.ParameterTypes.Length == argFunc.ParameterTypes.Length)
            {
                for (int i = 0; i < paramFunc.ParameterTypes.Length; i++)
                {
                    ExtractTypeArgs(paramFunc.ParameterTypes[i], argFunc.ParameterTypes[i], typeParams, result);
                }

                ExtractTypeArgs(paramFunc.ReturnType, argFunc.ReturnType, typeParams, result);
                return;
            }

            // Recurse into generic TypeArguments (e.g., array<T>, map<K, V>).
            if (paramType.TypeArguments.Length > 0 && paramType.TypeArguments.Length == argType.TypeArguments.Length)
            {
                for (int i = 0; i < paramType.TypeArguments.Length; i++)
                {
                    ExtractTypeArgs(paramType.TypeArguments[i], argType.TypeArguments[i], typeParams, result);
                }
            }
        }

        /// <summary>
        /// Finds a .NET type by simple or full name, trying the namespaces programs commonly use.
        /// </summary>
        private static Type? FindDotNetType(string typeName)
        {
            DotNetAssemblyRegistry registry = DotNetAssemblyRegistry.Instance;
            Type? type = registry.FindType(typeName) ?? registry.FindTypeBySimpleName(typeName);

            if (type is not null)
            {
                return type;
            }

            foreach (string ns in new[] { "System", "System.Collections.Generic", "System.Text", "System.IO", "System.Linq" })
            {
                type = registry.FindTypeByNamespace(ns, typeName);

                if (type is not null)
                {
                    return type;
                }
            }

            return null;
        }

        private void AppendHoistedStatements(List<BoundStatement>? statements)
        {
            if (statements is null || statements.Count == 0)
            {
                return;
            }

            _hoistedStatements ??= new List<BoundStatement>();
            _hoistedStatements.AddRange(statements);
        }

        private BoundExpression FreezeCompoundTarget(
            BoundExpression target,
            bool rhsMayHaveSideEffects,
            ref List<BoundStatement>? prelude)
        {
            if (target is BoundDereferenceExpression deref)
            {
                BoundExpression frozenPtr = HoistValueIfNeeded(deref.Operand, rhsMayHaveSideEffects, ref prelude);
                return ReferenceEquals(frozenPtr, deref.Operand)
                    ? deref
                    : new BoundDereferenceExpression(frozenPtr, deref.PointerType);
            }

            if (target is BoundIndexExpression index)
            {
                bool indexHasEffects = MayHaveSideEffects(index.Index);
                BoundExpression frozenContainer = index.Expression.Type is FixedArrayTypeSymbol
                    ? FreezeCompoundTarget(index.Expression, indexHasEffects || rhsMayHaveSideEffects, ref prelude)
                    : HoistValueIfNeeded(
                        index.Expression,
                        indexHasEffects || rhsMayHaveSideEffects,
                        ref prelude);
                BoundExpression frozenIndex = HoistValueIfNeeded(
                    index.Index,
                    rhsMayHaveSideEffects,
                    ref prelude);

                return ReferenceEquals(frozenContainer, index.Expression) && ReferenceEquals(frozenIndex, index.Index)
                    ? index
                    : new BoundIndexExpression(frozenContainer, frozenIndex, index.Type);
            }

            if (target is BoundFieldAccessExpression field)
            {
                if (field.Expression.Type is StructSymbol { IsReferenceType: false })
                {
                    BoundExpression frozenStructTarget = FreezeCompoundTarget(field.Expression, rhsMayHaveSideEffects, ref prelude);
                    return ReferenceEquals(frozenStructTarget, field.Expression)
                        ? field
                        : new BoundFieldAccessExpression(frozenStructTarget, field.FieldName, field.Field);
                }

                BoundExpression frozenReceiver = HoistValueIfNeeded(field.Expression, rhsMayHaveSideEffects, ref prelude);
                return ReferenceEquals(frozenReceiver, field.Expression)
                    ? field
                    : new BoundFieldAccessExpression(frozenReceiver, field.FieldName, field.Field);
            }

            return target;
        }

        private BoundExpression HoistValueIfNeeded(
            BoundExpression expression,
            bool laterMayHaveSideEffects,
            ref List<BoundStatement>? prelude)
        {
            if (!NeedsHoisting(expression, laterMayHaveSideEffects))
            {
                return expression;
            }

            LocalVariableSymbol temp = new LocalVariableSymbol(
                $"__prl_ca_{_compoundTempCounter++}",
                isReadOnly: true,
                expression.Type);
            prelude ??= new List<BoundStatement>();
            prelude.Add(new BoundVariableDeclaration(temp, expression));

            return new BoundVariableExpression(temp);
        }

        private static bool MayHaveSideEffects(BoundExpression root)
        {
            Stack<BoundExpression> worklist = new Stack<BoundExpression>();
            worklist.Push(root);

            while (worklist.Count > 0)
            {
                BoundExpression current = worklist.Pop();
                switch (current)
                {
                    case BoundLiteralExpression:
                    case BoundVariableExpression:
                    case BoundNullExpression:
                    case BoundEnumMemberExpression:
                    case BoundFunctionReference:
                    case BoundErrorExpression:
                        break;
                    case BoundUnaryExpression unary:
                        worklist.Push(unary.Operand);
                        break;
                    case BoundBinaryExpression binary:
                        worklist.Push(binary.Left);
                        worklist.Push(binary.Right);
                        break;
                    case BoundConversionExpression conversion:
                        worklist.Push(conversion.Expression);
                        break;
                    case BoundCastExpression cast:
                        worklist.Push(cast.Expression);
                        break;
                    case BoundFieldAccessExpression field:
                        worklist.Push(field.Expression);
                        break;
                    case BoundIndexExpression index:
                        worklist.Push(index.Expression);
                        worklist.Push(index.Index);
                        break;
                    case BoundDereferenceExpression deref:
                        worklist.Push(deref.Operand);
                        break;
                    case BoundAddressOfExpression addr:
                        worklist.Push(addr.Operand);
                        break;
                    case BoundLengthExpression length:
                        worklist.Push(length.Target);
                        break;
                    case BoundHashExpression hash:
                        worklist.Push(hash.Operand);
                        break;
                    default:
                        return true;
                }
            }

            return false;
        }

        private static bool NeedsHoisting(BoundExpression expression, bool laterMayHaveSideEffects)
        {
            if (expression is BoundLiteralExpression)
            {
                return false;
            }

            if (expression is BoundVariableExpression && !laterMayHaveSideEffects)
            {
                return false;
            }

            return true;
        }

        private bool ValidateAssignableTarget(ExpressionSyntax leftSyntax, BoundExpression boundLhs)
        {
            if (boundLhs is BoundVariableExpression)
            {
                return true;
            }

            if (boundLhs is BoundDereferenceExpression derefExpression)
            {
                if (!derefExpression.PointerType.IsMutable)
                {
                    _diagnostics.ReportCannotWriteThroughReadOnlyPointer(leftSyntax.Location, derefExpression.PointerType);
                    return false;
                }

                return true;
            }

            if (boundLhs is BoundIndexExpression indexExpression)
            {
                if (indexExpression.Expression.Type is SliceTypeSymbol { IsMutable: false } readOnlySlice)
                {
                    _diagnostics.ReportCannotMutateReadOnlySlice(leftSyntax.Location, readOnlySlice);
                    return false;
                }

                if (indexExpression.Expression.Type is PointerTypeSymbol { IsMutable: false } readOnlyPointer)
                {
                    _diagnostics.ReportCannotWriteThroughReadOnlyPointer(leftSyntax.Location, readOnlyPointer);
                    return false;
                }

                return true;
            }

            if (boundLhs is BoundFieldAccessExpression fieldAccess)
            {
                if (IsThroughReadOnlySlice(fieldAccess.Expression, out SliceTypeSymbol? readOnlySlice))
                {
                    _diagnostics.ReportCannotMutateReadOnlySlice(leftSyntax.Location, readOnlySlice!);
                    return false;
                }

                if (IsThroughReadOnlyPointer(fieldAccess.Expression, out PointerTypeSymbol? readOnlyPointer))
                {
                    _diagnostics.ReportCannotWriteThroughReadOnlyPointer(leftSyntax.Location, readOnlyPointer!);
                    return false;
                }

                return true;
            }

            _diagnostics.ReportInvalidAssignmentTarget(leftSyntax.Location);
            return false;
        }

        /// <summary>
        /// The name an imp member on <paramref name="type"/> would be declared under.
        /// </summary>
        /// <remarks>
        /// A generic instantiation resolves to its template, so <c>DynArray&lt;int&gt;</c> and
        /// <c>DynArray&lt;string&gt;</c> share one set of members. The primitive arms resolve to nothing
        /// today; they exist because migrating the builtin array and string methods to <c>imp</c> blocks
        /// written in ProLang is the eventual plan, and this is where that lands.
        /// </remarks>
        private static bool IsIntegerType(TypeSymbol type)
        {
            return type == TypeSymbol.Int
                || type == TypeSymbol.Int8
                || type == TypeSymbol.UInt8
                || type == TypeSymbol.Int16
                || type == TypeSymbol.UInt16
                || type == TypeSymbol.UInt32
                || type == TypeSymbol.Int64
                || type == TypeSymbol.UInt64;
        }

        private static bool IsThroughReadOnlyPointer(BoundExpression expression, out PointerTypeSymbol? readOnlyPointer)
        {
            BoundExpression current = expression;
            while (true)
            {
                // Reference-type (class) fields live on the heap independently of the pointer to the reference.
                if (current.Type is StructSymbol { IsReferenceType: true })
                {
                    readOnlyPointer = null;
                    return false;
                }

                if (current is BoundDereferenceExpression derefExpr)
                {
                    if (!derefExpr.PointerType.IsMutable)
                    {
                        readOnlyPointer = derefExpr.PointerType;
                        return true;
                    }

                    current = derefExpr.Operand;
                    continue;
                }

                if (current is BoundIndexExpression indexExpr)
                {
                    if (indexExpr.Expression.Type is PointerTypeSymbol { IsMutable: false } pointer)
                    {
                        readOnlyPointer = pointer;
                        return true;
                    }

                    current = indexExpr.Expression;
                    continue;
                }

                if (current is BoundFieldAccessExpression fieldExpr)
                {
                    current = fieldExpr.Expression;
                    continue;
                }

                readOnlyPointer = null;
                return false;
            }
        }

        private static bool IsThroughReadOnlySlice(BoundExpression expression, out SliceTypeSymbol? readOnlySlice)
        {
            BoundExpression current = expression;
            while (true)
            {
                // Reference-type (class) fields live on the heap independently of the slice view.
                if (current.Type is StructSymbol { IsReferenceType: true })
                {
                    readOnlySlice = null;
                    return false;
                }

                if (current is BoundIndexExpression indexExpr)
                {
                    if (indexExpr.Expression.Type is SliceTypeSymbol { IsMutable: false } slice)
                    {
                        readOnlySlice = slice;
                        return true;
                    }

                    current = indexExpr.Expression;
                    continue;
                }

                if (current is BoundFieldAccessExpression fieldExpr)
                {
                    current = fieldExpr.Expression;
                    continue;
                }

                readOnlySlice = null;
                return false;
            }
        }

        private static string? ImpKeyFor(TypeSymbol type) => type switch
        {
            StructSymbol { OriginalGeneric: { } template } => template.Name,
            StructSymbol s => s.Name,
            EnumSymbol e => e.Name,
            _ when type == TypeSymbol.Error => null,
            _ => type.Name,
        };

        private static void InferTypeArguments(
            FunctionSymbol generic,
            ImmutableArray<BoundExpression> args,
            TypeSymbol? expectedReturnType,
            TypeSymbol?[] result)
        {
            for (int i = 0; i < generic.Parameters.Length && i < args.Length; i++)
            {
                ExtractTypeArgs(generic.Parameters[i].Type, args[i].Type, generic.TypeParameters, result);
            }

            if (expectedReturnType is not null)
            {
                ExtractTypeArgs(generic.Type, expectedReturnType, generic.TypeParameters, result);
            }
        }

        private TypeSymbol? LookupType(string name)
        {
            // From the shared table rather than a switch of its own. The switch this replaces had
            // drifted: it had no uint32 case, although TypeSymbol.UInt32 has always existed and all
            // three backends emit it, so `let x: uint32 = 0` was the one integer width that would not
            // bind. A table both this and completion read cannot drift again.
            if (TypeSymbol.Primitives.TryGetValue(name, out TypeSymbol? primitive))
            {
                return primitive;
            }

            if (_scope.TryLookupTypeSymbol(name, out TypeSymbol? typeSymbol))
            {
                return typeSymbol;
            }

            if (_scope.TryLookupType(name, out StructSymbol? structSymbol))
            {
                return structSymbol;
            }

            // Try to find as a .NET type
            Type? dotNetType = DotNetAssemblyRegistry.Instance.FindType(name);
            if (dotNetType is not null)
            {
                return DotNetTypeMapper.MapToProLangType(dotNetType);
            }

            // Try common namespace prefixes
            foreach (string ns in new[] { "System", "System.Collections.Generic", "System.Text", "System.IO" })
            {
                dotNetType = DotNetAssemblyRegistry.Instance.FindTypeByNamespace(ns, name);
                if (dotNetType is not null)
                {
                    return DotNetTypeMapper.MapToProLangType(dotNetType);
                }
            }

            return null;
        }

        private void RegisterGlobalVariables(ImmutableArray<SyntaxTree> syntaxTrees)
        {
            IEnumerable<GlobalStatementSyntax> globalStatements =
                syntaxTrees.SelectMany(st => st.Root.Declarations).OfType<GlobalStatementSyntax>();

            foreach (GlobalStatementSyntax gs in globalStatements)
            {
                if (gs.Statement is VariableStatementSyntax varStmt)
                {
                    TypeSymbol? type = BindTypeClause(varStmt.TypeClause);
                    BoundExpression initializer = type is not null ? BindExpression(varStmt.Expression, type) : BindExpression(varStmt.Expression);
                    TypeSymbol variableType = type ?? initializer.Type;
                    BindVariable(varStmt.Identifier, false, variableType);
                }
            }

            // Declare every `global` across all files before any function body is bound, so a
            // function can reference a global declared in an imported file regardless of order.
            // Initializers are bound afterwards, once the symbols exist.
            foreach (GlobalVariableDeclarationSyntax decl in syntaxTrees
                         .SelectMany(st => st.Root.Declarations)
                         .OfType<GlobalVariableDeclarationSyntax>())
            {
                TypeSymbol? type = BindTypeClause(decl.TypeClause);

                ImmutableArray<AttributeData> globalAttributes = BindAttributes(decl.AttributeLists, ProLangAttributeTargets.Global);

                if (type is null)
                {
                    _diagnostics.ReportGlobalRequiresType(decl.Identifier.Location, decl.Identifier.Text ?? "?");
                    continue;
                }

                BindVariable(decl.Identifier, false, type, globalAttributes);
            }
        }

        /// <summary>
        /// Reports any struct that contains itself by value, directly or through a chain of other structs.
        /// </summary>
        /// <remarks>
        /// Such a struct has no finite size, and nothing downstream would catch it: <c>TypeEmitter</c>
        /// happily emits a value type whose field is that same value type, and the CLR rejects it at load
        /// time with a <c>TypeLoadException</c> rather than anything pointing at the source. The ordering
        /// bug that <see cref="DeclareStructDeclaration"/> fixes used to make this unreachable by reporting
        /// an undefined type instead.
        /// <para>
        /// Only a field whose type is itself a struct forms an edge. An <c>array&lt;T&gt;</c>,
        /// <c>map&lt;K, V&gt;</c>, function type, string, <c>any</c> or .NET type is a single reference of
        /// known size however deeply it nests, which is why <c>struct Ui { data: array&lt;int&gt; }</c> is
        /// legal today and must stay so.
        /// </para>
        /// </remarks>
        private void ReportValueStructCycles(List<(StructDeclarationSyntax Syntax, StructSymbol Symbol)> declared)
        {
            // Colour per symbol: absent = unvisited, false = on the current path, true = fully explored.
            Dictionary<StructSymbol, bool> state = new Dictionary<StructSymbol, bool>();

            foreach (var (syntax, symbol) in declared)
            {
                Visit(symbol, syntax);
            }

            void Visit(StructSymbol symbol, StructDeclarationSyntax? syntax)
            {
                if (state.TryGetValue(symbol, out bool finished))
                {
                    if (!finished && syntax is not null)
                    {
                        _diagnostics.ReportStructCannotContainItself(syntax.Identifier.Location, symbol.Name);
                    }

                    return;
                }

                state[symbol] = false;

                foreach (StructField field in symbol.Fields)
                {
                    // Unwrap inline fixed arrays (`[A; 4]` embeds `A` by value), whereas slices (`[A]`),
                    // classes, and legacy arrays hold references of finite size.
                    TypeSymbol unwrappedFieldType = field.Type;
                    while (unwrappedFieldType is FixedArrayTypeSymbol fixedField)
                    {
                        unwrappedFieldType = fixedField.ElementType;
                    }

                    if (unwrappedFieldType is not StructSymbol { IsReferenceType: false } fieldStruct)
                    {
                        continue;
                    }

                    // A generic instantiation stands in for its template: `struct A<T> { x: A<int> }` is
                    // the same cycle as a direct self-reference, and the instantiation is not itself a
                    // declared symbol.
                    StructSymbol target = fieldStruct.OriginalGeneric ?? fieldStruct;

                    if (state.TryGetValue(target, out bool targetFinished) && !targetFinished)
                    {
                        if (syntax is not null)
                        {
                            _diagnostics.ReportStructCannotContainItself(syntax.Identifier.Location, symbol.Name);
                        }

                        continue;
                    }

                    Visit(target, declared.FirstOrDefault(d => d.Symbol == target).Syntax);
                }

                state[symbol] = true;
            }
        }

        /// <summary>
        /// Resolves a constructor for <paramref name="typeName"/> taking <paramref name="argumentCount"/> arguments.
        /// </summary>
        /// <remarks>
        /// Matching is by arity. Overloaded constructors differing only in parameter types resolve to
        /// whichever comes first, the same limitation the emitter has when converting a reflection
        /// member into a Cecil reference.
        /// </remarks>
        private static DotNetFunctionSymbol? ResolveDotNetConstructor(string typeName, int argumentCount)
        {
            Type? type = FindDotNetType(typeName);

            if (type is null)
            {
                return null;
            }

            ConstructorInfo? constructor = DotNetAssemblyRegistry.GetConstructors(type)
                .FirstOrDefault(c => c.GetParameters().Length == argumentCount);

            return constructor is null ? null : DotNetFunctionSymbol.FromConstructor(constructor);
        }

        /// <summary>
        /// Resolves an instance method on a known .NET type.
        /// </summary>
        /// <remarks>
        /// This used to return null unconditionally, with a comment that the type could not be known
        /// at bind time — true while every .NET value was typed <c>any</c>, but no longer so now that
        /// <see cref="DotNetTypeSymbol"/> carries it. Inherited members are included, so
        /// <c>ToString</c> and friends resolve.
        /// </remarks>
        private static DotNetFunctionSymbol? ResolveDotNetInstanceMethod(Type receiverType, string methodName, int argumentCount)
        {
            MethodInfo? method = receiverType
                .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                .FirstOrDefault(m =>
                    m.Name.Equals(methodName, StringComparison.OrdinalIgnoreCase)
                    && m.GetParameters().Length == argumentCount);

            if (method is not null)
            {
                return DotNetFunctionSymbol.FromInstanceMethod(method);
            }

            // A property read written as a call, e.g. sb.Length().
            PropertyInfo? property = receiverType
                .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                .FirstOrDefault(p => p.Name.Equals(methodName, StringComparison.OrdinalIgnoreCase) && p.GetMethod is not null);

            return property is null || argumentCount != 0
                ? null
                : DotNetFunctionSymbol.FromInstanceMethod(property.GetMethod!);
        }

        /// <summary>
        /// Resolves a .NET static method by type name and method name.
        /// </summary>
        private DotNetFunctionSymbol? ResolveDotNetStaticMethod(string typeName, string methodName, int argumentCount)
        {
            DotNetAssemblyRegistry registry = DotNetAssemblyRegistry.Instance;

            // Try to find the type by full name first
            Type? dotNetType = registry.FindType(typeName);

            if (dotNetType is null)
            {
                dotNetType = registry.FindTypeBySimpleName(typeName);
            }

            if (dotNetType is null)
            {
                // Try common namespace prefixes as fallback
                foreach (string ns in new[] { "System", "System.Collections.Generic", "System.Text", "System.IO", "System.Linq" })
                {
                    dotNetType = registry.FindTypeByNamespace(ns, typeName);
                    if (dotNetType is not null)
                    {
                        break;
                    }
                }
            }

            if (dotNetType is null)
            {
                return null;
            }

            // First try to find a static method. Arity is part of the match: String.Concat has
            // overloads from one to four arguments, and picking whichever came first in metadata
            // order made `String.Concat("a", "b")` fail with "requires 1 arguments but was given 2".
            List<MethodInfo> methods = registry.GetStaticMethods(dotNetType)
                .Where(m => m.Name.Equals(methodName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            MethodInfo? matchingMethod = methods.FirstOrDefault(m => m.GetParameters().Length == argumentCount)
                // No overload of the right arity — fall back to any, so the diagnostic reports the
                // argument-count mismatch against a real signature rather than "method not found".
                ?? methods.FirstOrDefault();

            if (matchingMethod is not null)
            {
                return DotNetFunctionSymbol.FromStaticMethod(matchingMethod);
            }

            // If no method found, try to find a static property
            IReadOnlyList<PropertyInfo> properties = registry.GetStaticProperties(dotNetType);
            PropertyInfo? matchingProperty = properties.FirstOrDefault(p =>
                p.Name.Equals(methodName, StringComparison.OrdinalIgnoreCase));

            if (matchingProperty is not null)
            {
                return DotNetFunctionSymbol.FromStaticProperty(matchingProperty);
            }

            // If still not found, try to find a static field (constants, etc.)
            FieldInfo[] fields = dotNetType.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            FieldInfo? matchingField = fields.FirstOrDefault(f =>
                f.Name.Equals(methodName, StringComparison.OrdinalIgnoreCase));

            if (matchingField is not null)
            {
                return DotNetFunctionSymbol.FromStaticField(matchingField);
            }

            return null;
        }

        /// <summary>
        /// Binds a read of a .NET static property or field written as <c>Type.Member</c>.
        /// </summary>
        /// <returns>
        /// A call to the member's accessor, or <see langword="null"/> if no such member exists —
        /// in which case the caller carries on with ordinary field-access binding.
        /// </returns>
        /// <remarks>
        /// Static properties and fields are exposed as zero-argument functions rather than as a
        /// distinct symbol kind, because reading either compiles to a call or a field load with no
        /// arguments. The emitter already distinguishes them: <c>InteropEmitter.EmitCall</c> checks
        /// for a <c>MethodInfo</c> first, then a field, then a property getter.
        /// </remarks>
        private BoundExpression? TryBindDotNetStaticMember(string typeName, string memberName)
        {
            // Interop members are resolved through the assembly registry rather than the scope's
            // function table, which only holds ProLang functions and builtins.
            DotNetFunctionSymbol? member = ResolveDotNetStaticMethod(typeName, memberName, argumentCount: 0);

            if (member is null)
            {
                return null;
            }

            // Only a member that takes no arguments can be read without a call. A method written
            // without parentheses is a mistake, not a property read, and should keep reporting as one.
            if (!member.Parameters.IsEmpty)
            {
                return null;
            }

            return new BoundCallExpression(member, ImmutableArray<BoundExpression>.Empty);
        }

        private static object? TryFoldBinaryConstant(BoundBinaryExpression binary)
        {
            object? left = TryFoldConstant(binary.Left);
            object? right = TryFoldConstant(binary.Right);

            if (left is null || right is null)
            {
                return null;
            }

            if (left is bool lb && right is bool rb)
            {
                return binary.Op.Kind switch
                {
                    BoundBinaryOperatorKind.LogicalAnd => lb && rb,
                    BoundBinaryOperatorKind.LogicalOr => lb || rb,
                    BoundBinaryOperatorKind.Equals => lb == rb,
                    BoundBinaryOperatorKind.NotEquals => lb != rb,
                    _ => null,
                };
            }

            if (left is string ls && right is string rs)
            {
                return binary.Op.Kind switch
                {
                    BoundBinaryOperatorKind.Addition => ls + rs,
                    BoundBinaryOperatorKind.Equals => ls == rs,
                    BoundBinaryOperatorKind.NotEquals => ls != rs,
                    _ => null,
                };
            }

            if (left is not int l || right is not int r)
            {
                return null;
            }

            // Division and modulo by zero would throw here rather than at the call site, which is not a
            // trade worth making inside the binder — leave them to be reported as non-constant.
            if (r == 0 && binary.Op.Kind is BoundBinaryOperatorKind.Division or BoundBinaryOperatorKind.Modulo)
            {
                return null;
            }

            return binary.Op.Kind switch
            {
                BoundBinaryOperatorKind.Addition => l + r,
                BoundBinaryOperatorKind.Subtraction => l - r,
                BoundBinaryOperatorKind.Multiplication => l * r,
                BoundBinaryOperatorKind.Division => l / r,
                BoundBinaryOperatorKind.Modulo => l % r,
                BoundBinaryOperatorKind.BitwiseAnd => l & r,
                BoundBinaryOperatorKind.BitwiseOr => l | r,
                BoundBinaryOperatorKind.BitwiseXor => l ^ r,
                BoundBinaryOperatorKind.BitwiseLeftShift => l << r,
                BoundBinaryOperatorKind.BitwiseRightShift => l >> r,
                BoundBinaryOperatorKind.Equals => l == r,
                BoundBinaryOperatorKind.NotEquals => l != r,
                BoundBinaryOperatorKind.LessThan => l < r,
                BoundBinaryOperatorKind.LessEqual => l <= r,
                BoundBinaryOperatorKind.GreaterThan => l > r,
                BoundBinaryOperatorKind.GreaterEqual => l >= r,
                _ => null,
            };
        }

        private static object? TryFoldConstant(BoundExpression expression)
        {
            switch (expression)
            {
                case BoundLiteralExpression literal:
                    return literal.Value;

                // Enums erase to Int32, so a member is already the constant the caller wants.
                case BoundEnumMemberExpression member:
                    return member.Member.Value;

                case BoundConversionExpression conversion:
                    return TryFoldConstant(conversion.Expression);

                case BoundUnaryExpression unary:
                    object? operand = TryFoldConstant(unary.Operand);

                    if (operand is null)
                    {
                        return null;
                    }

                    return unary.Op.Kind switch
                    {
                        BoundUnaryOperatorKind.Identity => operand,
                        BoundUnaryOperatorKind.Negation when operand is int i => -i,
                        BoundUnaryOperatorKind.Negation when operand is long l => -l,
                        BoundUnaryOperatorKind.Negation when operand is float f => -f,
                        BoundUnaryOperatorKind.Negation when operand is double d => -d,
                        BoundUnaryOperatorKind.LogicalNegation when operand is bool b => !b,
                        BoundUnaryOperatorKind.OnesComplement when operand is int i2 => ~i2,
                        _ => null,
                    };

                // Folded because `0 - 1` is how this repository writes a negative literal, and because
                // a default like `cap: int = 4 * 1024` reads better than the number it works out to.
                case BoundBinaryExpression binary:
                    return TryFoldBinaryConstant(binary);

                default:
                    return null;
            }
        }

        /// <summary>
        /// Maps the arguments as written onto the parameter list, filling omitted optional parameters
        /// with their defaults.
        /// </summary>
        /// <remarks>
        /// Positional arguments are known to be a prefix of the list — <c>BindCallExpression</c> rejects
        /// a positional argument after a named one — so a positional argument's index is its ordinal.
        /// </remarks>
        private bool TryReorderArguments(
            TextLocation callLocation,
            TextLocation[] argumentLocations,
            FunctionSymbol function,
            SyntaxToken?[] argumentNames,
            ImmutableArray<BoundExpression>.Builder boundArguments,
            out ImmutableArray<BoundExpression>.Builder ordered,
            out TextLocation[] locations)
        {
            ImmutableArray<ParameterSymbol> parameters = function.Parameters;
            BoundExpression?[] slots = new BoundExpression?[parameters.Length];

            ordered = ImmutableArray.CreateBuilder<BoundExpression>(parameters.Length);
            locations = new TextLocation[parameters.Length];

            for (int i = 0; i < boundArguments.Count; i++)
            {
                TextLocation location = argumentLocations[i];
                SyntaxToken? name = argumentNames[i];
                int target;

                if (name is null)
                {
                    if (i >= parameters.Length)
                    {
                        _diagnostics.ReportWrongArgumentCount(callLocation, function.DisplayName,
                            parameters.Length, boundArguments.Count);
                        return false;
                    }

                    target = i;
                }
                else
                {
                    target = -1;

                    for (int p = 0; p < parameters.Length; p++)
                    {
                        if (parameters[p].Name == name.Text)
                        {
                            target = p;
                            break;
                        }
                    }

                    if (target < 0)
                    {
                        _diagnostics.ReportUndefinedArgumentName(name.Location, function.DisplayName, name.Text);
                        return false;
                    }
                }

                if (slots[target] is not null)
                {
                    _diagnostics.ReportArgumentAlreadyGiven(location, parameters[target].Name);
                    return false;
                }

                slots[target] = boundArguments[i];
                locations[target] = location;
            }

            for (int p = 0; p < parameters.Length; p++)
            {
                if (slots[p] is not null)
                {
                    continue;
                }

                ParameterSymbol parameter = parameters[p];

                if (!parameter.IsOptional)
                {
                    _diagnostics.ReportMissingRequiredArgument(callLocation, function.DisplayName, parameter.Name);
                    return false;
                }

                // A fresh literal per call site: the default is a constant, so there is nothing to
                // re-bind and no expression shared between two calls.
                slots[p] = new BoundLiteralExpression(parameter.DefaultValue!);
                locations[p] = callLocation;
            }

            foreach (BoundExpression? slot in slots)
            {
                ordered.Add(slot!);
            }

            return true;
        }

        /// <summary>
        /// Resolves the left of an arrow to the type whose members it names.
        /// </summary>
        /// <remarks>
        /// A bare name that is not a declared variable is a type name — the same rule <c>.</c> already uses
        /// to tell <c>StringBuilder.new()</c> from an instance call, so the two operators never disagree
        /// about what <c>Foo</c> means.
        /// </remarks>
        private bool TryResolveArrowReceiverAsType(
            ExpressionSyntax receiverSyntax,
            out string typeName,
            out ImmutableArray<TypeSyntax> receiverTypeArguments)
        {
            typeName = string.Empty;
            receiverTypeArguments = ImmutableArray<TypeSyntax>.Empty;

            SyntaxToken identifierToken;
            if (receiverSyntax is NameExpressionSyntax nameExpr)
            {
                identifierToken = nameExpr.IdentifierToken;
            }
            else if (receiverSyntax is GenericNameExpressionSyntax genericNameExpr)
            {
                identifierToken = genericNameExpr.IdentifierToken;
                receiverTypeArguments = genericNameExpr.TypeArguments;
            }
            else
            {
                return false;
            }

            string candidate = identifierToken.Text;

            if (receiverTypeArguments.IsEmpty && _scope.TryLookupVariable(candidate, out _))
            {
                return false;
            }

            TypeSymbol? type = LookupType(candidate);

            if (type is not StructSymbol && _scope.TryLookupEnumType(candidate, out EnumSymbol? enumType))
            {
                type = enumType;
            }

            if (type is not (StructSymbol or EnumSymbol))
            {
                return false;
            }

            _recorder?.RecordSymbol(identifierToken.Location, type, OccurrenceKind.Reference);
            typeName = type.Name;

            return true;
        }

        /// <summary>
        /// Tries to resolve a function from .NET assemblies by searching for static methods.
        /// </summary>
        /// <summary>
        /// Last resort for an unqualified call: a public static method of that exact name and arity,
        /// somewhere in the loaded assemblies.
        /// </summary>
        /// <param name="name">The identifier at the call site.</param>
        /// <param name="argumentCount">How many arguments the call passes.</param>
        /// <remarks>
        /// <para>
        /// This used to match <b>case-insensitively</b> and take the <b>first method with the right
        /// name regardless of how many parameters it had</b>, across every loaded assembly in
        /// whatever order reflection produced them. A misspelled call did not report an undefined
        /// function — it silently bound to something in the BCL and then failed with an argument
        /// count complaint about a method the program had never heard of. <c>equals(1)</c> reported
        /// that <c>Equals</c> requires 2 arguments; <c>exit(0)</c> reported that <c>Exit</c> requires
        /// 0. Which method won also depended on assembly load order, so the same source could
        /// diagnose differently depending on what had been imported.
        /// </para>
        /// <para>
        /// Now the name must match exactly — ProLang is case-sensitive everywhere else — the
        /// parameter count must match the call, and a name that resolves to methods on more than one
        /// type is refused rather than picked between. Refusing means the caller reports the
        /// undefined function it actually is, which is what a typo should produce.
        /// </para>
        /// </remarks>
        private DotNetFunctionSymbol? TryResolveDotNetFunction(string name, int argumentCount)
        {
            DotNetAssemblyRegistry registry = DotNetAssemblyRegistry.Instance;

            MethodInfo? match = null;

            // Ordered so that the outcome does not depend on the order reflection happens to return
            // assemblies and types in, which varies with what the program imported.
            foreach (Assembly assembly in registry.GetLoadedAssemblies().OrderBy(a => a.FullName, StringComparer.Ordinal))
            {
                try
                {
                    foreach (Type type in assembly.GetExportedTypes().OrderBy(t => t.FullName, StringComparer.Ordinal))
                    {
                        if (!type.IsPublic)
                        {
                            continue;
                        }

                        foreach (MethodInfo method in registry.GetStaticMethods(type))
                        {
                            if (!string.Equals(method.Name, name, StringComparison.Ordinal)
                                || method.GetParameters().Length != argumentCount)
                            {
                                continue;
                            }

                            if (match is null)
                            {
                                match = method;
                                continue;
                            }

                            // Overloads of the same arity on the same type are already resolved
                            // elsewhere by metadata order; two different types is a genuine
                            // ambiguity that this has no basis for deciding.
                            if (match.DeclaringType != method.DeclaringType)
                            {
                                return null;
                            }
                        }
                    }
                }
                catch (Exception e) when (e is ReflectionTypeLoadException or FileNotFoundException or TypeLoadException)
                {
                    // An assembly whose types cannot be loaded contributes nothing and is not an
                    // error in the program being compiled.
                }
            }

            return match is null ? null : DotNetFunctionSymbol.FromStaticMethod(match);
        }

        #endregion

    }
}
