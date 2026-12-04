using ProLang.Symbols;

namespace ProLang.Intermediate
{
    internal sealed class BoundBinaryExpression : BoundExpression
    {

        #region Properties

        public override BoundNodeKind Kind => BoundNodeKind.BoundBinaryExpression;

        public BoundExpression Left { get; }

        public BoundBinaryOperator Op { get; }

        public BoundExpression Right { get; }

        public override TypeSymbol Type => Op.Type;

        #endregion

        #region Constructors

        public BoundBinaryExpression(BoundExpression left, BoundBinaryOperator op, BoundExpression right)
        {
            Left = left;
            Op = op;
            Right = right;
        }

        #endregion

    }
}
