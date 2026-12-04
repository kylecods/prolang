namespace ProLang.Syntax
{
    internal sealed class ParenthesisExpressionSyntax : ExpressionSyntax
    {

        #region Properties

        public override SyntaxKind Kind => SyntaxKind.ParethensisExpression;

        public SyntaxToken OpenParenthesisToken { get; }

        public ExpressionSyntax Expression { get; }

        public SyntaxToken CloseParenthesisToken { get; }

        #endregion

        #region Constructors

        public ParenthesisExpressionSyntax(SyntaxTree syntaxTree, SyntaxToken openParenthesisToken, ExpressionSyntax expression, SyntaxToken closeParenthesisToken)
         : base(syntaxTree)
        {
            OpenParenthesisToken = openParenthesisToken;

            Expression = expression;

            CloseParenthesisToken = closeParenthesisToken;
        }

        #endregion

    }
}
