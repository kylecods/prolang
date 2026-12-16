using System.Collections.Immutable;

namespace ProLang.Syntax
{
    /// <summary>
    /// A single <c>@[...]</c> attribute list attached to a declaration, field, enum member, or parameter.
    /// </summary>
    /// <remarks>
    /// Properties are declared in source order so <see cref="SyntaxNode.GetChildren"/> computes the exact span.
    /// </remarks>
    public sealed class AttributeListSyntax : SyntaxNode
    {

        #region Properties

        public SyntaxToken AtToken { get; }

        public SyntaxToken OpenBracketToken { get; }

        public SeparatedSyntaxList<AttributeSyntax> Attributes { get; }

        public SyntaxToken CloseBracketToken { get; }

        public override SyntaxKind Kind => SyntaxKind.AttributeList;

        #endregion

        #region Constructors

        public AttributeListSyntax(
            SyntaxTree syntaxTree,
            SyntaxToken atToken,
            SyntaxToken openBracketToken,
            SeparatedSyntaxList<AttributeSyntax> attributes,
            SyntaxToken closeBracketToken)
            : base(syntaxTree)
        {
            ArgumentNullException.ThrowIfNull(atToken);
            ArgumentNullException.ThrowIfNull(openBracketToken);
            ArgumentNullException.ThrowIfNull(attributes);
            ArgumentNullException.ThrowIfNull(closeBracketToken);

            AtToken = atToken;
            OpenBracketToken = openBracketToken;
            Attributes = attributes;
            CloseBracketToken = closeBracketToken;
        }

        #endregion

    }

    /// <summary>
    /// One attribute entry inside <c>@[...]</c>, such as <c>packed</c>, <c>align(16)</c>, or
    /// <c>extern(lib = "c", symbol = "puts")</c>.
    /// </summary>
    /// <remarks>
    /// Properties are declared in source order so <see cref="SyntaxNode.GetChildren"/> computes the exact span.
    /// </remarks>
    public sealed class AttributeSyntax : SyntaxNode
    {

        #region Properties

        public SyntaxToken Name { get; }

        public SyntaxToken? OpenParenthesisToken { get; }

        public SeparatedSyntaxList<AttributeArgumentSyntax> Arguments { get; }

        public SyntaxToken? CloseParenthesisToken { get; }

        public override SyntaxKind Kind => SyntaxKind.Attribute;

        #endregion

        #region Constructors

        public AttributeSyntax(
            SyntaxTree syntaxTree,
            SyntaxToken name,
            SyntaxToken? openParenthesisToken,
            SeparatedSyntaxList<AttributeArgumentSyntax> arguments,
            SyntaxToken? closeParenthesisToken)
            : base(syntaxTree)
        {
            ArgumentNullException.ThrowIfNull(name);
            ArgumentNullException.ThrowIfNull(arguments);

            Name = name;
            OpenParenthesisToken = openParenthesisToken;
            Arguments = arguments;
            CloseParenthesisToken = closeParenthesisToken;
        }

        #endregion

    }

    /// <summary>
    /// One positional or named argument inside an attribute argument list, such as <c>16</c> or <c>lib = "c"</c>.
    /// </summary>
    /// <remarks>
    /// <see cref="ExpressionNode"/> exposes the argument expression as a <see cref="SyntaxNode"/> so
    /// <see cref="SyntaxNode.GetChildren"/> includes it when computing spans even when <see cref="NameToken"/> is null.
    /// </remarks>
    public sealed class AttributeArgumentSyntax : SyntaxNode
    {

        #region Properties

        public SyntaxToken? NameToken { get; }

        public SyntaxToken? EqualsToken { get; }

        public SyntaxNode ExpressionNode => Expression;

        public override SyntaxKind Kind => SyntaxKind.AttributeArgument;

        internal ExpressionSyntax Expression { get; }

        #endregion

        #region Constructors

        internal AttributeArgumentSyntax(
            SyntaxTree syntaxTree,
            SyntaxToken? nameToken,
            SyntaxToken? equalsToken,
            ExpressionSyntax expression)
            : base(syntaxTree)
        {
            ArgumentNullException.ThrowIfNull(expression);

            NameToken = nameToken;
            EqualsToken = equalsToken;
            Expression = expression;
        }

        #endregion

    }
}
