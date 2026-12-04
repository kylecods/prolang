namespace ProLang.Syntax
{
    internal sealed class BreakStatementSyntax : StatementSyntax
    {

        #region Properties

        public override SyntaxKind Kind => SyntaxKind.BreakStatement;

        public SyntaxToken Keyword { get; }

        #endregion

        #region Constructors

        public BreakStatementSyntax(SyntaxTree syntaxTree, SyntaxToken keyword) : base(syntaxTree)
        {
            Keyword = keyword;
        }

        #endregion

    }
}
