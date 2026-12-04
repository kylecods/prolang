using ProLang.Symbols;

namespace ProLang.Intermediate
{
    internal sealed class BoundCastExpression : BoundExpression
    {

        #region Properties

        public BoundExpression Expression { get; }

        public override BoundNodeKind Kind => BoundNodeKind.BoundCastExpression;

        public TypeSymbol TargetType { get; }

        public override TypeSymbol Type => TargetType;

        #endregion

        #region Constructors

        public BoundCastExpression(BoundExpression expression, TypeSymbol targetType)
        {
            Expression = expression;
            TargetType = targetType;
        }

        #endregion

    }
}
