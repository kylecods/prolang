namespace ProLang.Syntax
{
    internal sealed class IndexExpressionSyntax : ExpressionSyntax
    {

        #region Properties

        public override SyntaxKind Kind => SyntaxKind.IndexExpression;

        public ExpressionSyntax Expression { get; }

        public SyntaxToken LeftBracket { get; }

        public ExpressionSyntax Index { get; }

        public SyntaxToken RightBracket { get; }

        #endregion

        #region Constructors

        public IndexExpressionSyntax(SyntaxTree syntaxTree, ExpressionSyntax expression, SyntaxToken leftBracket, ExpressionSyntax index, SyntaxToken rightBracket)
            : base(syntaxTree)
        {
            Expression = expression;
            LeftBracket = leftBracket;
            Index = index;
            RightBracket = rightBracket;
        }

        #endregion

    }
}
