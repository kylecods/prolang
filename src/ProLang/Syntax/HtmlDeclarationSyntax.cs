using System.Collections.Immutable;

namespace ProLang.Syntax
{
    internal sealed class HtmlDeclarationSyntax : DeclarationSyntax
    {

        #region Properties

        public override SyntaxKind Kind => SyntaxKind.HtmlDeclaration;

        public ImmutableArray<HtmlStatementSyntax> HtmlStatements { get; }

        #endregion

        #region Constructors

        public HtmlDeclarationSyntax(SyntaxTree syntaxTree, ImmutableArray<HtmlStatementSyntax> htmlStatements) : base(syntaxTree)
        {
            HtmlStatements = htmlStatements;
        }

        #endregion

    }
}
