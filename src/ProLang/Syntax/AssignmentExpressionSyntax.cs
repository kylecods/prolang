namespace ProLang.Syntax
{
    internal sealed class AssignmentExpressionSyntax : ExpressionSyntax
    {

        #region Properties

        public ExpressionSyntax Left { get; }

        public SyntaxToken OperatorToken { get; }

        public ExpressionSyntax Right { get; }

        public override SyntaxKind Kind => SyntaxKind.AssignmentExpression;

        #endregion

        #region Constructors

        public AssignmentExpressionSyntax(SyntaxTree syntaxTree, ExpressionSyntax left, SyntaxToken operatorToken, ExpressionSyntax right)
        : base(syntaxTree)
        {
            Left = left;
            OperatorToken = operatorToken;
            Right = right;
        }

        #endregion

    }
}
