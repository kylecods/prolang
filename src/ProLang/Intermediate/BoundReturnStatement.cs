namespace ProLang.Intermediate
{
    internal sealed class BoundReturnStatement : BoundStatement
    {

        #region Properties

        public BoundExpression? Expression { get; }

        public override BoundNodeKind Kind => BoundNodeKind.ReturnStatement;

        #endregion

        #region Constructors

        public BoundReturnStatement(BoundExpression? expression)
        {
            Expression = expression;
        }

        #endregion

    }
}
