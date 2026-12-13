using ProLang.Symbols;

namespace ProLang.Intermediate
{
    internal sealed class BoundIndexExpression : BoundExpression
    {

        #region Properties

        public BoundExpression Expression { get; }

        public BoundExpression Index { get; }

        public override BoundNodeKind Kind => BoundNodeKind.BoundIndexExpression;

        public override TypeSymbol Type { get; }

        #endregion

        #region Constructors

        public BoundIndexExpression(BoundExpression expression, BoundExpression index, TypeSymbol type)
        {
            Expression = expression;
            Index = index;
            Type = type;
        }

        #endregion

    }
}
