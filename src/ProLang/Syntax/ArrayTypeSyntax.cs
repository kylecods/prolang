namespace ProLang.Syntax
{
    public sealed class ArrayTypeSyntax : TypeSyntax
    {

        #region Properties

        public override SyntaxKind Kind => SyntaxKind.ArrayType;

        public TypeSyntax ElementType { get; }

        public SyntaxToken OpenBracket { get; }

        public SyntaxToken CloseBracket { get; }

        #endregion

        #region Constructors

        public ArrayTypeSyntax(SyntaxTree syntaxTree, TypeSyntax elementType, SyntaxToken openBracket, SyntaxToken closeBracket) : base(syntaxTree)
        {
            ElementType = elementType;
            OpenBracket = openBracket;
            CloseBracket = closeBracket;
        }

        #endregion

    }
}
