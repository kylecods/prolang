namespace ProLang.Syntax
{
    internal sealed class ContinueStatementSyntax : StatementSyntax
    {

        #region Properties

        public override SyntaxKind Kind => SyntaxKind.ContinueStatement;

        public SyntaxToken Keyword { get; }

        #endregion

        #region Constructors

        public ContinueStatementSyntax(SyntaxTree syntaxTree, SyntaxToken keyword) : base(syntaxTree)
        {
            Keyword = keyword;
        }

        #endregion

    }
}
