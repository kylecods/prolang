using ProLang.Symbols;

namespace ProLang.Intermediate
{
    internal sealed class BoundIndexAssignmentExpression : BoundExpression
    {

        #region Properties

        public BoundExpression Index { get; }

        public override BoundNodeKind Kind => BoundNodeKind.BoundIndexAssignmentExpression;

        public BoundExpression LHS { get; }

        public BoundExpression RHS { get; }

        public override TypeSymbol Type => RHS.Type;

        #endregion

        #region Constructors

        public BoundIndexAssignmentExpression(BoundExpression expression, BoundExpression index, BoundExpression value)
        {
            LHS = expression;
            Index = index;
            RHS = value;
        }

        #endregion

    }
}
