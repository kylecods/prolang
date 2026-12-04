namespace ProLang.Intermediate
{
    internal sealed class BoundElIfStatement : BoundStatement
    {

        #region Properties

        public BoundStatement Body { get; }

        public BoundExpression Condition { get; }

        public override BoundNodeKind Kind => BoundNodeKind.ElIfStatement;

        #endregion

        #region Constructors

        public BoundElIfStatement(BoundExpression condition, BoundStatement body)
        {
            Condition = condition;
            Body = body;
        }

        #endregion

    }
}
