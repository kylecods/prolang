using System.Collections.Immutable;

namespace ProLang.Syntax
{
    internal sealed class HtmlProLangBlockStatementSyntax : StatementSyntax
    {

        #region Properties

        public SyntaxToken OpenToken { get; }

        public ImmutableArray<StatementSyntax> Statements { get; }

        public SyntaxToken CloseToken { get; }

        public override SyntaxKind Kind => SyntaxKind.ProLangBlockStatement;

        #endregion

        #region Constructors

        public HtmlProLangBlockStatementSyntax(SyntaxTree syntaxTree, SyntaxToken openToken, ImmutableArray<StatementSyntax> statements, SyntaxToken closeToken)
         : base(syntaxTree)
        {
            OpenToken = openToken;
            Statements = statements;
            CloseToken = closeToken;
        }

        #endregion

    }
}
