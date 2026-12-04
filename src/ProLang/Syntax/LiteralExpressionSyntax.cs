namespace ProLang.Syntax
{
    internal sealed class LiteralExpressionSyntax : ExpressionSyntax
    {

        #region Properties

        public override SyntaxKind Kind => SyntaxKind.LiteralExpression;

        public SyntaxToken LiteralToken { get; }

        public object? Value { get; }

        #endregion

        #region Constructors

        public LiteralExpressionSyntax(SyntaxTree syntaxTree, SyntaxToken literalToken) : this(syntaxTree, literalToken, literalToken.Value) { }

        public LiteralExpressionSyntax(SyntaxTree syntaxTree, SyntaxToken literalToken, object? value)
         : base(syntaxTree)
        {
            LiteralToken = literalToken;

            Value = value;
        }

        #endregion

    }
}
