using System.Collections.Immutable;

namespace ProLang.Syntax
{
    public sealed class BlockStatementSyntax : StatementSyntax
    {

        #region Properties

        public override SyntaxKind Kind => SyntaxKind.BlockStatement;

        public SyntaxToken LeftCurly { get; }

        public ImmutableArray<StatementSyntax> Statements { get; }

        public SyntaxToken RightCurly { get; }

        #endregion

        #region Constructors

        public BlockStatementSyntax(SyntaxTree syntaxTree, SyntaxToken leftCurly, ImmutableArray<StatementSyntax> statements, SyntaxToken rightCurly)
        : base(syntaxTree)
        {
            LeftCurly = leftCurly;
            Statements = statements;
            RightCurly = rightCurly;
        }

        #endregion

    }
}
