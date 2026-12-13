using ProLang.Symbols;

namespace ProLang.Intermediate
{
    internal sealed class BoundConversionExpression : BoundExpression
    {

        #region Properties

        public BoundExpression Expression { get; }

        public override BoundNodeKind Kind => BoundNodeKind.BoundConversionExpression;

        public override TypeSymbol Type { get; }

        #endregion

        #region Constructors

        public BoundConversionExpression(TypeSymbol type, BoundExpression expression)
        {
            Type = type;

            Expression = expression;
        }

        #endregion

    }
}
