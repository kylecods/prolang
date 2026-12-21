using System.Collections.Immutable;

using ProLang.Symbols;
using ProLang.Syntax;

namespace ProLang.Intermediate
{
    /// <summary>
    /// Collects, evaluates, and synthesizes reflection-free lookup helpers for custom and built-in
    /// <c>@[...]</c> attribute metadata across a bound ProLang compilation.
    /// </summary>
    /// <remarks>
    /// Constant arguments to <c>has_attr</c>, <c>attr_count</c>, <c>attr_get</c>, <c>attr_get_string</c>,
    /// <c>attr_get_int</c>, and <c>attr_get_bool</c> fold directly into literal expressions. Dynamic runtime
    /// queries call compiler-generated static ProLang functions built purely from structured <c>if</c> statements
    /// and ordinal string comparisons — zero <c>System.Reflection</c> and 100% Native AOT compatible.
    /// </remarks>
    internal static class AttributeMetadataBuilder
    {

        #region Fields

        internal const string HelperPrefix = "__prl_attr_";

        internal const string HelperHasName = "__prl_attr_has";

        internal const string HelperCountName = "__prl_attr_count";

        internal const string HelperGetStringName = "__prl_attr_get_str";

        internal const string HelperGetIntName = "__prl_attr_get_int";

        internal const string HelperGetBoolName = "__prl_attr_get_bool";

        #endregion

        #region Internal Methods

        /// <summary>
        /// Collects all bound attribute records from declarations and members in deterministic declaration order.
        /// </summary>
        /// <param name="enumTypes">Declared enums (and their members).</param>
        /// <param name="structTypes">Declared structs and classes (and their fields).</param>
        /// <param name="functions">Declared functions and imp methods (including <c>main</c> / <c>__UserMain</c>).</param>
        /// <param name="globalVariables">Declared file-scope globals.</param>
        /// <param name="attributeTypes">Declared custom attribute schemas.</param>
        internal static ImmutableArray<AttributeMetadataRecord> Collect(
            ImmutableArray<EnumSymbol> enumTypes,
            ImmutableArray<StructSymbol> structTypes,
            ImmutableArray<FunctionSymbol> functions,
            ImmutableArray<VariableSymbol> globalVariables,
            ImmutableArray<AttributeSymbol> attributeTypes)
        {
            ImmutableArray<AttributeMetadataRecord>.Builder builder = ImmutableArray.CreateBuilder<AttributeMetadataRecord>();

            if (!attributeTypes.IsDefaultOrEmpty)
            {
                foreach (AttributeSymbol attrSymbol in attributeTypes)
                {
                    AddSymbolAttributes(builder, attrSymbol.Name, attrSymbol.Attributes);
                }
            }

            if (!enumTypes.IsDefaultOrEmpty)
            {
                foreach (EnumSymbol enumSymbol in enumTypes)
                {
                    AddSymbolAttributes(builder, enumSymbol.Name, enumSymbol.Attributes);
                    foreach (EnumMember member in enumSymbol.Members)
                    {
                        AddSymbolAttributes(builder, $"{enumSymbol.Name}.{member.Name}", member.Attributes);
                    }
                }
            }

            if (!structTypes.IsDefaultOrEmpty)
            {
                foreach (StructSymbol structSymbol in structTypes)
                {
                    AddSymbolAttributes(builder, structSymbol.Name, structSymbol.Attributes);
                    foreach (StructField field in structSymbol.Fields)
                    {
                        AddSymbolAttributes(builder, $"{structSymbol.Name}.{field.Name}", field.Attributes);
                    }
                }
            }

            if (!functions.IsDefaultOrEmpty)
            {
                foreach (FunctionSymbol function in functions)
                {
                    if (string.Equals(function.Name, SyntheticNames.Main, StringComparison.Ordinal)
                        || string.Equals(function.Name, SyntheticNames.GlobalsInit, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    string key = string.Equals(function.Name, SyntheticNames.UserMain, StringComparison.Ordinal)
                        ? "main"
                        : function.Name;
                    AddSymbolAttributes(builder, key, function.Attributes);
                }
            }

            if (!globalVariables.IsDefaultOrEmpty)
            {
                foreach (VariableSymbol globalVar in globalVariables)
                {
                    AddSymbolAttributes(builder, globalVar.Name, globalVar.Attributes);
                }
            }

            return builder.ToImmutable();
        }

        /// <summary>
        /// Creates the canonical <see cref="FunctionSymbol"/> for a reflection-free runtime lookup helper.
        /// </summary>
        /// <param name="helperName">One of the <c>Helper*Name</c> constants.</param>
        internal static FunctionSymbol CreateHelperSymbol(string helperName)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(helperName);

            return helperName switch
            {
                HelperHasName => new FunctionSymbol(
                    HelperHasName,
                    ImmutableArray.Create(
                        new ParameterSymbol("target", TypeSymbol.String, 0),
                        new ParameterSymbol("attr", TypeSymbol.String, 1)),
                    TypeSymbol.Bool,
                    null),

                HelperCountName => new FunctionSymbol(
                    HelperCountName,
                    ImmutableArray.Create(
                        new ParameterSymbol("target", TypeSymbol.String, 0),
                        new ParameterSymbol("attr", TypeSymbol.String, 1)),
                    TypeSymbol.Int,
                    null),

                HelperGetStringName => new FunctionSymbol(
                    HelperGetStringName,
                    ImmutableArray.Create(
                        new ParameterSymbol("target", TypeSymbol.String, 0),
                        new ParameterSymbol("attr", TypeSymbol.String, 1),
                        new ParameterSymbol("field", TypeSymbol.String, 2),
                        new ParameterSymbol("index", TypeSymbol.Int, 3)),
                    TypeSymbol.String,
                    null),

                HelperGetIntName => new FunctionSymbol(
                    HelperGetIntName,
                    ImmutableArray.Create(
                        new ParameterSymbol("target", TypeSymbol.String, 0),
                        new ParameterSymbol("attr", TypeSymbol.String, 1),
                        new ParameterSymbol("field", TypeSymbol.String, 2),
                        new ParameterSymbol("index", TypeSymbol.Int, 3)),
                    TypeSymbol.Int,
                    null),

                HelperGetBoolName => new FunctionSymbol(
                    HelperGetBoolName,
                    ImmutableArray.Create(
                        new ParameterSymbol("target", TypeSymbol.String, 0),
                        new ParameterSymbol("attr", TypeSymbol.String, 1),
                        new ParameterSymbol("field", TypeSymbol.String, 2),
                        new ParameterSymbol("index", TypeSymbol.Int, 3)),
                    TypeSymbol.Bool,
                    null),

                _ => throw new ArgumentOutOfRangeException(nameof(helperName), helperName, "Unknown attribute helper."),
            };
        }

        /// <summary>
        /// Counts how many attributes named <paramref name="attrName"/> are attached to <paramref name="target"/>.
        /// </summary>
        /// <param name="records">The flattened metadata table.</param>
        /// <param name="target">The target identifier (supports <c>"Type->method"</c> or <c>"Type__method"</c>).</param>
        /// <param name="attrName">The attribute name.</param>
        internal static int EvaluateCount(
            ImmutableArray<AttributeMetadataRecord> records,
            string target,
            string attrName)
        {
            string normalizedTarget = NormalizeTargetKey(target);
            int count = 0;

            foreach (AttributeMetadataRecord record in records)
            {
                if (string.Equals(record.TargetKey, normalizedTarget, StringComparison.Ordinal)
                    && string.Equals(record.Attribute.Name, attrName, StringComparison.Ordinal))
                {
                    count++;
                }
            }

            return count;
        }

        /// <summary>
        /// Evaluates a boolean field lookup on <paramref name="target"/>'s <paramref name="index"/>-th
        /// <paramref name="attrName"/> attribute, returning <see langword="false"/> if absent.
        /// </summary>
        /// <param name="records">The flattened metadata table.</param>
        /// <param name="target">The target identifier.</param>
        /// <param name="attrName">The attribute name.</param>
        /// <param name="fieldName">The declared parameter name (or positional index string such as <c>"0"</c>).</param>
        /// <param name="index">The zero-based occurrence index.</param>
        internal static bool EvaluateGetBool(
            ImmutableArray<AttributeMetadataRecord> records,
            string target,
            string attrName,
            string fieldName,
            int index)
        {
            object? value = FindFieldValue(records, target, attrName, fieldName, index);

            return ConvertToBool(value);
        }

        /// <summary>
        /// Evaluates an integer field lookup on <paramref name="target"/>'s <paramref name="index"/>-th
        /// <paramref name="attrName"/> attribute, returning <c>0</c> if absent.
        /// </summary>
        /// <param name="records">The flattened metadata table.</param>
        /// <param name="target">The target identifier.</param>
        /// <param name="attrName">The attribute name.</param>
        /// <param name="fieldName">The declared parameter name (or positional index string such as <c>"0"</c>).</param>
        /// <param name="index">The zero-based occurrence index.</param>
        internal static int EvaluateGetInt(
            ImmutableArray<AttributeMetadataRecord> records,
            string target,
            string attrName,
            string fieldName,
            int index)
        {
            object? value = FindFieldValue(records, target, attrName, fieldName, index);

            return ConvertToInt(value);
        }

        /// <summary>
        /// Evaluates a string field lookup on <paramref name="target"/>'s <paramref name="index"/>-th
        /// <paramref name="attrName"/> attribute, returning <see cref="string.Empty"/> if absent.
        /// </summary>
        /// <param name="records">The flattened metadata table.</param>
        /// <param name="target">The target identifier.</param>
        /// <param name="attrName">The attribute name.</param>
        /// <param name="fieldName">The declared parameter name (or positional index string such as <c>"0"</c>).</param>
        /// <param name="index">The zero-based occurrence index.</param>
        internal static string EvaluateGetString(
            ImmutableArray<AttributeMetadataRecord> records,
            string target,
            string attrName,
            string fieldName,
            int index)
        {
            object? value = FindFieldValue(records, target, attrName, fieldName, index);

            return value is null ? string.Empty : AttributeData.FormatConstantAsString(value);
        }

        /// <summary>
        /// Returns <see langword="true"/> if <paramref name="target"/> carries at least one <paramref name="attrName"/> attribute.
        /// </summary>
        /// <param name="records">The flattened metadata table.</param>
        /// <param name="target">The target identifier.</param>
        /// <param name="attrName">The attribute name.</param>
        internal static bool EvaluateHas(
            ImmutableArray<AttributeMetadataRecord> records,
            string target,
            string attrName)
        {
            return EvaluateCount(records, target, attrName) > 0;
        }

        /// <summary>
        /// Reports whether <paramref name="function"/> is a compiler-synthesized attribute metadata lookup helper.
        /// </summary>
        /// <param name="function">The function symbol to test.</param>
        internal static bool IsGeneratedHelper(FunctionSymbol function)
        {
            ArgumentNullException.ThrowIfNull(function);

            return function.Name.StartsWith(HelperPrefix, StringComparison.Ordinal);
        }

        /// <summary>
        /// Normalizes <c>"Type->method"</c> target keys to the canonical <c>"Type__method"</c> form.
        /// </summary>
        /// <param name="target">The target key string.</param>
        internal static string NormalizeTargetKey(string target)
        {
            if (string.IsNullOrEmpty(target))
            {
                return string.Empty;
            }

            return target.Contains("->", StringComparison.Ordinal)
                ? target.Replace("->", "__", StringComparison.Ordinal)
                : target;
        }

        /// <summary>
        /// Synthesizes the reflection-free structured <see cref="BoundBlockStatement"/> body for a generated
        /// runtime metadata lookup helper.
        /// </summary>
        /// <param name="helperSymbol">The helper function symbol created by <see cref="CreateHelperSymbol"/>.</param>
        /// <param name="records">The flattened compilation attribute metadata table.</param>
        internal static BoundBlockStatement SynthesizeHelperBody(
            FunctionSymbol helperSymbol,
            ImmutableArray<AttributeMetadataRecord> records)
        {
            ArgumentNullException.ThrowIfNull(helperSymbol);

            ImmutableArray<BoundStatement>.Builder stmts = ImmutableArray.CreateBuilder<BoundStatement>();

            switch (helperSymbol.Name)
            {
                case HelperHasName:
                {
                    ParameterSymbol targetParam = helperSymbol.Parameters[0];
                    ParameterSymbol attrParam = helperSymbol.Parameters[1];
                    HashSet<string> emittedPairs = new HashSet<string>(StringComparer.Ordinal);

                    foreach (AttributeMetadataRecord record in records)
                    {
                        string pairKey = $"{record.TargetKey}\0{record.Attribute.Name}";
                        if (!emittedPairs.Add(pairKey))
                        {
                            continue;
                        }

                        BoundExpression cond = And(
                            TargetEquals(targetParam, record.TargetKey),
                            StringEquals(attrParam, record.Attribute.Name));
                        stmts.Add(new BoundIfStatement(
                            cond,
                            new BoundReturnStatement(new BoundLiteralExpression(true)),
                            null,
                            null));
                    }

                    stmts.Add(new BoundReturnStatement(new BoundLiteralExpression(false)));
                    break;
                }

                case HelperCountName:
                {
                    ParameterSymbol targetParam = helperSymbol.Parameters[0];
                    ParameterSymbol attrParam = helperSymbol.Parameters[1];
                    Dictionary<(string Target, string Attr), int> counts = new Dictionary<(string Target, string Attr), int>();
                    List<(string Target, string Attr)> order = new List<(string Target, string Attr)>();

                    foreach (AttributeMetadataRecord record in records)
                    {
                        (string TargetKey, string Name) key = (record.TargetKey, record.Attribute.Name);
                        if (!counts.TryGetValue(key, out int existing))
                        {
                            order.Add(key);
                            counts[key] = 1;
                        }
                        else
                        {
                            counts[key] = existing + 1;
                        }
                    }

                    foreach ((string targetKey, string attrName) in order)
                    {
                        BoundExpression cond = And(
                            TargetEquals(targetParam, targetKey),
                            StringEquals(attrParam, attrName));
                        stmts.Add(new BoundIfStatement(
                            cond,
                            new BoundReturnStatement(new BoundLiteralExpression(counts[(targetKey, attrName)])),
                            null,
                            null));
                    }

                    stmts.Add(new BoundReturnStatement(new BoundLiteralExpression(0)));
                    break;
                }

                case HelperGetStringName:
                case HelperGetIntName:
                case HelperGetBoolName:
                {
                    ParameterSymbol targetParam = helperSymbol.Parameters[0];
                    ParameterSymbol attrParam = helperSymbol.Parameters[1];
                    ParameterSymbol fieldParam = helperSymbol.Parameters[2];
                    ParameterSymbol indexParam = helperSymbol.Parameters[3];

                    foreach (AttributeMetadataRecord record in records)
                    {
                        int posIdx = 0;
                        foreach (AttributeArgumentData arg in record.Attribute.Arguments)
                        {
                            string fieldKey = arg.Name ?? posIdx.ToString(System.Globalization.CultureInfo.InvariantCulture);
                            if (!arg.IsNamed)
                            {
                                posIdx++;
                            }

                            BoundExpression cond = And(
                                And(
                                    TargetEquals(targetParam, record.TargetKey),
                                    StringEquals(attrParam, record.Attribute.Name)),
                                And(
                                    IntEquals(indexParam, record.OccurrenceIndex),
                                    StringEquals(fieldParam, fieldKey)));

                            BoundLiteralExpression returnLiteral = helperSymbol.Name switch
                            {
                                HelperGetStringName => new BoundLiteralExpression(AttributeData.FormatConstantAsString(arg.Value)),
                                HelperGetIntName => new BoundLiteralExpression(ConvertToInt(arg.Value)),
                                _ => new BoundLiteralExpression(ConvertToBool(arg.Value)),
                            };

                            stmts.Add(new BoundIfStatement(cond, new BoundReturnStatement(returnLiteral), null, null));
                        }
                    }

                    BoundLiteralExpression fallback = helperSymbol.Name switch
                    {
                        HelperGetStringName => new BoundLiteralExpression(string.Empty),
                        HelperGetIntName => new BoundLiteralExpression(0),
                        _ => new BoundLiteralExpression(false),
                    };
                    stmts.Add(new BoundReturnStatement(fallback));
                    break;
                }
            }

            return new BoundBlockStatement(stmts.ToImmutable());
        }

        #endregion

        #region Private Methods

        private static void AddSymbolAttributes(
            ImmutableArray<AttributeMetadataRecord>.Builder builder,
            string targetKey,
            ImmutableArray<AttributeData> attributes)
        {
            if (attributes.IsDefaultOrEmpty)
            {
                return;
            }

            Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (AttributeData attr in attributes)
            {
                counts.TryGetValue(attr.Name, out int index);
                counts[attr.Name] = index + 1;
                builder.Add(new AttributeMetadataRecord(targetKey, attr, index));
            }
        }

        private static BoundExpression And(BoundExpression left, BoundExpression right)
        {
            BoundBinaryOperator op = BoundBinaryOperator.Bind(SyntaxKind.AmpersandAmpersandToken, TypeSymbol.Bool, TypeSymbol.Bool)!;

            return new BoundBinaryExpression(left, op, right);
        }

        private static bool ConvertToBool(object? value) => value switch
        {
            bool b => b,
            int i => i != 0,
            uint u => u != 0,
            long l => l != 0,
            ulong ul => ul != 0,
            _ => false,
        };

        private static int ConvertToInt(object? value) => value switch
        {
            int i => i,
            uint u => unchecked((int)u),
            long l => unchecked((int)l),
            ulong ul => unchecked((int)ul),
            char c => c,
            bool b => b ? 1 : 0,
            _ => 0,
        };

        private static object? FindFieldValue(
            ImmutableArray<AttributeMetadataRecord> records,
            string target,
            string attrName,
            string fieldName,
            int index)
        {
            if (index < 0)
            {
                return null;
            }

            string normalizedTarget = NormalizeTargetKey(target);
            foreach (AttributeMetadataRecord record in records)
            {
                if (record.OccurrenceIndex != index
                    || !string.Equals(record.TargetKey, normalizedTarget, StringComparison.Ordinal)
                    || !string.Equals(record.Attribute.Name, attrName, StringComparison.Ordinal))
                {
                    continue;
                }

                int posIdx = 0;
                foreach (AttributeArgumentData arg in record.Attribute.Arguments)
                {
                    string key = arg.Name ?? posIdx.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    if (!arg.IsNamed)
                    {
                        posIdx++;
                    }

                    if (string.Equals(key, fieldName, StringComparison.Ordinal))
                    {
                        return arg.Value;
                    }
                }
            }

            return null;
        }

        private static BoundExpression IntEquals(ParameterSymbol param, int value)
        {
            BoundBinaryOperator op = BoundBinaryOperator.Bind(SyntaxKind.EqualsEqualsToken, TypeSymbol.Int, TypeSymbol.Int)!;

            return new BoundBinaryExpression(new BoundVariableExpression(param), op, new BoundLiteralExpression(value));
        }

        private static BoundExpression Or(BoundExpression left, BoundExpression right)
        {
            BoundBinaryOperator op = BoundBinaryOperator.Bind(SyntaxKind.PipePipeToken, TypeSymbol.Bool, TypeSymbol.Bool)!;

            return new BoundBinaryExpression(left, op, right);
        }

        private static BoundExpression StringEquals(ParameterSymbol param, string literal)
        {
            BoundBinaryOperator op = BoundBinaryOperator.Bind(SyntaxKind.EqualsEqualsToken, TypeSymbol.String, TypeSymbol.String)!;

            return new BoundBinaryExpression(new BoundVariableExpression(param), op, new BoundLiteralExpression(literal));
        }

        private static BoundExpression TargetEquals(ParameterSymbol targetParam, string targetKey)
        {
            BoundExpression exact = StringEquals(targetParam, targetKey);
            int dunder = targetKey.IndexOf("__", StringComparison.Ordinal);
            if (dunder > 0)
            {
                string arrowForm = string.Concat(targetKey.AsSpan(0, dunder), "->", targetKey.AsSpan(dunder + 2));

                return Or(exact, StringEquals(targetParam, arrowForm));
            }

            return exact;
        }

        #endregion

    }
}
