using System.Collections.Immutable;

using ProLang.Syntax;

namespace ProLang.Syntax
{
    internal sealed class StructCreationExpressionSyntax : ExpressionSyntax
    {

        #region Properties

        public SyntaxToken TypeName { get; }

        public ImmutableArray<TypeSyntax> TypeArguments { get; }

        public SyntaxToken OpenCurlyToken { get; }

        public ImmutableArray<FieldInitializerSyntax> Initializers { get; }

        public SyntaxToken CloseCurlyToken { get; }

        public override SyntaxKind Kind => SyntaxKind.StructCreationExpression;

        #endregion

        #region Constructors

        public StructCreationExpressionSyntax(SyntaxTree syntaxTree, SyntaxToken typeName,
            ImmutableArray<TypeSyntax> typeArguments,
            SyntaxToken openCurlyToken, ImmutableArray<FieldInitializerSyntax> initializers,
            SyntaxToken closeCurlyToken) : base(syntaxTree)
        {
            TypeName = typeName;
            TypeArguments = typeArguments;
            OpenCurlyToken = openCurlyToken;
            Initializers = initializers;
            CloseCurlyToken = closeCurlyToken;
        }

        #endregion

    }

    internal sealed class FieldInitializerSyntax : SyntaxNode
    {

        #region Properties

        public SyntaxToken FieldName { get; }

        public SyntaxToken ColonToken { get; }

        public ExpressionSyntax Expression { get; }

        public override SyntaxKind Kind => SyntaxKind.FieldInitializer;

        #endregion

        #region Constructors

        public FieldInitializerSyntax(SyntaxTree syntaxTree, SyntaxToken fieldName, SyntaxToken colonToken, ExpressionSyntax expression) : base(syntaxTree)
        {
            FieldName = fieldName;
            ColonToken = colonToken;
            Expression = expression;
        }

        #endregion

    }
}
