namespace ProLang.Intermediate
{
    internal sealed class BoundIfStatement : BoundStatement
    {

        #region Properties

        public BoundStatement Body { get; }

        public BoundExpression Condition { get; }

        public BoundStatement? ElseIfStatement { get; }

        public BoundStatement? ElseStatement { get; }

        public override BoundNodeKind Kind => BoundNodeKind.IfStatement;

        #endregion

        #region Constructors

        public BoundIfStatement(BoundExpression condition, BoundStatement body, BoundStatement? elseIfStatement, BoundStatement? elseStatement)
        {
            Condition = condition;
            Body = body;
            ElseIfStatement = elseIfStatement;
            ElseStatement = elseStatement;
        }

        #endregion

    }
}
