using System.Collections.Immutable;

namespace ProLang.Syntax
{
    public abstract class StatementSyntax : SyntaxNode
    {

        #region Constructors

        protected StatementSyntax(SyntaxTree syntaxTree) : base(syntaxTree)
        {
        }

        #endregion

    }

    public sealed class FieldDeclarationSyntax : SyntaxNode
    {

        #region Properties

        public SyntaxToken Identifier { get; }

        public TypeClauseSyntax Type { get; }

        public override SyntaxKind Kind => SyntaxKind.FieldDeclaration;

        #endregion

        #region Constructors

        public FieldDeclarationSyntax(SyntaxTree syntaxTree, SyntaxToken identifier, TypeClauseSyntax type) : base(syntaxTree)
        {
            Identifier = identifier;
            Type = type;
        }

        #endregion

    }
}
