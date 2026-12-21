using System.Collections.Immutable;

using ProLang.Text;

namespace ProLang.Symbols
{
    /// <summary>
    /// Targets to which a ProLang <c>@[...]</c> attribute may be applied.
    /// </summary>
    [Flags]
    public enum ProLangAttributeTargets
    {
        None = 0,
        Function = 1 << 0,
        Struct = 1 << 1,
        Class = 1 << 2,
        Field = 1 << 3,
        Enum = 1 << 4,
        EnumMember = 1 << 5,
        Global = 1 << 6,
        Imp = 1 << 7,
        Parameter = 1 << 8,
        Attribute = 1 << 9,
        All = Function | Struct | Class | Field | Enum | EnumMember | Global | Imp | Parameter,
    }

    /// <summary>
    /// A single evaluated constant argument passed to an attribute, either positional or named.
    /// </summary>
    /// <remarks>
    /// Positional arguments have a <see langword="null"/> <see cref="Name"/>. Named arguments carry the
    /// identifier written before <c>=</c>.
    /// </remarks>
    public sealed class AttributeArgumentData
    {

        #region Properties

        public bool IsNamed => Name is not null;

        public TextLocation Location { get; }

        public string? Name { get; }

        public TypeSymbol Type { get; }

        public object Value { get; }

        #endregion

        #region Constructors

        public AttributeArgumentData(string? name, object value, TypeSymbol type, TextLocation location)
        {
            ArgumentNullException.ThrowIfNull(value);
            ArgumentNullException.ThrowIfNull(type);

            Name = name;
            Value = value;
            Type = type;
            Location = location;
        }

        #endregion

    }

    /// <summary>
    /// A bound <c>@[...]</c> attribute attached to a symbol.
    /// </summary>
    /// <example>
    /// <code>
    /// @[align(16)]
    /// @[extern(lib = "c", symbol = "puts")]
    /// </code>
    /// </example>
    public sealed class AttributeData
    {

        #region Properties

        public ImmutableArray<AttributeArgumentData> Arguments { get; }

        public TextLocation Location { get; }

        public string Name { get; }

        #endregion

        #region Constructors

        public AttributeData(string name, ImmutableArray<AttributeArgumentData> arguments, TextLocation location)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);

            Name = name;
            Arguments = arguments.IsDefault ? ImmutableArray<AttributeArgumentData>.Empty : arguments;
            Location = location;
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Formats a bound attribute argument constant value as a string suitable for <c>attr_get</c>.
        /// </summary>
        /// <param name="value">The constant value.</param>
        public static string FormatConstantAsString(object value)
        {
            ArgumentNullException.ThrowIfNull(value);

            return value switch
            {
                string s => s,
                bool b => b ? "True" : "False",
                char c => c.ToString(),
                float f => f.ToString(System.Globalization.CultureInfo.InvariantCulture),
                double d => d.ToString(System.Globalization.CultureInfo.InvariantCulture),
                IFormattable fmt => fmt.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
                _ => value.ToString() ?? string.Empty,
            };
        }

        /// <summary>
        /// Returns the boolean value of a named argument or optional positional fallback, if present and of boolean type.
        /// </summary>
        /// <param name="name">The named argument key to search for.</param>
        /// <param name="positionalIndex">Optional zero-based positional fallback index.</param>
        public bool? GetBoolArgument(string name, int? positionalIndex = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);

            AttributeArgumentData? named = GetNamedArgument(name);
            if (named is not null && named.Value is bool namedBool)
            {
                return namedBool;
            }

            if (positionalIndex is int idx)
            {
                ImmutableArray<AttributeArgumentData> positional = GetPositionalArguments();
                if (idx >= 0 && idx < positional.Length && positional[idx].Value is bool posBool)
                {
                    return posBool;
                }
            }

            return null;
        }

        /// <summary>
        /// Returns the integer value of a named argument or optional positional fallback, if present and of integer type.
        /// </summary>
        /// <param name="name">The named argument key to search for.</param>
        /// <param name="positionalIndex">Optional zero-based positional fallback index.</param>
        public int? GetIntArgument(string name, int? positionalIndex = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);

            AttributeArgumentData? named = GetNamedArgument(name);
            if (named is not null && named.Value is int namedInt)
            {
                return namedInt;
            }

            if (positionalIndex is int idx)
            {
                ImmutableArray<AttributeArgumentData> positional = GetPositionalArguments();
                if (idx >= 0 && idx < positional.Length && positional[idx].Value is int posInt)
                {
                    return posInt;
                }
            }

            return null;
        }

        /// <summary>
        /// Finds a named argument by ordinal name, or returns <see langword="null"/> if absent.
        /// </summary>
        /// <param name="name">The argument name.</param>
        public AttributeArgumentData? GetNamedArgument(string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);

            foreach (AttributeArgumentData arg in Arguments)
            {
                if (arg.Name is not null && string.Equals(arg.Name, name, StringComparison.Ordinal))
                {
                    return arg;
                }
            }

            return null;
        }

        /// <summary>
        /// Returns all positional arguments in declaration order.
        /// </summary>
        public ImmutableArray<AttributeArgumentData> GetPositionalArguments()
        {
            ImmutableArray<AttributeArgumentData>.Builder builder = ImmutableArray.CreateBuilder<AttributeArgumentData>();

            foreach (AttributeArgumentData arg in Arguments)
            {
                if (!arg.IsNamed)
                {
                    builder.Add(arg);
                }
            }

            return builder.ToImmutable();
        }

        /// <summary>
        /// Returns the string value of a named argument or optional positional fallback, if present and of string type.
        /// </summary>
        /// <param name="name">The named argument key to search for.</param>
        /// <param name="positionalIndex">Optional zero-based positional fallback index.</param>
        public string? GetStringArgument(string name, int? positionalIndex = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);

            AttributeArgumentData? named = GetNamedArgument(name);
            if (named is not null && named.Value is string namedString)
            {
                return namedString;
            }

            if (positionalIndex is int idx)
            {
                ImmutableArray<AttributeArgumentData> positional = GetPositionalArguments();
                if (idx >= 0 && idx < positional.Length && positional[idx].Value is string posString)
                {
                    return posString;
                }
            }

            return null;
        }

        #endregion

    }
}
