using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;

using ProLang.Intermediate;
using ProLang.Interop;
using ProLang.Parse;
using ProLang.Symbols;

namespace ProLang.CodeGen.ZeroPsp
{
    /// <summary>
    /// Emits clean-room Zero C# source code from a lowered <see cref="BoundProgram"/> targeting <c>ZeroPsp.Sdk</c>.
    /// </summary>
    /// <remarks>
    /// Generated C# targets <c>ZeroPsp.CoreLib</c>, <c>ZeroPsp.Core</c>, <c>ZeroPsp.Gu</c>, and <c>ZeroPsp.Sys</c>
    /// with zero <c>pspsdk</c>/<c>psp-gcc</c> dependencies, zero reflection fallback, and zero AOT warning suppression.
    /// </remarks>
    internal sealed class ZeroPspBackend
    {
        #region Fields

        private static readonly FrozenSet<string> CSharpKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked",
            "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else",
            "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for",
            "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock",
            "long", "namespace", "new", "null", "object", "operator", "out", "override", "params",
            "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short",
            "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true",
            "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual",
            "void", "volatile", "while",
        }.ToFrozenSet(StringComparer.Ordinal);

        private static readonly FrozenSet<FunctionSymbol> UnsupportedBuiltins = new HashSet<FunctionSymbol>
        {
            BuiltInFunctions.ConsoleHideCursor,
            BuiltInFunctions.ConsoleKeyAvailable,
            BuiltInFunctions.ConsoleReadKey,
            BuiltInFunctions.ConsoleResetColor,
            BuiltInFunctions.ConsoleSetColor,
            BuiltInFunctions.ConsoleSetCursor,
            BuiltInFunctions.ConsoleWrite,
            BuiltInFunctions.FileExists,
            BuiltInFunctions.ReadFile,
            BuiltInFunctions.ReadFileBytes,
            BuiltInFunctions.ReadInput,
            BuiltInFunctions.StringFromChars,
            BuiltInFunctions.WriteFile,
        }.ToFrozenSet();

        private readonly List<(string Name, string ElementType, ImmutableArray<string> Elements)> _constArrays = [];
        private TypeSymbol _currentReturnType = TypeSymbol.Void;
        private readonly DiagnosticBag _diagnostics = new();
        private readonly Dictionary<FunctionSymbol, string> _functionNames = [];
        private readonly Dictionary<VariableSymbol, string> _globalNames = [];
        private int _indent;
        private readonly Dictionary<VariableSymbol, string> _localNames = [];
        private readonly BoundProgram _program;
        private readonly HashSet<BoundLabel> _referencedLabels = [];
        private readonly StringBuilder _sb = new();
        private readonly Dictionary<StructSymbol, string> _structNames = [];

        #endregion

        #region Constructors

        private ZeroPspBackend(BoundProgram program)
        {
            _program = program;
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Emits Zero C# source for <paramref name="program"/> to <paramref name="outputPath"/>.
        /// </summary>
        /// <param name="program">Lowered bound program to emit.</param>
        /// <param name="moduleName">Logical module name used for <c>PspModuleAttribute</c>.</param>
        /// <param name="outputPath">Destination <c>.cs</c> file path.</param>
        /// <returns>Diagnostics for any unsupported features; empty when emission succeeded.</returns>
        /// <remarks>
        /// Validates the entire program for PSP-unsupported features before writing <paramref name="outputPath"/>.
        /// </remarks>
        public static ImmutableArray<Diagnostic> Emit(BoundProgram program, string moduleName, string outputPath)
        {
            ArgumentNullException.ThrowIfNull(program);
            ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);
            ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

            ZeroPspBackend backend = new ZeroPspBackend(program);
            backend.ValidateProgram();

            if (backend._diagnostics.Any())
            {
                return [.. backend._diagnostics];
            }

            backend.EmitAll(moduleName);
            File.WriteAllText(outputPath, backend._sb.ToString());

            return [.. backend._diagnostics];
        }

        /// <summary>
        /// Sanitizes a module name to satisfy <c>ZeroPsp.Generators</c> (<c>PspModuleAttribute</c>: non-whitespace printable ASCII, max 27 characters).
        /// </summary>
        /// <param name="moduleName">Raw module name candidate.</param>
        /// <returns>Sanitized PSP module name.</returns>
        /// <remarks>
        /// Falls back to <c>ProLangApp</c> if the input contains no valid characters.
        /// </remarks>
        public static string SanitizePspModuleName(string moduleName)
        {
            if (string.IsNullOrWhiteSpace(moduleName))
            {
                return "ProLangApp";
            }

            StringBuilder builder = new StringBuilder(moduleName.Length);

            foreach (char ch in moduleName.Trim())
            {
                if (ch >= 0x20 && ch <= 0x7E && ch is not '"' and not '\\')
                {
                    builder.Append(ch);
                }
                else
                {
                    builder.Append('_');
                }

                if (builder.Length == 27)
                {
                    break;
                }
            }

            string result = builder.ToString().Trim();

            return string.IsNullOrWhiteSpace(result) ? "ProLangApp" : result;
        }

        #endregion

        #region Private Methods

        private string ArrayExpression(BoundArrayExpression array)
        {
            TypeSymbol elemType = ElementTypeOf(array.Type);

            if (array.Elements.IsEmpty)
            {
                return $"ProLangZeroPspRuntime.ArrayNew<{TypeName(elemType)}>(0)";
            }

            string[] elements = new string[array.Elements.Length];

            for (int i = 0; i < array.Elements.Length; i++)
            {
                elements[i] = Coerce(array.Elements[i], elemType);
            }

            // Roslyn lowers constant array literals with >= 3 elements to RuntimeHelpers.InitializeArray,
            // which ZeroPsp.CoreLib does not provide. Emit a dedicated per-call allocation helper instead.
            if (array.Elements.Length >= 3 && array.Elements.All(IsCompileTimeConstant))
            {
                string helperName = $"__ConstArr_{_constArrays.Count}";
                _constArrays.Add((helperName, TypeName(elemType), [.. elements]));

                return $"{helperName}()";
            }

            return $"new {TypeName(elemType)}[] {{ {string.Join(", ", elements)} }}";
        }

        private void AssignFunctionNames()
        {
            HashSet<string> used = new HashSet<string>(StringComparer.Ordinal)
            {
                "Main",
                "Program_Main",
                "__InitGlobals",
            };

            foreach (string globalName in _globalNames.Values)
            {
                used.Add(globalName);
            }

            foreach (FunctionSymbol fn in _program.ExternFunctions.OrderBy(f => f.Name, StringComparer.Ordinal))
            {
                string baseName = Identifier(fn.Name);
                string candidate = baseName;
                int suffix = 2;

                while (!used.Add(candidate))
                {
                    candidate = $"{baseName}__{suffix++}";
                }

                _functionNames[fn] = candidate;
            }

            foreach (FunctionSymbol fn in _program.Functions.Keys.OrderBy(f => f.Name, StringComparer.Ordinal))
            {
                if (fn.Name == SyntheticNames.GlobalsInit || fn.Name == SyntheticNames.Main)
                {
                    continue;
                }

                string baseName = Identifier(fn.Name);
                string candidate = baseName;
                int suffix = 2;

                while (!used.Add(candidate))
                {
                    candidate = $"{baseName}__{suffix++}";
                }

                _functionNames[fn] = candidate;
            }
        }

        private void AssignGlobalNames()
        {
            HashSet<string> used = new HashSet<string>(StringComparer.Ordinal);

            foreach (VariableSymbol global in _program.GlobalVariables)
            {
                string baseName = "__g_" + Identifier(global.Name);
                string candidate = baseName;
                int suffix = 2;

                while (!used.Add(candidate))
                {
                    candidate = $"{baseName}__{suffix++}";
                }

                _globalNames[global] = candidate;
            }
        }

        private void AssignStructNames(List<StructSymbol> structTypes)
        {
            HashSet<string> used = new HashSet<string>(StringComparer.Ordinal)
            {
                "Program",
            };

            foreach (StructSymbol structType in structTypes)
            {
                string baseName = Identifier(structType.Name);
                string candidate = baseName;
                int suffix = 2;

                while (!used.Add(candidate))
                {
                    candidate = $"{baseName}__{suffix++}";
                }

                _structNames[structType] = candidate;
            }
        }

        private string BinaryExpression(BoundBinaryExpression node)
        {
            string left = Expression(node.Left);
            string right = Expression(node.Right);

            string? op = node.Op.Kind switch
            {
                BoundBinaryOperatorKind.Addition => "+",
                BoundBinaryOperatorKind.Subtraction => "-",
                BoundBinaryOperatorKind.Multiplication => "*",
                BoundBinaryOperatorKind.Division => "/",
                BoundBinaryOperatorKind.Modulo => "%",
                BoundBinaryOperatorKind.Equals => "==",
                BoundBinaryOperatorKind.NotEquals => "!=",
                BoundBinaryOperatorKind.LessThan => "<",
                BoundBinaryOperatorKind.LessEqual => "<=",
                BoundBinaryOperatorKind.GreaterThan => ">",
                BoundBinaryOperatorKind.GreaterEqual => ">=",
                BoundBinaryOperatorKind.LogicalAnd => "&&",
                BoundBinaryOperatorKind.LogicalOr => "||",
                BoundBinaryOperatorKind.BitwiseAnd => "&",
                BoundBinaryOperatorKind.BitwiseOr => "|",
                BoundBinaryOperatorKind.BitwiseXor => "^",
                BoundBinaryOperatorKind.BitwiseLeftShift => "<<",
                BoundBinaryOperatorKind.BitwiseRightShift => ">>",
                _ => null,
            };

            if (op is null)
            {
                return Unsupported(node);
            }

            if (node.Op.Kind == BoundBinaryOperatorKind.Addition && node.Op.Type == TypeSymbol.String)
            {
                return $"ProLangZeroPspRuntime.Concat({ConcatOperand(node.Left)}, {ConcatOperand(node.Right)})";
            }

            if (node.Op.Kind is BoundBinaryOperatorKind.Equals or BoundBinaryOperatorKind.NotEquals
                && (node.Left.Type == TypeSymbol.String || node.Right.Type == TypeSymbol.String))
            {
                string eq = $"ProLangZeroPspRuntime.StringEquals({StringOrNullOperand(node.Left)}, {StringOrNullOperand(node.Right)})";

                return node.Op.Kind == BoundBinaryOperatorKind.NotEquals ? $"(!{eq})" : eq;
            }

            string leftType = TypeName(node.Left.Type);
            string rightType = TypeName(node.Right.Type);

            if (node.Op.Kind is BoundBinaryOperatorKind.BitwiseLeftShift or BoundBinaryOperatorKind.BitwiseRightShift
                && rightType != "int")
            {
                right = $"(int)({right})";
            }

            if (leftType == "object" && rightType != "object" && node.Right is not BoundNullExpression)
            {
                left = $"({rightType})({left})";
            }
            else if (rightType == "object" && leftType != "object" && node.Left is not BoundNullExpression)
            {
                right = $"({leftType})({right})";
            }

            string result = $"({left} {op} {right})";

            if (node.Op.Kind is not (BoundBinaryOperatorKind.Equals
                or BoundBinaryOperatorKind.NotEquals
                or BoundBinaryOperatorKind.LessThan
                or BoundBinaryOperatorKind.LessEqual
                or BoundBinaryOperatorKind.GreaterThan
                or BoundBinaryOperatorKind.GreaterEqual
                or BoundBinaryOperatorKind.LogicalAnd
                or BoundBinaryOperatorKind.LogicalOr))
            {
                string resultType = TypeName(node.Type);

                if (IsNarrowerThanInt(resultType))
                {
                    return $"(({resultType}){result})";
                }
            }

            return result;
        }

        private string CallExpression(BoundCallExpression node)
        {
            FunctionSymbol fn = node.Function;
            ImmutableArray<BoundExpression> args = node.Arguments;

            if (ReferenceEquals(fn, BuiltInFunctions.Print))
            {
                BoundExpression value = UnwrapAny(args[0]);

                if (value.Type == TypeSymbol.Any || value.Type is FunctionTypeSymbol)
                {
                    return $"ProLangZeroPspRuntime.Print({ConcatOperand(value)})";
                }

                return $"ProLangZeroPspRuntime.Print({Expression(value)})";
            }

            if (ReferenceEquals(fn, BuiltInFunctions.Assert))
            {
                return $"ProLangZeroPspRuntime.Assert({Coerce(args[0], TypeSymbol.Bool)}, {StringCoerce(args[1])})";
            }

            if (ReferenceEquals(fn, BuiltInFunctions.PspInit))
            {
                return "ProLangZeroPspRuntime.PspInit()";
            }

            if (ReferenceEquals(fn, BuiltInFunctions.PspClear))
            {
                return $"ProLangZeroPspRuntime.PspClear({Coerce(args[0], TypeSymbol.Int)})";
            }

            if (ReferenceEquals(fn, BuiltInFunctions.PspFillRect))
            {
                return $"ProLangZeroPspRuntime.PspFillRect({Coerce(args[0], TypeSymbol.Int)}, {Coerce(args[1], TypeSymbol.Int)}, {Coerce(args[2], TypeSymbol.Int)}, {Coerce(args[3], TypeSymbol.Int)}, {Coerce(args[4], TypeSymbol.Int)})";
            }

            if (ReferenceEquals(fn, BuiltInFunctions.PspDrawLine))
            {
                return $"ProLangZeroPspRuntime.PspDrawLine({Coerce(args[0], TypeSymbol.Int)}, {Coerce(args[1], TypeSymbol.Int)}, {Coerce(args[2], TypeSymbol.Int)}, {Coerce(args[3], TypeSymbol.Int)}, {Coerce(args[4], TypeSymbol.Int)})";
            }

            if (ReferenceEquals(fn, BuiltInFunctions.PspDrawText))
            {
                return $"ProLangZeroPspRuntime.PspDrawText({Coerce(args[0], TypeSymbol.Int)}, {Coerce(args[1], TypeSymbol.Int)}, {StringCoerce(args[2])}, {Coerce(args[3], TypeSymbol.Int)})";
            }

            if (ReferenceEquals(fn, BuiltInFunctions.PspSwapBuffers))
            {
                return "ProLangZeroPspRuntime.PspSwapBuffers()";
            }

            if (ReferenceEquals(fn, BuiltInFunctions.PspVsync))
            {
                return "ProLangZeroPspRuntime.PspVsync()";
            }

            if (ReferenceEquals(fn, BuiltInFunctions.PspButtonsHeld))
            {
                return "ProLangZeroPspRuntime.PspButtonsHeld()";
            }

            if (ReferenceEquals(fn, BuiltInFunctions.PspButtonPressed))
            {
                return $"ProLangZeroPspRuntime.PspButtonPressed({Coerce(args[0], TypeSymbol.Int)})";
            }

            if (ReferenceEquals(fn, BuiltInFunctions.TimeMillis))
            {
                return "ProLangZeroPspRuntime.TimeMillis()";
            }

            if (ReferenceEquals(fn, BuiltInFunctions.ThreadSleep))
            {
                return $"ProLangZeroPspRuntime.ThreadSleep({Coerce(args[0], TypeSymbol.Int)})";
            }

            if (ReferenceEquals(fn, BuiltInFunctions.StringLength))
            {
                return $"ProLangZeroPspRuntime.StringLength({Expression(UnwrapAny(args[0]))})";
            }

            if (ReferenceEquals(fn, BuiltInFunctions.ArrayLength))
            {
                return $"ProLangZeroPspRuntime.ArrayLength({Expression(UnwrapAny(args[0]))})";
            }

            if (ReferenceEquals(fn, BuiltInFunctions.ArrayNew))
            {
                return $"ProLangZeroPspRuntime.ArrayNew<object>({Coerce(args[0], TypeSymbol.Int)})";
            }

            if (ReferenceEquals(fn, BuiltInFunctions.Min))
            {
                return $"ProLangZeroPspRuntime.Min({Coerce(args[0], TypeSymbol.Int)}, {Coerce(args[1], TypeSymbol.Int)})";
            }

            if (ReferenceEquals(fn, BuiltInFunctions.Max))
            {
                return $"ProLangZeroPspRuntime.Max({Coerce(args[0], TypeSymbol.Int)}, {Coerce(args[1], TypeSymbol.Int)})";
            }

            if (ReferenceEquals(fn, BuiltInFunctions.Random))
            {
                return $"ProLangZeroPspRuntime.Random({Coerce(args[0], TypeSymbol.Int)})";
            }

            if (ReferenceEquals(fn, BuiltInFunctions.StringCharAt))
            {
                return $"ProLangZeroPspRuntime.CharAt({Expression(UnwrapAny(args[0]))}, {Coerce(args[1], TypeSymbol.Int)})";
            }

            if (ReferenceEquals(fn, BuiltInFunctions.StringCharCode))
            {
                return $"ProLangZeroPspRuntime.CharCode({Expression(UnwrapAny(args[0]))}, {Coerce(args[1], TypeSymbol.Int)})";
            }

            if (ReferenceEquals(fn, BuiltInFunctions.StringSubstring))
            {
                return $"ProLangZeroPspRuntime.Substring({Expression(UnwrapAny(args[0]))}, {Coerce(args[1], TypeSymbol.Int)}, {Coerce(args[2], TypeSymbol.Int)})";
            }

            if (ReferenceEquals(fn, BuiltInFunctions.StringIndexOf))
            {
                return $"ProLangZeroPspRuntime.IndexOf({Expression(UnwrapAny(args[0]))}, {StringCoerce(args[1])})";
            }

            List<string> renderedArgs = new List<string>(args.Length);

            for (int i = 0; i < args.Length; i++)
            {
                TypeSymbol targetType = i < fn.Parameters.Length ? fn.Parameters[i].Type : args[i].Type;
                renderedArgs.Add(Coerce(args[i], targetType));
            }

            return $"{FunctionName(fn)}({string.Join(", ", renderedArgs)})";
        }

        private string Cast(BoundCastExpression node)
        {
            string target = TypeName(node.TargetType);
            string inner = Expression(node.Expression);

            if (node.TargetType is FunctionTypeSymbol)
            {
                return $"(({target})(nint)({inner}))";
            }

            return IsValueTypeName(target)
                ? $"(({target})({inner}))"
                : $"(({inner}) as {target})";
        }

        private string Coerce(BoundExpression expression, TypeSymbol targetType)
        {
            if (targetType == TypeSymbol.Any && expression is BoundFunctionReference funcRef)
            {
                return $"(object)(nint)(({TypeName(funcRef.Type)})(&{FunctionName(funcRef.Function)}))";
            }

            string rendered = Expression(expression);
            string target = TypeName(targetType);
            string source = TypeName(expression.Type);

            if (target == "object")
            {
                if (expression.Type is FunctionTypeSymbol)
                {
                    return $"(object)(nint)({rendered})";
                }

                return rendered;
            }

            if (targetType == TypeSymbol.Bool && expression.Type != TypeSymbol.Bool)
            {
                return source == "object"
                    ? $"ProLangZeroPspRuntime.ToBool({rendered})"
                    : $"(({rendered}) != 0)";
            }

            if (IsNarrowerThanInt(target) && expression is BoundBinaryExpression or BoundUnaryExpression)
            {
                return $"(({target})({rendered}))";
            }

            if (target == source)
            {
                return rendered;
            }

            if (targetType is FunctionTypeSymbol && source == "object")
            {
                return $"(({target})(nint)({rendered}))";
            }

            if (source == "object" || (IsNumericName(target) && IsNumericName(source)))
            {
                return $"(({target})({rendered}))";
            }

            return rendered;
        }

        private void CollectReferencedLabels(BoundBlockStatement body)
        {
            _referencedLabels.Clear();

            foreach (BoundStatement statement in body.Statements)
            {
                if (statement is BoundGotoStatement g)
                {
                    _referencedLabels.Add(g.BoundLabel);
                }
                else if (statement is BoundConditionalGotoStatement cg)
                {
                    _referencedLabels.Add(cg.BoundLabel);
                }
            }
        }

        private List<StructSymbol> CollectStructTypes()
        {
            Dictionary<string, StructSymbol> found = new Dictionary<string, StructSymbol>(StringComparer.Ordinal);

            foreach (StructSymbol structType in _program.StructTypes)
            {
                if (!structType.IsGeneric)
                {
                    Add(structType);
                }
            }

            foreach (VariableSymbol global in _program.GlobalVariables)
            {
                Add(global.Type);
            }

            foreach (var (function, body) in _program.Functions)
            {
                Add(function.Type);

                foreach (ParameterSymbol parameter in function.Parameters)
                {
                    Add(parameter.Type);
                }

                foreach (BoundStatement statement in body.Statements)
                {
                    CollectTypesFromStatement(statement, Add);
                }
            }

            bool grew;

            do
            {
                grew = false;

                foreach (StructSymbol structType in found.Values.ToList())
                {
                    foreach (StructField field in structType.Fields)
                    {
                        grew |= Add(field.Type);
                    }
                }
            }
            while (grew);

            return [.. found.Values.OrderBy(s => s.Name, StringComparer.Ordinal)];

            bool Add(TypeSymbol type)
            {
                foreach (TypeSymbol argument in type.TypeArguments)
                {
                    Add(argument);
                }

                if (type is FunctionTypeSymbol fnType)
                {
                    Add(fnType.ReturnType);

                    foreach (TypeSymbol paramType in fnType.ParameterTypes)
                    {
                        Add(paramType);
                    }
                }

                return type is StructSymbol structType
                    && !structType.IsGeneric
                    && found.TryAdd(structType.Name, structType);
            }
        }

        private static void CollectTypesFromExpression(BoundExpression? expression, Func<TypeSymbol, bool> addType)
        {
            if (expression is null)
            {
                return;
            }

            addType(expression.Type);

            switch (expression)
            {
                case BoundUnaryExpression unary:
                    CollectTypesFromExpression(unary.Operand, addType);
                    break;
                case BoundBinaryExpression binary:
                    CollectTypesFromExpression(binary.Left, addType);
                    CollectTypesFromExpression(binary.Right, addType);
                    break;
                case BoundAssignmentExpression assignment:
                    addType(assignment.Variable.Type);
                    CollectTypesFromExpression(assignment.Expression, addType);
                    break;
                case BoundCallExpression call:
                    foreach (BoundExpression arg in call.Arguments)
                    {
                        CollectTypesFromExpression(arg, addType);
                    }

                    break;
                case BoundConversionExpression conversion:
                    CollectTypesFromExpression(conversion.Expression, addType);
                    break;
                case BoundCastExpression cast:
                    addType(cast.TargetType);
                    CollectTypesFromExpression(cast.Expression, addType);
                    break;
                case BoundArrayExpression array:
                    foreach (BoundExpression element in array.Elements)
                    {
                        CollectTypesFromExpression(element, addType);
                    }

                    break;
                case BoundArrayNewExpression arrayNew:
                    addType(arrayNew.ElementType);
                    CollectTypesFromExpression(arrayNew.SizeExpression, addType);
                    break;
                case BoundSliceAllocExpression sliceAlloc:
                    addType(sliceAlloc.ElementType);
                    CollectTypesFromExpression(sliceAlloc.SizeExpression, addType);
                    break;
                case BoundArrayRepeatExpression repeat:
                    addType(repeat.FixedType.ElementType);
                    CollectTypesFromExpression(repeat.Value, addType);
                    break;
                case BoundSliceExpression slice:
                    addType(slice.SliceType.ElementType);
                    CollectTypesFromExpression(slice.Target, addType);
                    if (slice.Start is not null)
                    {
                        CollectTypesFromExpression(slice.Start, addType);
                    }
                    if (slice.End is not null)
                    {
                        CollectTypesFromExpression(slice.End, addType);
                    }
                    break;
                case BoundLengthExpression length:
                    CollectTypesFromExpression(length.Target, addType);
                    break;
                case BoundHashExpression hash:
                    CollectTypesFromExpression(hash.Operand, addType);
                    break;
                case BoundAddressOfExpression addrOf:
                    CollectTypesFromExpression(addrOf.Operand, addType);
                    break;
                case BoundDereferenceExpression deref:
                    CollectTypesFromExpression(deref.Operand, addType);
                    break;
                case BoundDereferenceAssignmentExpression derefAssign:
                    CollectTypesFromExpression(derefAssign.Pointer, addType);
                    CollectTypesFromExpression(derefAssign.Value, addType);
                    break;
                case BoundPointerArithmeticExpression ptrArith:
                    CollectTypesFromExpression(ptrArith.Pointer, addType);
                    CollectTypesFromExpression(ptrArith.Offset, addType);
                    break;
                case BoundAllegrexIntrinsicExpression allegrex:
                    foreach (BoundExpression arg in allegrex.Arguments)
                    {
                        CollectTypesFromExpression(arg, addType);
                    }
                    break;
                case BoundIndexExpression index:
                    CollectTypesFromExpression(index.Expression, addType);
                    CollectTypesFromExpression(index.Index, addType);
                    break;
                case BoundIndexAssignmentExpression indexAssign:
                    CollectTypesFromExpression(indexAssign.LHS, addType);
                    CollectTypesFromExpression(indexAssign.Index, addType);
                    CollectTypesFromExpression(indexAssign.RHS, addType);
                    break;
                case BoundFieldAccessExpression fieldAccess:
                    CollectTypesFromExpression(fieldAccess.Expression, addType);
                    break;
                case BoundFieldAssignmentExpression fieldAssign:
                    CollectTypesFromExpression(fieldAssign.Expression, addType);
                    CollectTypesFromExpression(fieldAssign.Value, addType);
                    break;
                case BoundStructCreationExpression structCreation:
                    addType(structCreation.StructType);

                    foreach (BoundExpression fieldValue in structCreation.FieldValues)
                    {
                        CollectTypesFromExpression(fieldValue, addType);
                    }

                    break;
                case BoundIndirectCallExpression indirectCall:
                    CollectTypesFromExpression(indirectCall.Target, addType);

                    foreach (BoundExpression arg in indirectCall.Arguments)
                    {
                        CollectTypesFromExpression(arg, addType);
                    }

                    break;
            }
        }

        private static void CollectTypesFromStatement(BoundStatement statement, Func<TypeSymbol, bool> addType)
        {
            switch (statement)
            {
                case BoundVariableDeclaration declaration:
                    addType(declaration.Variable.Type);
                    CollectTypesFromExpression(declaration.Initializer, addType);
                    break;
                case BoundExpressionStatement exprStmt:
                    CollectTypesFromExpression(exprStmt.Expression, addType);
                    break;
                case BoundReturnStatement ret:
                    CollectTypesFromExpression(ret.Expression, addType);
                    break;
                case BoundConditionalGotoStatement condGoto:
                    CollectTypesFromExpression(condGoto.Condition, addType);
                    break;
            }
        }

        private string ConcatOperand(BoundExpression operand)
        {
            operand = UnwrapAny(operand);

            if (operand.Type == TypeSymbol.String)
            {
                return Expression(operand);
            }

            if (operand.Type == TypeSymbol.Char)
            {
                return $"ProLangZeroPspRuntime.CharToString({Expression(operand)})";
            }

            if (operand.Type == TypeSymbol.Bool)
            {
                return $"ProLangZeroPspRuntime.BoolToString({Expression(operand)})";
            }

            if (operand.Type == TypeSymbol.Int || operand.Type == TypeSymbol.Int8 || operand.Type == TypeSymbol.Int16 || operand.Type is EnumSymbol)
            {
                return $"ProLangZeroPspRuntime.IntToString((int)({Expression(operand)}))";
            }

            if (operand.Type == TypeSymbol.UInt8 || operand.Type == TypeSymbol.UInt16 || operand.Type == TypeSymbol.UInt32)
            {
                return $"ProLangZeroPspRuntime.UIntToString((uint)({Expression(operand)}))";
            }

            if (operand.Type == TypeSymbol.Int64)
            {
                return $"ProLangZeroPspRuntime.Int64ToString({Expression(operand)})";
            }

            if (operand.Type == TypeSymbol.UInt64)
            {
                return $"ProLangZeroPspRuntime.UInt64ToString({Expression(operand)})";
            }

            if (operand.Type == TypeSymbol.Float || operand.Type == TypeSymbol.Float32 || operand.Type == TypeSymbol.Float64)
            {
                return $"ProLangZeroPspRuntime.FloatToString((float)({Expression(operand)}))";
            }

            if (operand is BoundFunctionReference funcRef)
            {
                return "\"<function>\"";
            }

            if (operand.Type is FunctionTypeSymbol)
            {
                return "\"<function>\"";
            }

            return $"ProLangZeroPspRuntime.AnyToString({Expression(operand)})";
        }

        private string Conversion(BoundConversionExpression node)
        {
            TypeSymbol from = node.Expression.Type;
            TypeSymbol to = node.Type;

            if (to is SliceTypeSymbol sliceTo)
            {
                if (from is FixedArrayTypeSymbol || from.Name == "array")
                {
                    return $"PrlSlice<{TypeName(sliceTo.ElementType)}>.FromArray({Expression(node.Expression)})";
                }

                return Expression(node.Expression);
            }

            if (to == TypeSymbol.String)
            {
                return ConcatOperand(node.Expression);
            }

            if (to == TypeSymbol.Any && node.Expression is BoundFunctionReference funcRef)
            {
                return $"(object)(nint)(({TypeName(funcRef.Type)})(&{FunctionName(funcRef.Function)}))";
            }

            string inner = Expression(node.Expression);

            if (to == TypeSymbol.Bool && from != TypeSymbol.Bool)
            {
                return from == TypeSymbol.Any
                    ? $"ProLangZeroPspRuntime.ToBool({inner})"
                    : $"(({inner}) != 0)";
            }

            if (to == TypeSymbol.Any)
            {
                return from is FunctionTypeSymbol
                    ? $"(object)(nint)({inner})"
                    : $"(object)({inner})";
            }

            if (to is FunctionTypeSymbol && from == TypeSymbol.Any)
            {
                return $"(({TypeName(to)})(nint)({inner}))";
            }

            return $"(({TypeName(to)})({inner}))";
        }

        private static TypeSymbol ElementTypeOf(TypeSymbol containerType) =>
            containerType.TypeArguments.Length switch
            {
                1 => containerType.TypeArguments[0],
                _ => TypeSymbol.Any,
            };

        private void EmitAll(string moduleName)
        {
            string pspModuleName = SanitizePspModuleName(moduleName);

            Line("// <auto-generated>");
            Line($"// Clean-room Zero C# output for '{moduleName}', produced by prolang --emit-psp.");
            Line("// </auto-generated>");
            Line("#nullable disable");
            Line();
            Line("using System.Runtime.CompilerServices;");
            Line("using System.Runtime.InteropServices;");
            Line();
            Line("using ProLang.ZeroPsp;");
            Line("using ZeroPsp.Sys;");
            Line();
            Line($"[assembly: PspModule(\"{pspModuleName}\", Attributes = 0, Major = 1, Minor = 0)]");
            Line();
            Line("namespace ProLang.ZeroPspApp");
            Line("{");
            _indent++;

            List<StructSymbol> structTypes = CollectStructTypes();
            AssignStructNames(structTypes);
            AssignGlobalNames();
            AssignFunctionNames();

            EmitStructs(structTypes);

            Line("internal static unsafe class Program");
            Line("{");
            _indent++;

            EmitGlobalFields();
            EmitFunctions();
            EmitConstArrayHelpers();
            EmitEntryPoints();

            _indent--;
            Line("}");

            _indent--;
            Line("}");
        }

        private void EmitConstArrayHelpers()
        {
            foreach (var (name, elementType, elements) in _constArrays)
            {
                Line($"private static {elementType}[] {name}()");
                Line("{");
                _indent++;
                Line($"{elementType}[] arr = new {elementType}[{elements.Length}];");

                for (int i = 0; i < elements.Length; i++)
                {
                    Line($"arr[{i}] = {elements[i]};");
                }

                Line("return arr;");
                _indent--;
                Line("}");
                Line();
            }
        }

        private void EmitEntryPoints()
        {
            FunctionSymbol? userMain = FindEntryFunction();

            Line("[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)], EntryPoint = \"Program_Main\")]");
            Line("public static void Program_Main()");
            Line("{");
            _indent++;
            Line("Main();");
            _indent--;
            Line("}");
            Line();
            Line("public static void Main()");
            Line("{");
            _indent++;

            if (_program.GlobalVariables.Any())
            {
                Line("__InitGlobals();");
            }

            if (userMain is not null)
            {
                string entryName = FunctionName(userMain);
                string args = userMain.Parameters.Length == 1
                    ? "ProLangZeroPspRuntime.ArrayNew<string>(0)"
                    : string.Empty;
                Line($"{entryName}({args});");
            }

            _indent--;
            Line("}");
        }

        private void EmitFunctionBody(BoundBlockStatement body, TypeSymbol returnType)
        {
            _currentReturnType = returnType;
            CollectReferencedLabels(body);

            foreach (BoundStatement statement in body.Statements)
            {
                EmitStatement(statement);
            }
        }

        private void EmitFunctions()
        {
            if (_program.GlobalVariables.Any())
            {
                _localNames.Clear();
                Line("private static void __InitGlobals()");
                Line("{");
                _indent++;

                FunctionSymbol? initFunc = _program.Functions.Keys.FirstOrDefault(f => f.Name == SyntheticNames.GlobalsInit);

                if (initFunc is not null && _program.Functions.TryGetValue(initFunc, out BoundBlockStatement? initBody))
                {
                    EmitFunctionBody(initBody, TypeSymbol.Void);
                }
                else
                {
                    _currentReturnType = TypeSymbol.Void;
                    _referencedLabels.Clear();

                    foreach (BoundStatement initStmt in _program.GlobalInitializers)
                    {
                        EmitStatement(initStmt);
                    }
                }

                _indent--;
                Line("}");
                Line();
            }

            foreach (FunctionSymbol externFn in _program.ExternFunctions.OrderBy(f => f.Name, StringComparer.Ordinal))
            {
                _localNames.Clear();
                List<string> parameters = new List<string>(externFn.Parameters.Length);
                foreach (ParameterSymbol param in externFn.Parameters)
                {
                    parameters.Add($"{TypeName(param.Type)} {LocalName(param)}");
                }

                string methodName = FunctionName(externFn);
                AttributeData? pspImport = externFn.GetAttribute("psp_import");
                AttributeData? externAttr = externFn.GetAttribute("extern");

                if (pspImport is not null)
                {
                    string module = pspImport.GetStringArgument("module") ?? "unknown";
                    int nid = pspImport.GetIntArgument("nid") ?? 0;
                    Line($"// @[psp_import(module = \"{module}\", nid = 0x{nid:X8})]");
                    Line($"[System.Runtime.InteropServices.DllImport(\"{module}\", EntryPoint = \"{externFn.Name}\")]");
                    Line($"private static extern {TypeName(externFn.Type)} {methodName}({string.Join(", ", parameters)});");
                }
                else
                {
                    string lib = externAttr?.GetStringArgument("lib", 0) ?? "";
                    string symbol = externAttr?.GetStringArgument("symbol") ?? externFn.Name;
                    Line($"[System.Runtime.InteropServices.DllImport(\"{lib}\", EntryPoint = \"{symbol}\")]");
                    Line($"private static extern {TypeName(externFn.Type)} {methodName}({string.Join(", ", parameters)});");
                }

                Line();
            }

            foreach (var (function, body) in _program.Functions.OrderBy(p => p.Key.Name, StringComparer.Ordinal))
            {
                if (function.Name == SyntheticNames.GlobalsInit || function.Name == SyntheticNames.Main)
                {
                    continue;
                }

                if (function.Declaration is null && function.OriginalGeneric is null && !AttributeMetadataBuilder.IsGeneratedHelper(function))
                {
                    continue;
                }

                _localNames.Clear();

                List<string> parameters = new List<string>(function.Parameters.Length);

                foreach (ParameterSymbol param in function.Parameters)
                {
                    parameters.Add($"{TypeName(param.Type)} {LocalName(param)}");
                }

                string methodName = FunctionName(function);
                if (function.GetAttribute("inline") is { } inlineAttribute)
                {
                    string? mode = inlineAttribute.GetStringArgument("mode", positionalIndex: 0);
                    string implOption = string.Equals(mode, "never", StringComparison.Ordinal)
                        ? "NoInlining"
                        : "AggressiveInlining";
                    Line($"[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.{implOption})]");
                }
                else if (function.HasAttribute("noinline"))
                {
                    Line("[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]");
                }

                Line($"private static {TypeName(function.Type)} {methodName}({string.Join(", ", parameters)})");
                Line("{");
                _indent++;

                EmitFunctionBody(body, function.Type);

                _indent--;
                Line("}");
                Line();
            }
        }

        private void EmitGlobalFields()
        {
            if (_program.GlobalVariables.IsEmpty)
            {
                return;
            }

            foreach (VariableSymbol global in _program.GlobalVariables)
            {
                Line($"private static {TypeName(global.Type)} {_globalNames[global]};");
            }

            Line();
        }

        private void EmitStatement(BoundStatement node)
        {
            switch (node)
            {
                case BoundVariableDeclaration declaration:
                    Line($"{TypeName(declaration.Variable.Type)} {LocalName(declaration.Variable)} = {Coerce(declaration.Initializer, declaration.Variable.Type)};");
                    break;

                case BoundExpressionStatement expression:
                    Line($"{StatementExpression(expression.Expression)};");
                    break;

                case BoundReturnStatement { Expression: null }:
                    Line("return;");
                    break;

                case BoundReturnStatement returnStatement:
                    Line($"return {Coerce(returnStatement.Expression!, _currentReturnType)};");
                    break;

                case BoundLabelStatement label:
                    if (_referencedLabels.Contains(label.BoundLabel))
                    {
                        LineUnindented($"{LabelName(label.BoundLabel)}:;");
                    }

                    break;

                case BoundGotoStatement gotoStatement:
                    Line($"goto {LabelName(gotoStatement.BoundLabel)};");
                    break;

                case BoundConditionalGotoStatement conditionalGoto:
                    string condition = Coerce(conditionalGoto.Condition, TypeSymbol.Bool);
                    Line(conditionalGoto.JumpIfTrue
                        ? $"if ({condition}) goto {LabelName(conditionalGoto.BoundLabel)};"
                        : $"if (!({condition})) goto {LabelName(conditionalGoto.BoundLabel)};");
                    break;

                case BoundAsmStatement:
                    _diagnostics.ReportUnsupportedAsmOnBackend(default, "ZeroPsp");
                    break;

                default:
                    _diagnostics.ReportUnsupportedZeroPspFeature($"Statement kind '{node.Kind}' is not supported on the ZeroPsp target.");
                    break;
            }
        }

        private void EmitStructs(List<StructSymbol> structTypes)
        {
            foreach (StructSymbol structType in structTypes)
            {
                if (!structType.IsReferenceType && structType.HasAttribute("packed"))
                {
                    Line("[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Pack = 1)]");
                }

                string kind = structType.IsReferenceType ? "sealed unsafe class" : "unsafe struct";
                Line($"internal {kind} {StructName(structType)}");
                Line("{");
                _indent++;

                foreach (StructField field in structType.Fields)
                {
                    Line($"public {TypeName(field.Type)} {Identifier(field.Name)};");
                }

                _indent--;
                Line("}");
                Line();
            }
        }

        private string Expression(BoundExpression node) =>
            node switch
            {
                BoundLiteralExpression literal => Literal(literal),
                BoundNullExpression => "null",
                BoundVariableExpression variable => VariableName(variable.Variable),
                BoundAssignmentExpression assignment =>
                    $"({VariableName(assignment.Variable)} = {Coerce(assignment.Expression, assignment.Variable.Type)})",
                BoundUnaryExpression unary => UnaryExpression(unary),
                BoundBinaryExpression binary => BinaryExpression(binary),
                BoundCallExpression call => CallExpression(call),
                BoundConversionExpression conversion => Conversion(conversion),
                BoundCastExpression cast => Cast(cast),
                BoundArrayExpression array => ArrayExpression(array),
                BoundArrayNewExpression arrayNew =>
                    $"ProLangZeroPspRuntime.ArrayNew<{TypeName(arrayNew.ElementType)}>({Coerce(arrayNew.SizeExpression, TypeSymbol.Int)})",
                BoundSliceAllocExpression sliceAlloc =>
                    $"PrlSlice<{TypeName(sliceAlloc.ElementType)}>.FromArray(ProLangZeroPspRuntime.ArrayNew<{TypeName(sliceAlloc.ElementType)}>({Coerce(sliceAlloc.SizeExpression, TypeSymbol.Int)}))",
                BoundArrayRepeatExpression repeat =>
                    $"ProLangZeroPspRuntime.Repeat<{TypeName(repeat.FixedType.ElementType)}>({Coerce(repeat.Value, repeat.FixedType.ElementType)}, {repeat.Count})",
                BoundLengthExpression length =>
                    length.Target.Type is SliceTypeSymbol sliceLen
                        ? $"PrlSlice<{TypeName(sliceLen.ElementType)}>.GetLength({Expression(length.Target)})"
                        : $"ProLangZeroPspRuntime.ArrayLength({Expression(length.Target)})",
                BoundHashExpression hash => HashExpression(hash),
                BoundSliceExpression slice => SliceExpression(slice),
                BoundIndexExpression index =>
                    index.Expression.Type is SliceTypeSymbol sliceIdx
                        ? $"PrlSlice<{TypeName(sliceIdx.ElementType)}>.Get({Expression(index.Expression)}, {Coerce(index.Index, TypeSymbol.Int)})"
                        : $"{Receiver(index.Expression)}[{Coerce(index.Index, TypeSymbol.Int)}]",
                BoundIndexAssignmentExpression indexAssignment =>
                    indexAssignment.LHS.Type is SliceTypeSymbol sliceSet
                        ? $"PrlSlice<{TypeName(sliceSet.ElementType)}>.Set({Expression(indexAssignment.LHS)}, {Coerce(indexAssignment.Index, TypeSymbol.Int)}, {Coerce(indexAssignment.RHS, sliceSet.ElementType)})"
                        : $"({Receiver(indexAssignment.LHS)}[{Coerce(indexAssignment.Index, TypeSymbol.Int)}] = {Coerce(indexAssignment.RHS, ElementTypeOf(indexAssignment.LHS.Type))})",
                BoundFieldAccessExpression field =>
                    $"{Receiver(field.Expression)}.{Identifier(field.FieldName)}",
                BoundFieldAssignmentExpression fieldAssignment =>
                    $"({Receiver(fieldAssignment.Expression)}.{Identifier(fieldAssignment.FieldName)} = {Coerce(fieldAssignment.Value, fieldAssignment.Field.Type)})",
                BoundStructCreationExpression structCreation => StructCreation(structCreation),
                BoundEnumMemberExpression enumMember =>
                    $"{enumMember.Member.Value} /* {enumMember.EnumType.Name}.{enumMember.Member.Name} */",
                BoundFunctionReference functionReference => $"&{FunctionName(functionReference.Function)}",
                BoundIndirectCallExpression indirectCall => IndirectCall(indirectCall),
                BoundAddressOfExpression addrOf => $"(&({Expression(addrOf.Operand)}))",
                BoundDereferenceExpression deref => $"(*({Expression(deref.Operand)}))",
                BoundDereferenceAssignmentExpression derefAssign =>
                    $"((*({Expression(derefAssign.Pointer)})) = {Coerce(derefAssign.Value, derefAssign.PointerType.ElementType)})",
                BoundPointerArithmeticExpression ptrArith =>
                    $"({Expression(ptrArith.Pointer)} {(ptrArith.IsSubtract ? "-" : "+")} {Coerce(ptrArith.Offset, TypeSymbol.Int)})",
                BoundAllegrexIntrinsicExpression allegrex => AllegrexExpression(allegrex),
                _ => Unsupported(node),
            };

        private string AllegrexExpression(BoundAllegrexIntrinsicExpression node)
        {
            string method = node.IntrinsicName switch
            {
                "allegrex_bitrev" => "AllegrexBitRev",
                "allegrex_clo" => "AllegrexClo",
                "allegrex_clz" => "AllegrexClz",
                "allegrex_ext" => "AllegrexExt",
                "allegrex_ins" => "AllegrexIns",
                "allegrex_madd" => "AllegrexMadd",
                "allegrex_max" => "AllegrexMax",
                "allegrex_min" => "AllegrexMin",
                "allegrex_msub" => "AllegrexMsub",
                "allegrex_rotr" => "AllegrexRotr",
                "allegrex_seb" => "AllegrexSeb",
                "allegrex_seh" => "AllegrexSeh",
                "allegrex_wsbh" => "AllegrexWsbh",
                "allegrex_wsbw" => "AllegrexWsbw",
                _ => "AllegrexExt",
            };

            string args = string.Join(", ", node.Arguments.Select(Expression));

            return $"ProLangZeroPspRuntime.{method}({args})";
        }

        private string HashExpression(BoundHashExpression node)
        {
            string method = node.ValueType switch
            {
                _ when node.ValueType == TypeSymbol.String => "HashString",
                _ when node.ValueType == TypeSymbol.Bool => "HashBool",
                _ when node.ValueType == TypeSymbol.Char => "HashChar",
                _ when node.ValueType == TypeSymbol.UInt32 => "HashUInt",
                _ when node.ValueType == TypeSymbol.Int64 => "HashLong",
                _ when node.ValueType == TypeSymbol.UInt64 => "HashULong",
                _ when node.ValueType == TypeSymbol.Float32 => "HashFloat32",
                _ when node.ValueType == TypeSymbol.Float64 || node.ValueType == TypeSymbol.Float => "HashFloat64",
                _ => "HashInt",
            };

            return $"ProLangZeroPspRuntime.{method}({Expression(node.Operand)})";
        }

        private string SliceExpression(BoundSliceExpression node)
        {
            string elem = TypeName(node.SliceType.ElementType);
            string target = Expression(node.Target);

            if (node.Target.Type is SliceTypeSymbol)
            {
                if (node.Start is null && node.End is null)
                {
                    return target;
                }

                if (node.Start is not null && node.End is not null)
                {
                    return $"PrlSlice<{elem}>.SubSlice({target}, {Coerce(node.Start, TypeSymbol.Int)}, {Coerce(node.End, TypeSymbol.Int)})";
                }

                if (node.Start is not null)
                {
                    return $"PrlSlice<{elem}>.SubSliceFrom({target}, {Coerce(node.Start, TypeSymbol.Int)})";
                }

                return $"PrlSlice<{elem}>.SubSliceTo({target}, {Coerce(node.End!, TypeSymbol.Int)})";
            }

            if (node.Start is null && node.End is null)
            {
                return $"PrlSlice<{elem}>.FromArray({target})";
            }

            if (node.Start is not null && node.End is not null)
            {
                return $"PrlSlice<{elem}>.FromArrayRange({target}, {Coerce(node.Start, TypeSymbol.Int)}, {Coerce(node.End, TypeSymbol.Int)})";
            }

            if (node.Start is not null)
            {
                return $"PrlSlice<{elem}>.FromArrayFrom({target}, {Coerce(node.Start, TypeSymbol.Int)})";
            }

            return $"PrlSlice<{elem}>.FromArrayTo({target}, {Coerce(node.End!, TypeSymbol.Int)})";
        }

        private FunctionSymbol? FindEntryFunction()
        {
            FunctionSymbol? userMain = _program.Functions.Keys.FirstOrDefault(f => f.Name == SyntheticNames.UserMain);

            if (userMain is not null)
            {
                return userMain;
            }

            if (_program.MainFunction is not null
                && _program.MainFunction.Name != SyntheticNames.Main
                && _program.Functions.ContainsKey(_program.MainFunction))
            {
                return _program.MainFunction;
            }

            return _program.Functions.Keys.FirstOrDefault(f => f.Name == "main");
        }

        private string FunctionName(FunctionSymbol function)
        {
            if (_functionNames.TryGetValue(function, out string? mapped))
            {
                return mapped;
            }

            return Identifier(function.Name);
        }

        private static string Identifier(string name)
        {
            StringBuilder builder = new StringBuilder(name.Length);

            foreach (char c in name)
            {
                builder.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '_');
            }

            string sanitized = builder.ToString();

            if (sanitized.Length == 0 || char.IsDigit(sanitized[0]))
            {
                sanitized = "_" + sanitized;
            }

            return CSharpKeywords.Contains(sanitized) ? "@" + sanitized : sanitized;
        }

        private string IndirectCall(BoundIndirectCallExpression node)
        {
            List<string> args = new List<string>(node.Arguments.Length);

            for (int i = 0; i < node.Arguments.Length; i++)
            {
                TypeSymbol paramType = i < node.FunctionType.ParameterTypes.Length
                    ? node.FunctionType.ParameterTypes[i]
                    : node.Arguments[i].Type;
                args.Add(Coerce(node.Arguments[i], paramType));
            }

            return $"{Receiver(node.Target)}({string.Join(", ", args)})";
        }

        private static bool IsCompileTimeConstant(BoundExpression expression) =>
            expression switch
            {
                BoundLiteralExpression => true,
                BoundEnumMemberExpression => true,
                BoundNullExpression => true,
                BoundConversionExpression cvt => IsCompileTimeConstant(cvt.Expression),
                BoundUnaryExpression unary => IsCompileTimeConstant(unary.Operand),
                BoundBinaryExpression binary => IsCompileTimeConstant(binary.Left) && IsCompileTimeConstant(binary.Right),
                _ => false,
            };

        private static bool IsNarrowerThanInt(string csharpTypeName) =>
            csharpTypeName is "sbyte" or "byte" or "short" or "ushort" or "char";

        private static bool IsNumericName(string csharpTypeName) =>
            csharpTypeName is "int" or "uint" or "sbyte" or "byte" or "short"
                or "ushort" or "long" or "ulong" or "float" or "double" or "char";

        private static bool IsValueTypeName(string csharpTypeName) =>
            csharpTypeName is "bool" or "char" or "decimal"
            || IsNumericName(csharpTypeName)
            || (csharpTypeName is not ("object" or "string")
                && !csharpTypeName.Contains('[')
                && !csharpTypeName.Contains('<')
                && !csharpTypeName.StartsWith("delegate*", StringComparison.Ordinal));

        private static string LabelName(BoundLabel label) => "__prl_" + Identifier(label.Name);

        private void Line(string text = "")
        {
            if (text.Length > 0)
            {
                _sb.Append(' ', _indent * 4);
            }

            _sb.AppendLine(text);
        }

        private void LineUnindented(string text)
        {
            _sb.Append(' ', Math.Max(0, _indent - 1) * 4);
            _sb.AppendLine(text);
        }

        private string Literal(BoundLiteralExpression node) =>
            node.Value switch
            {
                null => "null",
                bool b => b ? "true" : "false",
                string s => QuoteString(s),
                char c => QuoteChar(c),
                float f when float.IsNaN(f) => "float.NaN",
                float f when float.IsPositiveInfinity(f) => "float.PositiveInfinity",
                float f when float.IsNegativeInfinity(f) => "float.NegativeInfinity",
                float f => f.ToString("R", CultureInfo.InvariantCulture) + "f",
                double d when double.IsNaN(d) => "double.NaN",
                double d when double.IsPositiveInfinity(d) => "double.PositiveInfinity",
                double d when double.IsNegativeInfinity(d) => "double.NegativeInfinity",
                double d => d.ToString("R", CultureInfo.InvariantCulture),
                long l => l.ToString(CultureInfo.InvariantCulture) + "L",
                ulong ul => ul.ToString(CultureInfo.InvariantCulture) + "UL",
                uint ui => ui.ToString(CultureInfo.InvariantCulture) + "u",
                byte by => $"((byte){by.ToString(CultureInfo.InvariantCulture)})",
                sbyte sb => $"((sbyte){sb.ToString(CultureInfo.InvariantCulture)})",
                short sh => $"((short){sh.ToString(CultureInfo.InvariantCulture)})",
                ushort us => $"((ushort){us.ToString(CultureInfo.InvariantCulture)})",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                var other => other.ToString() ?? "default",
            };

        private string LocalName(VariableSymbol variable)
        {
            if (_globalNames.TryGetValue(variable, out string? globalName))
            {
                return globalName;
            }

            if (_localNames.TryGetValue(variable, out string? existing))
            {
                return existing;
            }

            string baseName = Identifier(variable.Name);
            string name = baseName;
            int suffix = 2;

            while (_localNames.ContainsValue(name))
            {
                name = $"{baseName}__{suffix++}";
            }

            _localNames[variable] = name;

            return name;
        }

        private static string QuoteChar(char value) =>
            value switch
            {
                '\'' => "'\\''",
                '\\' => "'\\\\'",
                '\n' => "'\\n'",
                '\r' => "'\\r'",
                '\t' => "'\\t'",
                '\0' => "'\\0'",
                _ when char.IsControl(value) => $"'\\u{((int)value).ToString("x4", CultureInfo.InvariantCulture)}'",
                _ => $"'{value}'",
            };

        private static string QuoteString(string value)
        {
            StringBuilder builder = new StringBuilder(value.Length + 2);
            builder.Append('"');

            foreach (char c in value)
            {
                switch (c)
                {
                    case '"':
                        builder.Append("\\\"");
                        break;
                    case '\\':
                        builder.Append(@"\\");
                        break;
                    case '\n':
                        builder.Append("\\n");
                        break;
                    case '\r':
                        builder.Append("\\r");
                        break;
                    case '\t':
                        builder.Append("\\t");
                        break;
                    case '\0':
                        builder.Append("\\0");
                        break;
                    default:
                        if (char.IsControl(c))
                        {
                            builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            builder.Append(c);
                        }

                        break;
                }
            }

            builder.Append('"');

            return builder.ToString();
        }

        private string Receiver(BoundExpression node)
        {
            node = UnwrapAny(node);
            string rendered = Expression(node);

            return rendered.All(c => char.IsLetterOrDigit(c) || c is '_' or '.' or '[' or ']' or '@')
                ? rendered
                : $"({rendered})";
        }

        private void ReportOnce(string message, HashSet<string> reported)
        {
            if (reported.Add(message))
            {
                _diagnostics.ReportUnsupportedZeroPspFeature(message);
            }
        }

        private string StatementExpression(BoundExpression node)
        {
            string rendered = Expression(node);

            bool isAssignment = node
                is BoundAssignmentExpression
                or BoundFieldAssignmentExpression
                or BoundIndexAssignmentExpression;

            return isAssignment && rendered.StartsWith('(') && rendered.EndsWith(')')
                ? rendered[1..^1]
                : rendered;
        }

        private string StringCoerce(BoundExpression expression)
        {
            expression = UnwrapAny(expression);

            return expression.Type == TypeSymbol.String
                ? Expression(expression)
                : ConcatOperand(expression);
        }

        private string StringOrNullOperand(BoundExpression expression)
        {
            if (expression is BoundNullExpression)
            {
                return "null";
            }

            return StringCoerce(expression);
        }

        private string StructCreation(BoundStructCreationExpression node)
        {
            List<string> assignments = new List<string>(node.FieldValues.Length);

            for (int i = 0; i < node.StructType.Fields.Length && i < node.FieldValues.Length; i++)
            {
                StructField field = node.StructType.Fields[i];
                assignments.Add($"{Identifier(field.Name)} = {Coerce(node.FieldValues[i], field.Type)}");
            }

            return $"new {StructName(node.StructType)} {{ {string.Join(", ", assignments)} }}";
        }

        private string StructName(StructSymbol structType)
        {
            if (_structNames.TryGetValue(structType, out string? mapped))
            {
                return mapped;
            }

            return Identifier(structType.Name);
        }

        private string TypeName(TypeSymbol type)
        {
            if (type is StructSymbol structType)
            {
                return StructName(structType);
            }

            if (type is EnumSymbol)
            {
                return "int";
            }

            if (type is FunctionTypeSymbol functionType)
            {
                IEnumerable<string> parts = functionType.ParameterTypes
                    .Select(TypeName)
                    .Append(TypeName(functionType.ReturnType));

                return $"delegate*<{string.Join(", ", parts)}>";
            }

            if (type is FixedArrayTypeSymbol fixedArray)
            {
                return $"{TypeName(fixedArray.ElementType)}[]";
            }

            if (type is SliceTypeSymbol slice)
            {
                return $"PrlSlice<{TypeName(slice.ElementType)}>";
            }

            if (type is PointerTypeSymbol pointer)
            {
                return $"{TypeName(pointer.ElementType)}*";
            }

            if (type.TypeArguments.Length > 0)
            {
                return type.Name switch
                {
                    "array" => $"{TypeName(type.TypeArguments[0])}[]",
                    _ => "object",
                };
            }

            return type.Name switch
            {
                "any" => "object",
                "bool" => "bool",
                "int" => "int",
                "int8" => "sbyte",
                "uint8" => "byte",
                "int16" => "short",
                "uint16" => "ushort",
                "int32" => "int",
                "uint32" => "uint",
                "char" => "char",
                "int64" => "long",
                "uint64" => "ulong",
                "float32" => "float",
                "float64" or "float" => "double",
                "string" => "string",
                "void" => "void",
                "array" => "object[]",
                _ => "object",
            };
        }

        private string UnaryExpression(BoundUnaryExpression node)
        {
            string operand = Expression(node.Operand);

            string? rendered = node.Op.Kind switch
            {
                BoundUnaryOperatorKind.Identity => $"(+{operand})",
                BoundUnaryOperatorKind.Negation => $"(-{operand})",
                BoundUnaryOperatorKind.LogicalNegation => $"(!{operand})",
                BoundUnaryOperatorKind.OnesComplement => $"(~{operand})",
                _ => null,
            };

            if (rendered is null)
            {
                return Unsupported(node);
            }

            if (node.Op.Kind != BoundUnaryOperatorKind.LogicalNegation)
            {
                string resultType = TypeName(node.Type);

                if (IsNarrowerThanInt(resultType))
                {
                    return $"(({resultType}){rendered})";
                }
            }

            return rendered;
        }

        private string Unsupported(BoundExpression node)
        {
            _diagnostics.ReportUnsupportedZeroPspFeature($"Expression kind '{node.Kind}' is not supported on the ZeroPsp target.");

            return $"default /* unsupported: {node.Kind} */";
        }

        private static BoundExpression UnwrapAny(BoundExpression expr)
        {
            while (expr is BoundConversionExpression conversion
                && conversion.Type == TypeSymbol.Any
                && conversion.Expression.Type != TypeSymbol.Any)
            {
                expr = conversion.Expression;
            }

            return expr;
        }

        private void ValidateExpression(BoundExpression? expression, HashSet<string> reported)
        {
            if (expression is null)
            {
                return;
            }

            ValidateType(expression.Type, reported);

            switch (expression)
            {
                case BoundUnaryExpression unary:
                    ValidateExpression(unary.Operand, reported);
                    break;
                case BoundBinaryExpression binary:
                    ValidateExpression(binary.Left, reported);
                    ValidateExpression(binary.Right, reported);
                    break;
                case BoundAssignmentExpression assignment:
                    ValidateType(assignment.Variable.Type, reported);
                    ValidateExpression(assignment.Expression, reported);
                    break;
                case BoundCallExpression call:
                    if (call.Function is DotNetFunctionSymbol)
                    {
                        ReportOnce($".NET interop method '{call.Function.Name}' is not supported on the ZeroPsp target.", reported);
                    }
                    else if (UnsupportedBuiltins.Contains(call.Function))
                    {
                        ReportOnce($"Built-in function '{call.Function.Name}' is not supported on the ZeroPsp target.", reported);
                    }

                    foreach (BoundExpression arg in call.Arguments)
                    {
                        ValidateExpression(arg, reported);
                    }

                    break;
                case BoundConversionExpression conversion:
                    ValidateExpression(conversion.Expression, reported);
                    break;
                case BoundCastExpression cast:
                    ValidateType(cast.TargetType, reported);
                    ValidateExpression(cast.Expression, reported);
                    break;
                case BoundArrayExpression array:
                    foreach (BoundExpression element in array.Elements)
                    {
                        ValidateExpression(element, reported);
                    }

                    break;
                case BoundArrayNewExpression arrayNew:
                    ValidateType(arrayNew.ElementType, reported);
                    ValidateExpression(arrayNew.SizeExpression, reported);
                    break;
                case BoundSliceAllocExpression sliceAlloc:
                    ValidateType(sliceAlloc.ElementType, reported);
                    ValidateExpression(sliceAlloc.SizeExpression, reported);
                    break;
                case BoundArrayRepeatExpression repeat:
                    ValidateType(repeat.FixedType.ElementType, reported);
                    ValidateExpression(repeat.Value, reported);
                    break;
                case BoundSliceExpression slice:
                    ValidateType(slice.SliceType.ElementType, reported);
                    ValidateExpression(slice.Target, reported);
                    if (slice.Start is not null)
                    {
                        ValidateExpression(slice.Start, reported);
                    }
                    if (slice.End is not null)
                    {
                        ValidateExpression(slice.End, reported);
                    }
                    break;
                case BoundLengthExpression length:
                    ValidateExpression(length.Target, reported);
                    break;
                case BoundHashExpression hash:
                    ValidateExpression(hash.Operand, reported);
                    break;
                case BoundAddressOfExpression addrOf:
                    ValidateType(addrOf.PointerType.ElementType, reported);
                    ValidateExpression(addrOf.Operand, reported);
                    break;
                case BoundDereferenceExpression deref:
                    ValidateType(deref.PointerType.ElementType, reported);
                    ValidateExpression(deref.Operand, reported);
                    break;
                case BoundDereferenceAssignmentExpression derefAssign:
                    ValidateType(derefAssign.PointerType.ElementType, reported);
                    ValidateExpression(derefAssign.Pointer, reported);
                    ValidateExpression(derefAssign.Value, reported);
                    break;
                case BoundPointerArithmeticExpression ptrArith:
                    ValidateType(ptrArith.PointerType.ElementType, reported);
                    ValidateExpression(ptrArith.Pointer, reported);
                    ValidateExpression(ptrArith.Offset, reported);
                    break;
                case BoundAllegrexIntrinsicExpression allegrex:
                    foreach (BoundExpression arg in allegrex.Arguments)
                    {
                        ValidateExpression(arg, reported);
                    }
                    break;
                case BoundMapExpression:
                    ReportOnce("The 'map<K, V>' type is not supported on the ZeroPsp target.", reported);
                    break;
                case BoundIndexExpression index:
                    ValidateExpression(index.Expression, reported);
                    ValidateExpression(index.Index, reported);
                    break;
                case BoundIndexAssignmentExpression indexAssign:
                    ValidateExpression(indexAssign.LHS, reported);
                    ValidateExpression(indexAssign.Index, reported);
                    ValidateExpression(indexAssign.RHS, reported);
                    break;
                case BoundFieldAccessExpression fieldAccess:
                    ValidateExpression(fieldAccess.Expression, reported);
                    break;
                case BoundFieldAssignmentExpression fieldAssign:
                    ValidateExpression(fieldAssign.Expression, reported);
                    ValidateExpression(fieldAssign.Value, reported);
                    break;
                case BoundStructCreationExpression structCreation:
                    ValidateType(structCreation.StructType, reported);

                    foreach (BoundExpression fieldValue in structCreation.FieldValues)
                    {
                        ValidateExpression(fieldValue, reported);
                    }

                    break;
                case BoundIndirectCallExpression indirectCall:
                    ValidateType(indirectCall.FunctionType, reported);
                    ValidateExpression(indirectCall.Target, reported);

                    foreach (BoundExpression arg in indirectCall.Arguments)
                    {
                        ValidateExpression(arg, reported);
                    }

                    break;
            }
        }

        private void ValidateProgram()
        {
            HashSet<string> reported = new HashSet<string>(StringComparer.Ordinal);

            foreach (StructSymbol structType in _program.StructTypes)
            {
                if (structType.IsGeneric)
                {
                    _diagnostics.ReportGenericStructNotSupportedByBackend(structType.Name, "ZeroPsp");
                    continue;
                }

                foreach (StructField field in structType.Fields)
                {
                    ValidateType(field.Type, reported);
                }
            }

            foreach (VariableSymbol global in _program.GlobalVariables)
            {
                ValidateType(global.Type, reported);
            }

            foreach (var (function, body) in _program.Functions)
            {
                if (function.Name == SyntheticNames.Main)
                {
                    continue;
                }

                ValidateType(function.Type, reported);

                foreach (ParameterSymbol param in function.Parameters)
                {
                    ValidateType(param.Type, reported);
                }

                foreach (BoundStatement statement in body.Statements)
                {
                    ValidateStatement(statement, reported);
                }
            }
        }

        private void ValidateStatement(BoundStatement statement, HashSet<string> reported)
        {
            switch (statement)
            {
                case BoundVariableDeclaration declaration:
                    ValidateType(declaration.Variable.Type, reported);
                    ValidateExpression(declaration.Initializer, reported);
                    break;
                case BoundExpressionStatement exprStmt:
                    ValidateExpression(exprStmt.Expression, reported);
                    break;
                case BoundReturnStatement ret:
                    ValidateExpression(ret.Expression, reported);
                    break;
                case BoundConditionalGotoStatement condGoto:
                    ValidateExpression(condGoto.Condition, reported);
                    break;
            }
        }

        private void ValidateType(TypeSymbol type, HashSet<string> reported)
        {
            if (type is DotNetTypeSymbol)
            {
                ReportOnce($".NET interop type '{type.Name}' is not supported on the ZeroPsp target.", reported);

                return;
            }

            if (type.Name == "map")
            {
                ReportOnce("The 'map<K, V>' type is not supported on the ZeroPsp target.", reported);

                return;
            }

            foreach (TypeSymbol arg in type.TypeArguments)
            {
                ValidateType(arg, reported);
            }

            if (type is FunctionTypeSymbol fnType)
            {
                ValidateType(fnType.ReturnType, reported);

                foreach (TypeSymbol paramType in fnType.ParameterTypes)
                {
                    ValidateType(paramType, reported);
                }
            }
        }

        private string VariableName(VariableSymbol variable)
        {
            return _globalNames.TryGetValue(variable, out string? globalName)
                ? globalName
                : LocalName(variable);
        }

        #endregion
    }
}
