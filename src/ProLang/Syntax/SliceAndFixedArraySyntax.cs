namespace ProLang.Syntax
{
    /// <summary>
    /// A Silk-style fixed-size inline array type, <c>[T; N]</c>, where <c>N</c> is a compile-time constant length.
    /// </summary>
    /// <remarks>
    /// Properties are declared in source order so <see cref="SyntaxNode.GetChildren"/> computes the exact span.
    /// </remarks>
    public sealed class FixedArrayTypeSyntax : TypeSyntax
    {

        #region Properties

        public SyntaxToken OpenBracketToken { get; }

        public TypeSyntax ElementType { get; }

        public SyntaxToken SemiColonToken { get; }

        public SyntaxNode LengthExpressionNode => LengthExpression;

        public SyntaxToken CloseBracketToken { get; }

        public override SyntaxKind Kind => SyntaxKind.FixedArrayType;

        internal ExpressionSyntax LengthExpression { get; }

        #endregion

        #region Constructors

        internal FixedArrayTypeSyntax(
            SyntaxTree syntaxTree,
            SyntaxToken openBracketToken,
            TypeSyntax elementType,
            SyntaxToken semiColonToken,
            ExpressionSyntax lengthExpression,
            SyntaxToken closeBracketToken)
            : base(syntaxTree)
        {
            ArgumentNullException.ThrowIfNull(openBracketToken);
            ArgumentNullException.ThrowIfNull(elementType);
            ArgumentNullException.ThrowIfNull(semiColonToken);
            ArgumentNullException.ThrowIfNull(lengthExpression);
            ArgumentNullException.ThrowIfNull(closeBracketToken);

            OpenBracketToken = openBracketToken;
            ElementType = elementType;
            SemiColonToken = semiColonToken;
            LengthExpression = lengthExpression;
            CloseBracketToken = closeBracketToken;
        }

        #endregion

    }

    /// <summary>
    /// A Silk-style slice view type, <c>[T]</c> (read-only) or <c>mut [T]</c> (mutable).
    /// </summary>
    /// <remarks>
    /// Properties are declared in source order so <see cref="SyntaxNode.GetChildren"/> computes the exact span.
    /// </remarks>
    public sealed class SliceTypeSyntax : TypeSyntax
    {

        #region Properties

        public SyntaxToken? MutKeyword { get; }

        public SyntaxToken OpenBracketToken { get; }

        public TypeSyntax ElementType { get; }

        public SyntaxToken CloseBracketToken { get; }

        public bool IsMutable => MutKeyword is not null;

        public override SyntaxKind Kind => SyntaxKind.SliceType;

        #endregion

        #region Constructors

        public SliceTypeSyntax(
            SyntaxTree syntaxTree,
            SyntaxToken? mutKeyword,
            SyntaxToken openBracketToken,
            TypeSyntax elementType,
            SyntaxToken closeBracketToken)
            : base(syntaxTree)
        {
            ArgumentNullException.ThrowIfNull(openBracketToken);
            ArgumentNullException.ThrowIfNull(elementType);
            ArgumentNullException.ThrowIfNull(closeBracketToken);

            MutKeyword = mutKeyword;
            OpenBracketToken = openBracketToken;
            ElementType = elementType;
            CloseBracketToken = closeBracketToken;
        }

        #endregion

    }

    /// <summary>
    /// A fixed-array repeat initializer expression, <c>[value; count]</c>.
    /// </summary>
    internal sealed class ArrayRepeatExpressionSyntax : ExpressionSyntax
    {

        #region Properties

        public SyntaxToken LeftBracketToken { get; }

        public ExpressionSyntax ValueExpression { get; }

        public SyntaxToken SemiColonToken { get; }

        public ExpressionSyntax CountExpression { get; }

        public SyntaxToken RightBracketToken { get; }

        public override SyntaxKind Kind => SyntaxKind.ArrayRepeatExpression;

        #endregion

        #region Constructors

        public ArrayRepeatExpressionSyntax(
            SyntaxTree syntaxTree,
            SyntaxToken leftBracketToken,
            ExpressionSyntax valueExpression,
            SyntaxToken semiColonToken,
            ExpressionSyntax countExpression,
            SyntaxToken rightBracketToken)
            : base(syntaxTree)
        {
            LeftBracketToken = leftBracketToken;
            ValueExpression = valueExpression;
            SemiColonToken = semiColonToken;
            CountExpression = countExpression;
            RightBracketToken = rightBracketToken;
        }

        #endregion

    }

    /// <summary>
    /// A sub-slice expression, <c>target[start..end]</c>, <c>target[..end]</c>, <c>target[start..]</c>, or <c>target[..]</c>.
    /// </summary>
    internal sealed class SliceExpressionSyntax : ExpressionSyntax
    {

        #region Properties

        public ExpressionSyntax Expression { get; }

        public SyntaxToken LeftBracketToken { get; }

        public ExpressionSyntax? StartExpression { get; }

        public SyntaxToken DotDotToken { get; }

        public ExpressionSyntax? EndExpression { get; }

        public SyntaxToken RightBracketToken { get; }

        public override SyntaxKind Kind => SyntaxKind.SliceExpression;

        #endregion

        #region Constructors

        public SliceExpressionSyntax(
            SyntaxTree syntaxTree,
            ExpressionSyntax expression,
            SyntaxToken leftBracketToken,
            ExpressionSyntax? startExpression,
            SyntaxToken dotDotToken,
            ExpressionSyntax? endExpression,
            SyntaxToken rightBracketToken)
            : base(syntaxTree)
        {
            Expression = expression;
            LeftBracketToken = leftBracketToken;
            StartExpression = startExpression;
            DotDotToken = dotDotToken;
            EndExpression = endExpression;
            RightBracketToken = rightBracketToken;
        }

        #endregion

    }
}
