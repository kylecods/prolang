namespace ProLang.Syntax
{
    internal sealed class IfStatementSyntax : StatementSyntax
    {

        #region Properties

        public override SyntaxKind Kind => SyntaxKind.IfStatement;

        public SyntaxToken IfKeyword { get; }

        public SyntaxToken OpenToken { get; }

        public ExpressionSyntax Condition { get; }

        public SyntaxToken CloseToken { get; }

        public StatementSyntax Statement { get; }

        public ElseIfClauseSyntax? ElseIf { get; }

        public ElseClauseSyntax? Else { get; }

        #endregion

        #region Constructors

        public IfStatementSyntax(SyntaxTree syntaxTree, SyntaxToken ifKeyword, SyntaxToken openToken, ExpressionSyntax condition, SyntaxToken closeToken, StatementSyntax statement, ElseIfClauseSyntax? elseIf, ElseClauseSyntax? @else)
         : base(syntaxTree)
        {
            IfKeyword = ifKeyword;
            OpenToken = openToken;
            Condition = condition;
            CloseToken = closeToken;
            Statement = statement;
            ElseIf = elseIf;
            Else = @else;
        }

        #endregion

    }
}
