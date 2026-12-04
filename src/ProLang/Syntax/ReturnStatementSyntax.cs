namespace ProLang.Syntax
{
    internal sealed class ReturnStatementSyntax : StatementSyntax
    {

        #region Properties

        public override SyntaxKind Kind => SyntaxKind.ReturnStatement;

        public SyntaxToken ReturnKeyword { get; }

        public ExpressionSyntax? Expression { get; }

        #endregion

        #region Constructors

        public ReturnStatementSyntax(SyntaxTree syntaxTree, SyntaxToken returnKeyword, ExpressionSyntax? expression)
         : base(syntaxTree)
        {
            ReturnKeyword = returnKeyword;

            Expression = expression;
        }

        #endregion

    }
}
