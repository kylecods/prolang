namespace ProLang.Syntax
{
    public sealed class NameTypeSyntax : TypeSyntax
    {

        #region Properties

        public override SyntaxKind Kind => SyntaxKind.NameType;

        public SyntaxToken Identifier { get; }

        #endregion

        #region Constructors

        public NameTypeSyntax(SyntaxTree syntaxTree, SyntaxToken identifier) : base(syntaxTree)
        {
            Identifier = identifier;
        }

        #endregion

    }
}
