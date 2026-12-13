namespace ProLang.Syntax
{
    internal sealed class HtmlStartTagSyntax : StatementSyntax
    {

        #region Properties

        public SyntaxToken LeftAngleToken { get; }

        public SyntaxToken IdentifierToken { get; }

        public SyntaxToken RightAngleToken { get; }

        public override SyntaxKind Kind => SyntaxKind.HtmlStartTag;

        #endregion

        #region Constructors

        public HtmlStartTagSyntax(SyntaxTree syntaxTree, SyntaxToken leftAngleToken, SyntaxToken identifierToken, SyntaxToken rightAngleToken)
         : base(syntaxTree)
        {
            LeftAngleToken = leftAngleToken;

            IdentifierToken = identifierToken;

            RightAngleToken = rightAngleToken;
        }

        #endregion

    }
}
