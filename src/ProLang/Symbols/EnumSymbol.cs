using System.Collections.Immutable;

namespace ProLang.Symbols
{
    public sealed record EnumMember(string Name, int Value, ImmutableArray<AttributeData> Attributes = default)
    {
        public ImmutableArray<AttributeData> Attributes { get; } =
            Attributes.IsDefault ? ImmutableArray<AttributeData>.Empty : Attributes;

        public bool Equals(EnumMember? other) =>
            other is not null && string.Equals(Name, other.Name, StringComparison.Ordinal) && Value == other.Value;

        public override int GetHashCode() => HashCode.Combine(Name, Value);
    }

    public sealed class EnumSymbol : TypeSymbol
    {

        #region Properties

        public override SymbolKind Kind => SymbolKind.Enum;

        public ImmutableArray<EnumMember> Members { get; private set; }

        #endregion

        #region Constructors

        public EnumSymbol(string name, ImmutableArray<EnumMember> members) : base(name)
        {
            Members = members;
        }

        #endregion

        #region Public Methods

        public EnumMember? FindMember(string name)
            => Members.FirstOrDefault(m => m.Name == name);

        #endregion

        #region Internal Methods

        internal void CompleteAttributes(ImmutableArray<AttributeData> enumAttributes, ImmutableArray<EnumMember> members)
        {
            Attributes = enumAttributes.IsDefault ? ImmutableArray<AttributeData>.Empty : enumAttributes;
            Members = members;
        }

        #endregion

    }
}
