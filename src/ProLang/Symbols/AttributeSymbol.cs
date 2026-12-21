using System.Collections.Immutable;

using ProLang.Syntax;

namespace ProLang.Symbols
{
    /// <summary>
    /// Represents a user-defined custom attribute declared via <c>attribute Name(param: type = default, ...)</c>.
    /// </summary>
    /// <example>
    /// <code>
    /// @[attribute_usage(targets = "func|struct", repeatable = true)]
    /// attribute Route(path: string, method: string = "GET", version: int = 1)
    /// </code>
    /// </example>
    /// <remarks>
    /// Custom attribute declarations carry typed parameters with optional compile-time constant defaults,
    /// allowed target bitflags, and repeatability rules enforced during attribute binding.
    /// </remarks>
    public sealed class AttributeSymbol : Symbol
    {

        #region Properties

        /// <summary>
        /// Gets the originating syntax declaration, if declared in source.
        /// </summary>
        public AttributeDeclarationSyntax? Declaration { get; }

        /// <inheritdoc />
        public override SymbolKind Kind => SymbolKind.Attribute;

        /// <summary>
        /// Gets the declared attribute parameters (fields) in declaration order.
        /// </summary>
        public ImmutableArray<ParameterSymbol> Parameters { get; }

        /// <summary>
        /// Gets a value indicating whether this attribute may be applied more than once to the same target.
        /// </summary>
        public bool Repeatable { get; }

        /// <summary>
        /// Gets the bitmask of declaration/member targets on which this attribute is permitted.
        /// </summary>
        public ProLangAttributeTargets ValidTargets { get; }

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="AttributeSymbol"/> class.
        /// </summary>
        /// <param name="name">The attribute name.</param>
        /// <param name="parameters">The attribute's declared parameters.</param>
        /// <param name="validTargets">The allowed targets bitmask.</param>
        /// <param name="repeatable">Whether the attribute may repeat on the same target.</param>
        /// <param name="declaration">The originating syntax declaration, if any.</param>
        public AttributeSymbol(
            string name,
            ImmutableArray<ParameterSymbol> parameters,
            ProLangAttributeTargets validTargets,
            bool repeatable,
            AttributeDeclarationSyntax? declaration = null)
            : base(name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);

            Parameters = parameters.IsDefault ? ImmutableArray<ParameterSymbol>.Empty : parameters;
            ValidTargets = validTargets;
            Repeatable = repeatable;
            Declaration = declaration;
        }

        #endregion

    }

    /// <summary>
    /// A single flattened, reflection-free metadata record for an attribute attached to a declaration or member.
    /// </summary>
    /// <remarks>
    /// Used both for compile-time constant folding of <c>has_attr</c>/<c>attr_count</c>/<c>attr_get*</c>
    /// and for emitting reflection-free static dispatch tables when queried with runtime string arguments.
    /// </remarks>
    public sealed class AttributeMetadataRecord
    {

        #region Properties

        /// <summary>
        /// Gets the bound attribute data, including materialized default field values.
        /// </summary>
        public AttributeData Attribute { get; }

        /// <summary>
        /// Gets the zero-based occurrence index of this attribute name on <see cref="TargetKey"/>.
        /// </summary>
        public int OccurrenceIndex { get; }

        /// <summary>
        /// Gets the canonical target identifier (e.g. <c>"my_func"</c>, <c>"PacketHeader"</c>, <c>"PacketHeader.magic"</c>, <c>"PacketHeader__sum"</c>).
        /// </summary>
        public string TargetKey { get; }

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="AttributeMetadataRecord"/> class.
        /// </summary>
        /// <param name="targetKey">The canonical target identifier.</param>
        /// <param name="attribute">The bound attribute data.</param>
        /// <param name="occurrenceIndex">The zero-based occurrence index for this attribute name on the target.</param>
        public AttributeMetadataRecord(string targetKey, AttributeData attribute, int occurrenceIndex)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(targetKey);
            ArgumentNullException.ThrowIfNull(attribute);

            TargetKey = targetKey;
            Attribute = attribute;
            OccurrenceIndex = occurrenceIndex;
        }

        #endregion

    }
}
