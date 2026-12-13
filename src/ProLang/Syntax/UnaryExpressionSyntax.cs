namespace ProLang.Syntax
{
    internal sealed class UnaryExpressionSyntax : ExpressionSyntax
    {

        #region Properties

        public SyntaxToken OperatorToken { get; }

        public ExpressionSyntax Operand { get; }

        public override SyntaxKind Kind => SyntaxKind.UnaryExpression;

        #endregion

        #region Constructors

        public UnaryExpressionSyntax(SyntaxTree syntaxTree, SyntaxToken operatorToken, ExpressionSyntax operand) : base(syntaxTree)
        {
            OperatorToken = operatorToken;

            Operand = operand;
        }

        #endregion

    }
}
