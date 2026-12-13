namespace ProLang.Syntax
{
    internal sealed class HtmlEndTagSyntax : StatementSyntax
    {

        #region Properties

        public SyntaxToken HtmlCloseToken { get; }

        public SyntaxToken IdentifierToken { get; }

        public SyntaxToken RightAngleToken { get; }

        public override SyntaxKind Kind => SyntaxKind.HtmlEndTag;

        #endregion

        #region Constructors

        public HtmlEndTagSyntax(SyntaxTree syntaxTree, SyntaxToken htmlCloseToken, SyntaxToken identifierToken, SyntaxToken rightAngleToken)
            : base(syntaxTree)
        {
            HtmlCloseToken = htmlCloseToken;

            IdentifierToken = identifierToken;

            RightAngleToken = rightAngleToken;
        }

        #endregion

    }
}
