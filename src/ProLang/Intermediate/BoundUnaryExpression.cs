using ProLang.Symbols;

namespace ProLang.Intermediate
{
    internal sealed class BoundUnaryExpression : BoundExpression
    {

        #region Properties

        public override BoundNodeKind Kind => BoundNodeKind.BoundUnaryExpression;

        public BoundUnaryOperator Op { get; }

        public BoundExpression Operand { get; }

        public override TypeSymbol Type => Op.Type;

        #endregion

        #region Constructors

        public BoundUnaryExpression(BoundUnaryOperator op, BoundExpression operand)
        {
            Op = op;
            Operand = operand;
        }

        #endregion

    }
}
