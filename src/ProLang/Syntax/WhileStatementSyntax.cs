namespace ProLang.Syntax
{
    internal sealed class WhileStatementSyntax : StatementSyntax
    {

        #region Properties

        public override SyntaxKind Kind => SyntaxKind.WhileStatement;

        public SyntaxToken WhileKeyword { get; }

        public SyntaxToken OpenToken { get; }

        public ExpressionSyntax Condition { get; }

        public SyntaxToken CloseToken { get; }

        public StatementSyntax Body { get; }

        #endregion

        #region Constructors

        public WhileStatementSyntax(SyntaxTree syntaxTree, SyntaxToken whileKeyword, SyntaxToken openToken, ExpressionSyntax condition, SyntaxToken closeToken, StatementSyntax body)
         : base(syntaxTree)
        {
            WhileKeyword = whileKeyword;
            OpenToken = openToken;
            Condition = condition;
            CloseToken = closeToken;
            Body = body;
        }

        #endregion

    }
}
