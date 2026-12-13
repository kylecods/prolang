namespace ProLang.Syntax
{
    internal sealed class GlobalStatementSyntax : DeclarationSyntax
    {

        #region Properties

        public StatementSyntax Statement { get; }

        public override SyntaxKind Kind => SyntaxKind.GlobalStatement;

        #endregion

        #region Constructors

        public GlobalStatementSyntax(SyntaxTree syntaxTree, StatementSyntax statement) : base(syntaxTree)
        {
            Statement = statement;
        }

        #endregion

    }
}
