namespace ProLang.Syntax
{
    internal sealed class ExpressionStatementSyntax : StatementSyntax
    {

        #region Properties

        public ExpressionSyntax Expression { get; }

        public override SyntaxKind Kind => SyntaxKind.ExpressionStatement;

        #endregion

        #region Constructors

        public ExpressionStatementSyntax(SyntaxTree syntaxTree, ExpressionSyntax expression) : base(syntaxTree)
        {
            Expression = expression;
        }

        #endregion

    }
}
