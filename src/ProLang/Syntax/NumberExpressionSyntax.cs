namespace ProLang.Syntax
{
    internal sealed class NumberExpressionSyntax : ExpressionSyntax
    {

        #region Properties

        public override SyntaxKind Kind => SyntaxKind.NumberExpression;

        public SyntaxToken NumberToken { get; }

        #endregion

        #region Constructors

        public NumberExpressionSyntax(SyntaxTree syntaxTree, SyntaxToken numberToken) : base(syntaxTree)
        {
            NumberToken = numberToken;
        }

        #endregion

    }
}
