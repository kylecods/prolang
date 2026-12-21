using System.Collections.Immutable;

namespace ProLang.Symbols
{
    public abstract class Symbol
    {

        #region Properties

        /// <summary>
        /// Bound <c>@[...]</c> attributes attached to this symbol.
        /// </summary>
        public ImmutableArray<AttributeData> Attributes { get; internal set; } = ImmutableArray<AttributeData>.Empty;

        /// <summary>
        /// What this symbol is for, in prose, as Markdown. Null when nothing documents it.
        /// </summary>
        /// <remarks>
        /// <para>
        /// One place, read by everything: hover, the detail beside a completion, and the popup shown
        /// while typing a call all take their text from here, so none of them can be more out of date
        /// than the others.
        /// </para>
        /// <para>
        /// It arrives two ways. A builtin carries it because it is written at the declaration in
        /// <c>BuiltInFunctions</c> — there is nowhere else it could live, since a builtin has no
        /// source file. Everything declared in ProLang gets it from the comment written above the
        /// declaration, which is why the standard library needed no new documentation to be
        /// documented: it was already commented, and nothing was reading the comments.
        /// </para>
        /// </remarks>
        public string? Documentation { get; init; }

        public abstract SymbolKind Kind { get; }

        public string Name { get; }

        #endregion

        #region Constructors

        private protected Symbol(string name)
        {
            Name = name;
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Returns the first bound attribute with <paramref name="name"/>, or <see langword="null"/>.
        /// </summary>
        /// <param name="name">Ordinal attribute name.</param>
        public AttributeData? GetAttribute(string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);

            foreach (AttributeData attribute in Attributes)
            {
                if (string.Equals(attribute.Name, name, StringComparison.Ordinal))
                {
                    return attribute;
                }
            }

            return null;
        }

        /// <summary>
        /// Returns all bound attributes with <paramref name="name"/> in source order.
        /// </summary>
        /// <param name="name">Ordinal attribute name.</param>
        public ImmutableArray<AttributeData> GetAttributes(string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);

            ImmutableArray<AttributeData>.Builder builder = ImmutableArray.CreateBuilder<AttributeData>();
            foreach (AttributeData attribute in Attributes)
            {
                if (string.Equals(attribute.Name, name, StringComparison.Ordinal))
                {
                    builder.Add(attribute);
                }
            }

            return builder.ToImmutable();
        }

        /// <summary>
        /// Reports whether this symbol has at least one attribute named <paramref name="name"/>.
        /// </summary>
        /// <param name="name">Ordinal attribute name.</param>
        public bool HasAttribute(string name)
        {
            return GetAttribute(name) is not null;
        }

        public override string ToString()
        {
            using (StringWriter writer = new StringWriter())
            {
                WriteTo(writer);
                return writer.ToString();
            }
        }

        public void WriteTo(TextWriter writer)
        {
            SymbolPrinter.WriteTo(this, writer);
        }

        #endregion

    }
}
