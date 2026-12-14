using System.Collections.Immutable;

namespace ProLang.Syntax
{
    /// <summary>
    /// A raw pointer type, <c>*T</c> (read-only) or <c>*mut T</c> (mutable).
    /// </summary>
    /// <remarks>
    /// Properties are declared in source order so <see cref="SyntaxNode.GetChildren"/> computes the exact span.
    /// </remarks>
    public sealed class PointerTypeSyntax : TypeSyntax
    {

        #region Properties

        public SyntaxToken StarToken { get; }

        public SyntaxToken? MutKeyword { get; }

        public TypeSyntax ElementType { get; }

        public bool IsMutable => MutKeyword is not null;

        public override SyntaxKind Kind => SyntaxKind.PointerType;

        #endregion

        #region Constructors

        public PointerTypeSyntax(
            SyntaxTree syntaxTree,
            SyntaxToken starToken,
            SyntaxToken? mutKeyword,
            TypeSyntax elementType)
            : base(syntaxTree)
        {
            ArgumentNullException.ThrowIfNull(starToken);
            ArgumentNullException.ThrowIfNull(elementType);

            StarToken = starToken;
            MutKeyword = mutKeyword;
            ElementType = elementType;
        }

        #endregion

    }

    /// <summary>
    /// An address-of expression, <c>&amp;expr</c> (produces <c>*T</c>) or <c>&amp;mut expr</c> (produces <c>*mut T</c>).
    /// </summary>
    internal sealed class AddressOfExpressionSyntax : ExpressionSyntax
    {

        #region Properties

        public SyntaxToken AmpersandToken { get; }

        public SyntaxToken? MutKeyword { get; }

        public ExpressionSyntax Operand { get; }

        public bool IsMutable => MutKeyword is not null;

        public override SyntaxKind Kind => SyntaxKind.AddressOfExpression;

        #endregion

        #region Constructors

        public AddressOfExpressionSyntax(
            SyntaxTree syntaxTree,
            SyntaxToken ampersandToken,
            SyntaxToken? mutKeyword,
            ExpressionSyntax operand)
            : base(syntaxTree)
        {
            AmpersandToken = ampersandToken;
            MutKeyword = mutKeyword;
            Operand = operand;
        }

        #endregion

    }

    /// <summary>
    /// A raw pointer dereference expression, supporting both Silk-style postfix <c>p.*</c> and prefix <c>*p</c>.
    /// </summary>
    internal sealed class DereferenceExpressionSyntax : ExpressionSyntax
    {

        #region Properties

        public ExpressionSyntax Operand { get; }

        public SyntaxToken? DotToken { get; }

        public SyntaxToken StarToken { get; }

        public bool IsPostfix => DotToken is not null;

        public override SyntaxKind Kind => SyntaxKind.DereferenceExpression;

        #endregion

        #region Constructors

        public DereferenceExpressionSyntax(
            SyntaxTree syntaxTree,
            ExpressionSyntax operand,
            SyntaxToken? dotToken,
            SyntaxToken starToken)
            : base(syntaxTree)
        {
            Operand = operand;
            DotToken = dotToken;
            StarToken = starToken;
        }

        #endregion

    }

    /// <summary>
    /// An inline assembly block or call statement: <c>asm { "sync", "nop" }</c> or <c>asm("nop")</c>.
    /// </summary>
    public sealed class AsmStatementSyntax : StatementSyntax
    {

        #region Properties

        public SyntaxToken AsmKeyword { get; }

        public SyntaxToken OpenDelimiter { get; }

        public ImmutableArray<SyntaxToken> Instructions { get; }

        public SyntaxToken CloseDelimiter { get; }

        public override SyntaxKind Kind => SyntaxKind.AsmStatement;

        #endregion

        #region Constructors

        public AsmStatementSyntax(
            SyntaxTree syntaxTree,
            SyntaxToken asmKeyword,
            SyntaxToken openDelimiter,
            ImmutableArray<SyntaxToken> instructions,
            SyntaxToken closeDelimiter)
            : base(syntaxTree)
        {
            ArgumentNullException.ThrowIfNull(asmKeyword);
            ArgumentNullException.ThrowIfNull(openDelimiter);
            ArgumentNullException.ThrowIfNull(closeDelimiter);

            AsmKeyword = asmKeyword;
            OpenDelimiter = openDelimiter;
            Instructions = instructions.IsDefault ? ImmutableArray<SyntaxToken>.Empty : instructions;
            CloseDelimiter = closeDelimiter;
        }

        #endregion

    }
}
