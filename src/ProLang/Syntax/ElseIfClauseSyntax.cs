namespace ProLang.Syntax
{
    internal class ElseIfClauseSyntax : SyntaxNode
    {

        #region Properties

        public override SyntaxKind Kind => SyntaxKind.ElseIfClause;

        public SyntaxToken ElIfKeyword { get; }

        public ExpressionSyntax Condition { get; }

        public StatementSyntax Body { get; }

        #endregion

        #region Constructors

        public ElseIfClauseSyntax(SyntaxTree syntaxTree, SyntaxToken elIfKeyword, ExpressionSyntax condition, StatementSyntax body) : base(syntaxTree)
        {
            ElIfKeyword = elIfKeyword;

            Condition = condition;

            Body = body;
        }

        #endregion

    }
}
