namespace ProLang.Intermediate
{
    internal sealed class BoundWhileStatement : BoundLoopStatement
    {

        #region Properties

        public BoundStatement Body { get; }

        public BoundExpression Condition { get; }

        public override BoundNodeKind Kind => BoundNodeKind.WhileStatement;

        #endregion

        #region Constructors

        public BoundWhileStatement(BoundExpression condition, BoundStatement body, BoundLabel breakLabel, BoundLabel continueLabel) : base(breakLabel, continueLabel)
        {
            Condition = condition;
            Body = body;
        }

        #endregion

    }
}
