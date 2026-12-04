namespace ProLang.Intermediate
{
    internal sealed class BoundExpressionStatement : BoundStatement
    {

        #region Properties

        public BoundExpression Expression { get; }

        public override BoundNodeKind Kind => BoundNodeKind.ExpressionStatement;

        #endregion

        #region Constructors

        public BoundExpressionStatement(BoundExpression expression)
        {
            Expression = expression;
        }

        #endregion

    }
}
