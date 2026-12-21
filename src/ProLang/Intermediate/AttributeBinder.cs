using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Numerics;

using ProLang.Parse;
using ProLang.Symbols;
using ProLang.Syntax;
using ProLang.Text;

namespace ProLang.Intermediate
{
    /// <summary>
    /// Binds and validates <c>@[...]</c> attribute lists attached to declarations, fields, enum members, and parameters.
    /// </summary>
    /// <remarks>
    /// Known compiler attributes are checked for valid targets, argument schemas, non-repeatability, and mutual exclusion.
    /// User-defined attributes are accepted on any target while still requiring compile-time constant arguments.
    /// </remarks>
    internal static class AttributeBinder
    {

        #region Fields

        private const int MaxAlignment = 4096;

        private static readonly FrozenSet<string> AllowedExternAbis = new HashSet<string>(StringComparer.Ordinal)
        {
            "c",
            "stdcall",
            "o32",
            "eabi",
        }.ToFrozenSet(StringComparer.Ordinal);

        private static readonly FrozenSet<string> AllowedInlineModes = new HashSet<string>(StringComparer.Ordinal)
        {
            "always",
            "never",
            "hint",
        }.ToFrozenSet(StringComparer.Ordinal);

        private static readonly FrozenDictionary<string, KnownAttributeSpec> KnownAttributes =
            new Dictionary<string, KnownAttributeSpec>(StringComparer.Ordinal)
            {
                ["packed"] = new KnownAttributeSpec(ProLangAttributeTargets.Struct, Repeatable: false, ConflictsWith: "align"),
                ["align"] = new KnownAttributeSpec(ProLangAttributeTargets.Struct | ProLangAttributeTargets.Field | ProLangAttributeTargets.Global, Repeatable: false, ConflictsWith: "packed"),
                ["inline"] = new KnownAttributeSpec(ProLangAttributeTargets.Function, Repeatable: false, ConflictsWith: "noinline"),
                ["noinline"] = new KnownAttributeSpec(ProLangAttributeTargets.Function, Repeatable: false, ConflictsWith: "inline"),
                ["export"] = new KnownAttributeSpec(ProLangAttributeTargets.Function | ProLangAttributeTargets.Global, Repeatable: false, ConflictsWith: null),
                ["section"] = new KnownAttributeSpec(ProLangAttributeTargets.Function | ProLangAttributeTargets.Global, Repeatable: false, ConflictsWith: null),
                ["naked"] = new KnownAttributeSpec(ProLangAttributeTargets.Function, Repeatable: false, ConflictsWith: null),
                ["unused"] = new KnownAttributeSpec(ProLangAttributeTargets.Parameter | ProLangAttributeTargets.Function | ProLangAttributeTargets.Global | ProLangAttributeTargets.Field, Repeatable: false, ConflictsWith: null),
                ["deprecated"] = new KnownAttributeSpec(ProLangAttributeTargets.Function | ProLangAttributeTargets.Struct | ProLangAttributeTargets.Class | ProLangAttributeTargets.Field | ProLangAttributeTargets.Enum | ProLangAttributeTargets.EnumMember | ProLangAttributeTargets.Global, Repeatable: false, ConflictsWith: null),
                ["extern"] = new KnownAttributeSpec(ProLangAttributeTargets.Function, Repeatable: false, ConflictsWith: "psp_import"),
                ["psp_import"] = new KnownAttributeSpec(ProLangAttributeTargets.Function, Repeatable: false, ConflictsWith: "extern"),
                ["offset"] = new KnownAttributeSpec(ProLangAttributeTargets.Field, Repeatable: false, ConflictsWith: null),
                ["attribute_usage"] = new KnownAttributeSpec(ProLangAttributeTargets.Attribute, Repeatable: false, ConflictsWith: null),
            }.ToFrozenDictionary(StringComparer.Ordinal);

        private static readonly FrozenDictionary<string, ProLangAttributeTargets> TargetNameMap =
            new Dictionary<string, ProLangAttributeTargets>(StringComparer.Ordinal)
            {
                ["all"] = ProLangAttributeTargets.All,
                ["attribute"] = ProLangAttributeTargets.Attribute,
                ["class"] = ProLangAttributeTargets.Class,
                ["enum"] = ProLangAttributeTargets.Enum,
                ["enum_member"] = ProLangAttributeTargets.EnumMember,
                ["field"] = ProLangAttributeTargets.Field,
                ["func"] = ProLangAttributeTargets.Function,
                ["function"] = ProLangAttributeTargets.Function,
                ["global"] = ProLangAttributeTargets.Global,
                ["imp"] = ProLangAttributeTargets.Imp,
                ["param"] = ProLangAttributeTargets.Parameter,
                ["parameter"] = ProLangAttributeTargets.Parameter,
                ["struct"] = ProLangAttributeTargets.Struct,
            }.ToFrozenDictionary(StringComparer.Ordinal);

        #endregion

        #region Internal Methods

        /// <summary>
        /// Binds all attributes in <paramref name="lists"/> for <paramref name="target"/>, reporting diagnostics on
        /// invalid targets, non-constant arguments, duplicates, or malformed known/custom attribute arguments.
        /// </summary>
        /// <param name="lists">The parsed <c>@[...]</c> attribute lists.</param>
        /// <param name="target">The declaration/member kind being annotated.</param>
        /// <param name="evaluateConstant">Evaluates an argument expression to a constant value and type.</param>
        /// <param name="diagnostics">Diagnostic bag receiving any binding or validation errors.</param>
        /// <param name="lookupCustomAttribute">Optional resolver for user-declared <see cref="AttributeSymbol"/> schemas.</param>
        /// <param name="recorder">Optional recorder capturing attribute name references for LSP navigation.</param>
        internal static ImmutableArray<AttributeData> Bind(
            ImmutableArray<AttributeListSyntax> lists,
            ProLangAttributeTargets target,
            Func<ExpressionSyntax, (object? Value, TypeSymbol Type)> evaluateConstant,
            DiagnosticBag diagnostics,
            Func<string, AttributeSymbol?>? lookupCustomAttribute = null,
            BindingRecorder? recorder = null)
        {
            ArgumentNullException.ThrowIfNull(evaluateConstant);
            ArgumentNullException.ThrowIfNull(diagnostics);

            if (lists.IsDefaultOrEmpty)
            {
                return ImmutableArray<AttributeData>.Empty;
            }

            ImmutableArray<AttributeData>.Builder result = ImmutableArray.CreateBuilder<AttributeData>();
            HashSet<string> seenKnown = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> seenCustom = new HashSet<string>(StringComparer.Ordinal);

            foreach (AttributeListSyntax list in lists)
            {
                foreach (AttributeSyntax attributeSyntax in list.Attributes)
                {
                    if (attributeSyntax.Name.IsMissing || string.IsNullOrWhiteSpace(attributeSyntax.Name.Text))
                    {
                        continue;
                    }

                    string attrName = attributeSyntax.Name.Text;
                    ImmutableArray<AttributeArgumentData> boundArgs = BindArguments(
                        attrName,
                        attributeSyntax.Arguments,
                        evaluateConstant,
                        diagnostics,
                        out bool hadArgumentErrors);
                    AttributeData data = new AttributeData(attrName, boundArgs, attributeSyntax.Location);

                    if (KnownAttributes.TryGetValue(attrName, out KnownAttributeSpec spec))
                    {
                        ValidateKnownAttribute(data, spec, target, seenKnown, !hadArgumentErrors, diagnostics);
                    }
                    else if (lookupCustomAttribute is not null && lookupCustomAttribute(attrName) is AttributeSymbol customAttr)
                    {
                        recorder?.RecordSymbol(attributeSyntax.Name.Location, customAttr, OccurrenceKind.Reference);
                        data = ValidateCustomAttribute(data, customAttr, target, seenCustom, !hadArgumentErrors, diagnostics);
                    }

                    result.Add(data);
                }
            }

            return result.ToImmutable();
        }

        /// <summary>
        /// Returns <see langword="true"/> when <paramref name="name"/> is a built-in compiler attribute name.
        /// </summary>
        /// <param name="name">The attribute name to test.</param>
        internal static bool IsKnownCompilerAttribute(string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);

            return KnownAttributes.ContainsKey(name);
        }

        /// <summary>
        /// Parses a pipe- or comma-separated target specification string (such as <c>"func|struct"</c>)
        /// into a <see cref="ProLangAttributeTargets"/> bitmask.
        /// </summary>
        /// <param name="targetsText">The raw target specification string.</param>
        /// <param name="parsedTargets">The parsed bitmask on success.</param>
        /// <param name="invalidPart">The unrecognized target token on failure.</param>
        internal static bool TryParseTargets(
            string targetsText,
            out ProLangAttributeTargets parsedTargets,
            out string? invalidPart)
        {
            parsedTargets = ProLangAttributeTargets.None;
            invalidPart = null;

            if (string.IsNullOrWhiteSpace(targetsText))
            {
                return false;
            }

            string[] parts = targetsText.Split(['|', ','], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                return false;
            }

            foreach (string rawPart in parts)
            {
                string part = rawPart.Trim();
                if (part.Length == 0 || !TargetNameMap.TryGetValue(part, out ProLangAttributeTargets flag))
                {
                    invalidPart = part;
                    return false;
                }

                parsedTargets |= flag;
            }

            return parsedTargets != ProLangAttributeTargets.None;
        }

        #endregion

        #region Private Methods

        private static ImmutableArray<AttributeArgumentData> BindArguments(
            string attributeName,
            SeparatedSyntaxList<AttributeArgumentSyntax> arguments,
            Func<ExpressionSyntax, (object? Value, TypeSymbol Type)> evaluateConstant,
            DiagnosticBag diagnostics,
            out bool hadErrors)
        {
            hadErrors = false;

            if (arguments.Count == 0)
            {
                return ImmutableArray<AttributeArgumentData>.Empty;
            }

            ImmutableArray<AttributeArgumentData>.Builder builder = ImmutableArray.CreateBuilder<AttributeArgumentData>(arguments.Count);
            HashSet<string> seenNamed = new HashSet<string>(StringComparer.Ordinal);
            bool sawNamed = false;

            foreach (AttributeArgumentSyntax argSyntax in arguments)
            {
                string? argName = argSyntax.NameToken?.Text;
                if (argName is not null)
                {
                    sawNamed = true;
                    if (!seenNamed.Add(argName))
                    {
                        diagnostics.ReportAttributeDuplicateNamedArgument(argSyntax.NameToken!.Location, attributeName, argName);
                        hadErrors = true;
                        continue;
                    }
                }
                else if (sawNamed)
                {
                    diagnostics.ReportAttributePositionalAfterNamed(argSyntax.Location, attributeName);
                    hadErrors = true;
                }

                (object? value, TypeSymbol type) = evaluateConstant(argSyntax.Expression);
                if (value is null)
                {
                    hadErrors = true;
                    if (type != TypeSymbol.Error)
                    {
                        diagnostics.ReportAttributeRequiresConstantArgument(argSyntax.Expression.Location, attributeName);
                    }

                    continue;
                }

                builder.Add(new AttributeArgumentData(argName, value, type, argSyntax.Location));
            }

            return builder.ToImmutable();
        }

        private static string DescribeTarget(ProLangAttributeTargets target) => target switch
        {
            ProLangAttributeTargets.Function => "a function",
            ProLangAttributeTargets.Struct => "a struct",
            ProLangAttributeTargets.Class => "a class",
            ProLangAttributeTargets.Field => "a field",
            ProLangAttributeTargets.Enum => "an enum",
            ProLangAttributeTargets.EnumMember => "an enum member",
            ProLangAttributeTargets.Global => "a global variable",
            ProLangAttributeTargets.Imp => "an imp block",
            ProLangAttributeTargets.Parameter => "a parameter",
            ProLangAttributeTargets.Attribute => "an attribute declaration",
            _ => "this declaration",
        };

        private static bool IsConstantCompatible(TypeSymbol expectedType, TypeSymbol actualType, object value, out object convertedValue)
        {
            convertedValue = value;

            if (expectedType == actualType)
            {
                return true;
            }

            if (expectedType is EnumSymbol && actualType == TypeSymbol.Int && value is int)
            {
                return true;
            }

            if (expectedType == TypeSymbol.UInt32 && value is int i32 && i32 >= 0)
            {
                convertedValue = (uint)i32;
                return true;
            }

            if (expectedType == TypeSymbol.Int64 && value is int i64)
            {
                convertedValue = (long)i64;
                return true;
            }

            if (expectedType == TypeSymbol.UInt64 && value is int u64 && u64 >= 0)
            {
                convertedValue = (ulong)u64;
                return true;
            }

            if (expectedType == TypeSymbol.Float32 && value is double d32)
            {
                convertedValue = (float)d32;
                return true;
            }

            if (expectedType == TypeSymbol.Float64 && value is float f64)
            {
                convertedValue = (double)f64;
                return true;
            }

            if (expectedType == TypeSymbol.Int && value is char ch)
            {
                convertedValue = (int)ch;
                return true;
            }

            return false;
        }

        private static void ValidateAttributeUsage(AttributeData attr, DiagnosticBag diagnostics)
        {
            if (attr.Arguments.Length == 0)
            {
                return;
            }

            bool sawTargets = false;
            bool sawRepeatable = false;

            for (int i = 0; i < attr.Arguments.Length; i++)
            {
                AttributeArgumentData arg = attr.Arguments[i];
                if (!arg.IsNamed)
                {
                    if (i == 0)
                    {
                        sawTargets = true;
                        string? bad = null;
                        if (arg.Value is not string targetsText || !TryParseTargets(targetsText, out _, out bad))
                        {
                            string detail = bad is not null
                                ? $"unknown target '{bad}' in 'targets'; valid targets are func, struct, class, field, enum, enum_member, global, imp, param, attribute, or all."
                                : "'targets' must be a non-empty string such as \"func|struct\".";
                            diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, detail);
                        }
                    }
                    else if (i == 1)
                    {
                        sawRepeatable = true;
                        if (arg.Value is not bool)
                        {
                            diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, "'repeatable' must be a bool literal (true or false).");
                        }
                    }
                    else
                    {
                        diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, "expected at most 2 arguments (targets, repeatable).");
                    }

                    continue;
                }

                switch (arg.Name)
                {
                    case "targets":
                        if (sawTargets)
                        {
                            diagnostics.ReportAttributeDuplicateNamedArgument(arg.Location, attr.Name, "targets");
                            continue;
                        }

                        sawTargets = true;
                        string? bad = null;
                        if (arg.Value is not string targetsText || !TryParseTargets(targetsText, out _, out bad))
                        {
                            string detail = bad is not null
                                ? $"unknown target '{bad}' in 'targets'; valid targets are func, struct, class, field, enum, enum_member, global, imp, param, attribute, or all."
                                : "'targets' must be a non-empty string such as \"func|struct\".";
                            diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, detail);
                        }
                        break;

                    case "repeatable":
                        if (sawRepeatable)
                        {
                            diagnostics.ReportAttributeDuplicateNamedArgument(arg.Location, attr.Name, "repeatable");
                            continue;
                        }

                        sawRepeatable = true;
                        if (arg.Value is not bool)
                        {
                            diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, "'repeatable' must be a bool literal (true or false).");
                        }
                        break;

                    default:
                        diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, $"unknown named argument '{arg.Name}'; allowed arguments are 'targets' and 'repeatable'.");
                        break;
                }
            }
        }

        private static AttributeData ValidateCustomAttribute(
            AttributeData attr,
            AttributeSymbol definition,
            ProLangAttributeTargets target,
            HashSet<string> seenCustom,
            bool validateArguments,
            DiagnosticBag diagnostics)
        {
            if ((definition.ValidTargets & target) == 0)
            {
                diagnostics.ReportAttributeInvalidTarget(attr.Location, attr.Name, DescribeTarget(target));
            }

            if (!definition.Repeatable && !seenCustom.Add(attr.Name))
            {
                diagnostics.ReportAttributeDuplicate(attr.Location, attr.Name);
            }

            if (!validateArguments)
            {
                return attr;
            }

            int paramCount = definition.Parameters.Length;
            AttributeArgumentData?[] boundByParam = new AttributeArgumentData?[paramCount];
            bool[] suppliedByParam = new bool[paramCount];
            int positionalIndex = 0;

            foreach (AttributeArgumentData arg in attr.Arguments)
            {
                int targetIndex = -1;
                if (!arg.IsNamed)
                {
                    if (positionalIndex >= paramCount)
                    {
                        diagnostics.ReportAttributeInvalidArgument(
                            arg.Location,
                            attr.Name,
                            $"expected at most {paramCount} argument(s), got {attr.Arguments.Length}.");
                        continue;
                    }

                    targetIndex = positionalIndex;
                    positionalIndex++;
                }
                else
                {
                    for (int i = 0; i < paramCount; i++)
                    {
                        if (string.Equals(definition.Parameters[i].Name, arg.Name, StringComparison.Ordinal))
                        {
                            targetIndex = i;
                            break;
                        }
                    }

                    if (targetIndex < 0)
                    {
                        diagnostics.ReportAttributeInvalidArgument(
                            arg.Location,
                            attr.Name,
                            $"unknown named argument '{arg.Name}'.");
                        continue;
                    }

                    if (suppliedByParam[targetIndex])
                    {
                        diagnostics.ReportAttributeDuplicateNamedArgument(arg.Location, attr.Name, arg.Name!);
                        continue;
                    }
                }

                suppliedByParam[targetIndex] = true;
                ParameterSymbol param = definition.Parameters[targetIndex];
                if (!IsConstantCompatible(param.Type, arg.Type, arg.Value, out object converted))
                {
                    diagnostics.ReportAttributeInvalidArgument(
                        arg.Location,
                        attr.Name,
                        $"parameter '{param.Name}' expects '{param.Type}', got '{arg.Type}'.");
                    continue;
                }

                boundByParam[targetIndex] = new AttributeArgumentData(param.Name, converted, param.Type, arg.Location);
            }

            ImmutableArray<AttributeArgumentData>.Builder normalized = ImmutableArray.CreateBuilder<AttributeArgumentData>(paramCount);
            for (int i = 0; i < paramCount; i++)
            {
                ParameterSymbol param = definition.Parameters[i];
                if (boundByParam[i] is AttributeArgumentData supplied)
                {
                    normalized.Add(supplied);
                }
                else if (suppliedByParam[i])
                {
                    continue;
                }
                else if (param.DefaultValue is not null)
                {
                    normalized.Add(new AttributeArgumentData(param.Name, param.DefaultValue, param.Type, attr.Location));
                }
                else
                {
                    diagnostics.ReportAttributeInvalidArgument(
                        attr.Location,
                        attr.Name,
                        $"missing required argument '{param.Name}'.");
                }
            }

            return new AttributeData(attr.Name, normalized.ToImmutable(), attr.Location);
        }

        private static void ValidateAlign(AttributeData attr, DiagnosticBag diagnostics)
        {
            if (attr.Arguments.Length != 1)
            {
                diagnostics.ReportAttributeInvalidArgument(attr.Location, attr.Name, "expected exactly 1 integer alignment argument.");
                return;
            }

            AttributeArgumentData arg = attr.Arguments[0];
            if (arg.IsNamed && !string.Equals(arg.Name, "bytes", StringComparison.Ordinal))
            {
                diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, $"unknown named argument '{arg.Name}'; expected positional integer or 'bytes = N'.");
                return;
            }

            if (arg.Value is not int alignment || alignment <= 0 || alignment > MaxAlignment || !BitOperations.IsPow2((uint)alignment))
            {
                diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, $"alignment must be a positive power of two between 1 and {MaxAlignment}.");
            }
        }

        private static void ValidateDeprecated(AttributeData attr, DiagnosticBag diagnostics)
        {
            if (attr.Arguments.Length == 0)
            {
                return;
            }

            if (attr.Arguments.Length > 1)
            {
                diagnostics.ReportAttributeInvalidArgument(attr.Location, attr.Name, "expected at most 1 string argument.");
                return;
            }

            AttributeArgumentData arg = attr.Arguments[0];
            if (arg.IsNamed && !string.Equals(arg.Name, "reason", StringComparison.Ordinal))
            {
                diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, $"unknown named argument '{arg.Name}'; expected positional string or 'reason = \"...\"'.");
                return;
            }

            if (arg.Value is not string)
            {
                diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, "deprecation reason must be a string literal.");
            }
        }

        private static void ValidateExport(AttributeData attr, DiagnosticBag diagnostics)
        {
            if (attr.Arguments.Length == 0)
            {
                return;
            }

            if (attr.Arguments.Length > 1)
            {
                diagnostics.ReportAttributeInvalidArgument(attr.Location, attr.Name, "expected at most 1 string symbol name argument.");
                return;
            }

            AttributeArgumentData arg = attr.Arguments[0];
            if (arg.IsNamed && !string.Equals(arg.Name, "symbol", StringComparison.Ordinal))
            {
                diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, $"unknown named argument '{arg.Name}'; expected positional string or 'symbol = \"...\"'.");
                return;
            }

            if (arg.Value is not string symbolName || string.IsNullOrWhiteSpace(symbolName))
            {
                diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, "export symbol name must be a non-empty string literal.");
            }
        }

        private static void ValidateExtern(AttributeData attr, DiagnosticBag diagnostics)
        {
            bool hasLib = false;

            foreach (AttributeArgumentData arg in attr.Arguments)
            {
                if (!arg.IsNamed)
                {
                    diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, "all arguments must be named (lib = \"...\", optional symbol = \"...\", optional abi = \"...\").");
                    continue;
                }

                switch (arg.Name)
                {
                    case "lib":
                        hasLib = true;
                        if (arg.Value is not string lib || string.IsNullOrWhiteSpace(lib))
                        {
                            diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, "'lib' must be a non-empty string literal.");
                        }
                        break;

                    case "symbol":
                        if (arg.Value is not string symbol || string.IsNullOrWhiteSpace(symbol))
                        {
                            diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, "'symbol' must be a non-empty string literal.");
                        }
                        break;

                    case "abi":
                        if (arg.Value is not string abi || !AllowedExternAbis.Contains(abi))
                        {
                            diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, "'abi' must be one of \"c\", \"stdcall\", \"o32\", or \"eabi\".");
                        }
                        break;

                    default:
                        diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, $"unknown named argument '{arg.Name}'; allowed arguments are 'lib', 'symbol', and 'abi'.");
                        break;
                }
            }

            if (!hasLib)
            {
                diagnostics.ReportAttributeInvalidArgument(attr.Location, attr.Name, "missing required named argument 'lib = \"...\"'.");
            }
        }

        private static void ValidateInline(AttributeData attr, DiagnosticBag diagnostics)
        {
            if (attr.Arguments.Length == 0)
            {
                return;
            }

            if (attr.Arguments.Length > 1)
            {
                diagnostics.ReportAttributeInvalidArgument(attr.Location, attr.Name, "expected 0 arguments or 1 mode string (\"always\", \"never\", or \"hint\").");
                return;
            }

            AttributeArgumentData arg = attr.Arguments[0];
            if (arg.IsNamed && !string.Equals(arg.Name, "mode", StringComparison.Ordinal))
            {
                diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, $"unknown named argument '{arg.Name}'; expected positional mode string or 'mode = \"...\"'.");
                return;
            }

            if (arg.Value is not string mode || !AllowedInlineModes.Contains(mode))
            {
                diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, "inline mode must be one of \"always\", \"never\", or \"hint\".");
            }
        }

        private static void ValidateKnownAttribute(
            AttributeData attr,
            KnownAttributeSpec spec,
            ProLangAttributeTargets target,
            HashSet<string> seenKnown,
            bool validateArguments,
            DiagnosticBag diagnostics)
        {
            if ((spec.ValidTargets & target) == 0)
            {
                diagnostics.ReportAttributeInvalidTarget(attr.Location, attr.Name, DescribeTarget(target));
            }

            if (!spec.Repeatable && !seenKnown.Add(attr.Name))
            {
                diagnostics.ReportAttributeDuplicate(attr.Location, attr.Name);
            }

            if (spec.ConflictsWith is not null && seenKnown.Contains(spec.ConflictsWith))
            {
                diagnostics.ReportAttributeMutuallyExclusive(attr.Location, attr.Name, spec.ConflictsWith);
            }

            if (!validateArguments)
            {
                return;
            }

            switch (attr.Name)
            {
                case "packed":
                case "noinline":
                case "naked":
                case "unused":
                    if (attr.Arguments.Length > 0)
                    {
                        diagnostics.ReportAttributeInvalidArgument(attr.Location, attr.Name, "expected 0 arguments.");
                    }
                    break;

                case "align":
                    ValidateAlign(attr, diagnostics);
                    break;

                case "inline":
                    ValidateInline(attr, diagnostics);
                    break;

                case "export":
                    ValidateExport(attr, diagnostics);
                    break;

                case "section":
                    ValidateSection(attr, diagnostics);
                    break;

                case "deprecated":
                    ValidateDeprecated(attr, diagnostics);
                    break;

                case "extern":
                    ValidateExtern(attr, diagnostics);
                    break;

                case "psp_import":
                    ValidatePspImport(attr, diagnostics);
                    break;

                case "offset":
                    ValidateOffset(attr, diagnostics);
                    break;

                case "attribute_usage":
                    ValidateAttributeUsage(attr, diagnostics);
                    break;
            }
        }

        private static void ValidateOffset(AttributeData attr, DiagnosticBag diagnostics)
        {
            if (attr.Arguments.Length != 1)
            {
                diagnostics.ReportAttributeInvalidArgument(attr.Location, attr.Name, "expected exactly 1 non-negative integer byte offset.");
                return;
            }

            AttributeArgumentData arg = attr.Arguments[0];
            if (arg.IsNamed && !string.Equals(arg.Name, "bytes", StringComparison.Ordinal))
            {
                diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, $"unknown named argument '{arg.Name}'; expected positional integer or 'bytes = N'.");
                return;
            }

            if (arg.Value is not int offset || offset < 0)
            {
                diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, "field offset must be a non-negative integer.");
            }
        }

        private static void ValidatePspImport(AttributeData attr, DiagnosticBag diagnostics)
        {
            bool hasModule = false;
            bool hasNid = false;

            foreach (AttributeArgumentData arg in attr.Arguments)
            {
                if (!arg.IsNamed)
                {
                    diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, "all arguments must be named (module = \"...\", nid = 0x..., optional symbol = \"...\").");
                    continue;
                }

                switch (arg.Name)
                {
                    case "module":
                        hasModule = true;
                        if (arg.Value is not string mod || string.IsNullOrWhiteSpace(mod))
                        {
                            diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, "'module' must be a non-empty string literal.");
                        }
                        break;

                    case "nid":
                        hasNid = true;
                        if (arg.Value is not int)
                        {
                            diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, "'nid' must be a 32-bit integer literal (e.g. 0x984C27E7).");
                        }
                        break;

                    case "symbol":
                        if (arg.Value is not string symbol || string.IsNullOrWhiteSpace(symbol))
                        {
                            diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, "'symbol' must be a non-empty string literal.");
                        }
                        break;

                    default:
                        diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, $"unknown named argument '{arg.Name}'; allowed arguments are 'module', 'nid', and 'symbol'.");
                        break;
                }
            }

            if (!hasModule)
            {
                diagnostics.ReportAttributeInvalidArgument(attr.Location, attr.Name, "missing required named argument 'module = \"...\"'.");
            }

            if (!hasNid)
            {
                diagnostics.ReportAttributeInvalidArgument(attr.Location, attr.Name, "missing required named argument 'nid = 0x...'.");
            }
        }

        private static void ValidateSection(AttributeData attr, DiagnosticBag diagnostics)
        {
            if (attr.Arguments.Length != 1)
            {
                diagnostics.ReportAttributeInvalidArgument(attr.Location, attr.Name, "expected exactly 1 non-empty section name string.");
                return;
            }

            AttributeArgumentData arg = attr.Arguments[0];
            if (arg.IsNamed && !string.Equals(arg.Name, "name", StringComparison.Ordinal))
            {
                diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, $"unknown named argument '{arg.Name}'; expected positional string or 'name = \"...\"'.");
                return;
            }

            if (arg.Value is not string section || string.IsNullOrWhiteSpace(section))
            {
                diagnostics.ReportAttributeInvalidArgument(arg.Location, attr.Name, "section name must be a non-empty string literal.");
            }
        }

        #endregion

        private readonly record struct KnownAttributeSpec(
            ProLangAttributeTargets ValidTargets,
            bool Repeatable,
            string? ConflictsWith);

    }
}
