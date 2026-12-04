namespace ProLang.Syntax
{
    internal sealed class CastExpressionSyntax : ExpressionSyntax
    {

        #region Properties

        public override SyntaxKind Kind => SyntaxKind.CastExpression;

        public ExpressionSyntax Expression { get; }

        public SyntaxToken AsKeyword { get; }

        public TypeClauseSyntax Type { get; }

        #endregion

        #region Constructors

        public CastExpressionSyntax(SyntaxTree syntaxTree, ExpressionSyntax expression,
            SyntaxToken asKeyword, TypeClauseSyntax type) : base(syntaxTree)
        {
            Expression = expression;
            AsKeyword = asKeyword;
            Type = type;
        }

        #endregion

    }
}
