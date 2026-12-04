using ProLang.Symbols;

namespace ProLang.Intermediate
{
    internal sealed class BoundEnumMemberExpression : BoundExpression
    {

        #region Properties

        public EnumSymbol EnumType { get; }

        public override BoundNodeKind Kind => BoundNodeKind.BoundEnumMemberExpression;

        public EnumMember Member { get; }

        public override TypeSymbol Type => TypeSymbol.Int;

        #endregion

        #region Constructors

        public BoundEnumMemberExpression(EnumSymbol enumType, EnumMember member)
        {
            EnumType = enumType;
            Member = member;
        }

        #endregion

    }
}
