using ProLang.Symbols;

namespace ProLang.Intermediate
{
    internal sealed class BoundConditionalGotoStatement : BoundStatement
    {

        #region Properties

        public BoundLabel BoundLabel { get; }

        public BoundExpression Condition { get; }

        public bool JumpIfTrue { get; }

        public override BoundNodeKind Kind => BoundNodeKind.ConditionalGotoStatement;

        #endregion

        #region Constructors

        public BoundConditionalGotoStatement(BoundLabel boundLabel, BoundExpression condition, bool jumpIfTrue = true)
        {
            BoundLabel = boundLabel;
            Condition = condition;
            JumpIfTrue = jumpIfTrue;
        }

        #endregion

    }
}
