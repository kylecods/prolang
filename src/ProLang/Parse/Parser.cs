using System.Collections.Immutable;

using ProLang.Syntax;
using ProLang.Text;

namespace ProLang.Parse
{
    public sealed class Parser
    {

        #region Fields

        private const int MaxNestingDepth = 256;

        private readonly DiagnosticBag _diagnostics = new();

        private int _nestingDepth;

        private bool _nestingLimitExceeded;

        private int _position;

        private readonly SyntaxTree _syntaxTree;

        private readonly SourceText _text;

        private readonly ImmutableArray<SyntaxToken> _tokens;

        #endregion

        #region Properties

        public DiagnosticBag Diagnostics => _diagnostics;

        private SyntaxToken Current => Peek(0);

        #endregion

        #region Constructors

        public Parser(SyntaxTree syntaxTree)
        {
            List<SyntaxToken> tokens = new List<SyntaxToken>(256);

            Lexer lexer = new Lexer(syntaxTree);

            SyntaxToken token;
            do
            {
                token = lexer.Lex();

                if (token.Kind != SyntaxKind.WhitespaceToken && token.Kind != SyntaxKind.BadToken)
                {
                    tokens.Add(token);
                }
            } while (token.Kind != SyntaxKind.EofToken);

            _tokens = tokens.ToImmutableArray();

            _syntaxTree = syntaxTree;

            _text = syntaxTree.Text;

            _diagnostics.AddRange(lexer.Diagnostics);

        }

        #endregion

        #region Public Methods

        public GlobalDeclarationSyntax ParseGlobalDeclaration()
        {
            ImmutableArray<DeclarationSyntax> declarations = ParseDeclarations();

            SyntaxToken eofToken = Match(SyntaxKind.EofToken);

            return new GlobalDeclarationSyntax(_syntaxTree, declarations, eofToken);
        }

        #endregion

        #region Private Methods

        // Converts trailing elif / else-if arms + final else into a nested IfStatementSyntax tree iteratively.
        private IfStatementSyntax BuildIfChain(
            SyntaxToken firstIfKeyword,
            SyntaxToken firstOpenParen,
            ExpressionSyntax firstCondition,
            SyntaxToken firstCloseParen,
            StatementSyntax firstBody,
            List<(bool IsElIf, SyntaxToken Keyword, SyntaxToken? IfKeyword, SyntaxToken? OpenParen, ExpressionSyntax Condition, SyntaxToken? CloseParen, StatementSyntax Body)> arms,
            ElseClauseSyntax? finalElse)
        {
            if (arms.Count == 0)
            {
                return new IfStatementSyntax(_syntaxTree, firstIfKeyword, firstOpenParen, firstCondition, firstCloseParen, firstBody, null, finalElse);
            }

            // Build from the back so no recursion is needed even for thousands of arms.
            ElseClauseSyntax? tailElse = finalElse;
            int idx = arms.Count - 1;

            while (idx >= 0)
            {
                var arm = arms[idx];
                if (idx == 0 && arm.IsElIf)
                {
                    ElseIfClauseSyntax topElIf = new ElseIfClauseSyntax(_syntaxTree, arm.Keyword, arm.Condition, arm.Body);
                    return new IfStatementSyntax(_syntaxTree, firstIfKeyword, firstOpenParen, firstCondition, firstCloseParen, firstBody, topElIf, tailElse);
                }

                SyntaxToken ifKw = arm.IfKeyword ?? new SyntaxToken(_syntaxTree, SyntaxKind.IfKeyword, arm.Keyword.Position, "if", null);
                SyntaxToken openParen = arm.OpenParen ?? new SyntaxToken(_syntaxTree, SyntaxKind.LeftParenthesisToken, arm.Keyword.Position, "(", null);
                SyntaxToken closeParen = arm.CloseParen ?? new SyntaxToken(_syntaxTree, SyntaxKind.RightParenthesisToken, arm.Keyword.Position, ")", null);

                IfStatementSyntax nestedIf = new IfStatementSyntax(
                    _syntaxTree,
                    ifKw,
                    openParen,
                    arm.Condition,
                    closeParen,
                    arm.Body,
                    null,
                    tailElse);

                SyntaxToken elseKw = arm.IsElIf
                    ? new SyntaxToken(_syntaxTree, SyntaxKind.ElseKeyword, 0, "else", null)
                    : arm.Keyword;
                SyntaxToken openBrace = new SyntaxToken(_syntaxTree, SyntaxKind.LeftCurlyToken, 0, "", null);
                SyntaxToken closeBrace = new SyntaxToken(_syntaxTree, SyntaxKind.RightCurlyToken, 0, "", null);
                BlockStatementSyntax wrapperBlock = new BlockStatementSyntax(
                    _syntaxTree,
                    openBrace,
                    ImmutableArray.Create<StatementSyntax>(nestedIf),
                    closeBrace);
                tailElse = new ElseClauseSyntax(_syntaxTree, elseKw, wrapperBlock);
                idx--;
            }

            return new IfStatementSyntax(_syntaxTree, firstIfKeyword, firstOpenParen, firstCondition, firstCloseParen, firstBody, null, tailElse);
        }

        private bool EnterNesting()
        {
            if (_nestingDepth >= MaxNestingDepth)
            {
                if (!_nestingLimitExceeded)
                {
                    _nestingLimitExceeded = true;
                    _diagnostics.ReportMaximumNestingDepthExceeded(Current.Location, MaxNestingDepth);
                    _position = _tokens.Length - 1;
                }

                return false;
            }

            _nestingDepth++;
            return true;
        }

        private void ExitNesting()
        {
            _nestingDepth--;
        }

        // Returns true if: after current identifier + '<', there is a balanced '>' followed by 'followedBy'
        private bool LookAheadGenericEnd(SyntaxKind followedBy, out int closeOffset) =>
            LookAheadGenericEnd(2, followedBy, out closeOffset);

        /// <param name="startOffset">
        /// First token inside the type-argument list. Two for a bare call (identifier, <c>&lt;</c>), three
        /// after an arrow (<c>-&gt;</c>, identifier, <c>&lt;</c>).
        /// </param>
        private bool LookAheadGenericEnd(int startOffset, SyntaxKind followedBy, out int closeOffset)
        {
            closeOffset = 0;
            int i = startOffset;
            int angleDepth = 1;
            int bracketDepth = 0;
            while (true)
            {
                SyntaxKind kind = Peek(i).Kind;
                if (kind == SyntaxKind.EofToken)
                {
                    return false;
                }

                if (kind == SyntaxKind.LeftBracketToken)
                {
                    bracketDepth++;
                }
                else if (kind == SyntaxKind.RightBracketToken)
                {
                    bracketDepth--;
                }
                else if (bracketDepth == 0 && kind == SyntaxKind.LessThanToken)
                {
                    angleDepth++;
                }
                else if (bracketDepth == 0 && kind == SyntaxKind.GreaterThanToken)
                {
                    angleDepth--;
                    if (angleDepth == 0)
                    {
                        closeOffset = i;
                        return Peek(i + 1).Kind == followedBy;
                    }
                }
                i++;
                if (i > 64)
                {
                    return false; // safety limit
                }
            }
        }

        private SyntaxToken Match(SyntaxKind kind)
        {
            if (Current.Kind == kind)
            {
                return NextToken();
            }

            if (!_nestingLimitExceeded)
            {
                _diagnostics.ReportUnexpectedToken(Current.Location, Current.Kind, kind);
            }

            return new SyntaxToken(_syntaxTree, kind, Current.Position, null!, null!);
        }

        private SyntaxToken NextToken()
        {
            SyntaxToken current = Current;
            _position++;

            return current;
        }

        private StatementSyntax ParseAsmStatement()
        {
            SyntaxToken asmKeyword = Match(SyntaxKind.AsmKeyword);
            SyntaxToken openDelimiter;
            SyntaxKind closeKind;

            if (Current.Kind == SyntaxKind.LeftParenthesisToken)
            {
                openDelimiter = Match(SyntaxKind.LeftParenthesisToken);
                closeKind = SyntaxKind.RightParenthesisToken;
            }
            else
            {
                openDelimiter = Match(SyntaxKind.LeftCurlyToken);
                closeKind = SyntaxKind.RightCurlyToken;
            }

            ImmutableArray<SyntaxToken>.Builder instructions = ImmutableArray.CreateBuilder<SyntaxToken>();

            while (Current.Kind != closeKind && Current.Kind != SyntaxKind.EofToken)
            {
                SyntaxToken startToken = Current;
                SyntaxToken line = Match(SyntaxKind.StringToken);
                instructions.Add(line);

                if (Current.Kind == SyntaxKind.CommaToken || Current.Kind == SyntaxKind.SemiColonToken)
                {
                    NextToken();
                }

                if (Current == startToken)
                {
                    NextToken();
                }
            }

            SyntaxToken closeDelimiter = Match(closeKind);

            return new AsmStatementSyntax(_syntaxTree, asmKeyword, openDelimiter, instructions.ToImmutable(), closeDelimiter);
        }

        private AttributeSyntax ParseAttribute()
        {
            SyntaxToken name = ParseAttributeNameToken();
            SyntaxToken? openParen = null;
            SeparatedSyntaxList<AttributeArgumentSyntax> arguments = new SeparatedSyntaxList<AttributeArgumentSyntax>(ImmutableArray<SyntaxNode>.Empty);
            SyntaxToken? closeParen = null;

            if (Current.Kind == SyntaxKind.LeftParenthesisToken)
            {
                openParen = Match(SyntaxKind.LeftParenthesisToken);
                arguments = ParseAttributeArguments();
                closeParen = Match(SyntaxKind.RightParenthesisToken);
            }

            return new AttributeSyntax(_syntaxTree, name, openParen, arguments, closeParen);
        }

        private AttributeArgumentSyntax ParseAttributeArgument()
        {
            SyntaxToken? nameToken = null;
            SyntaxToken? equalsToken = null;

            if ((Current.Kind == SyntaxKind.IdentifierToken || SyntaxFacts.IsKeyword(Current.Kind))
                && Peek(1).Kind == SyntaxKind.EqualsToken)
            {
                nameToken = NextToken();
                equalsToken = Match(SyntaxKind.EqualsToken);
            }

            ExpressionSyntax expression = ParseExpression();

            return new AttributeArgumentSyntax(_syntaxTree, nameToken, equalsToken, expression);
        }

        private SeparatedSyntaxList<AttributeArgumentSyntax> ParseAttributeArguments()
        {
            ImmutableArray<SyntaxNode>.Builder nodesAndSeparators = ImmutableArray.CreateBuilder<SyntaxNode>();

            while (Current.Kind != SyntaxKind.RightParenthesisToken && Current.Kind != SyntaxKind.EofToken)
            {
                SyntaxToken startToken = Current;
                AttributeArgumentSyntax argument = ParseAttributeArgument();
                nodesAndSeparators.Add(argument);

                if (Current.Kind == SyntaxKind.CommaToken)
                {
                    SyntaxToken comma = Match(SyntaxKind.CommaToken);
                    nodesAndSeparators.Add(comma);
                }
                else
                {
                    break;
                }

                if (Current == startToken)
                {
                    NextToken();
                }
            }

            return new SeparatedSyntaxList<AttributeArgumentSyntax>(nodesAndSeparators.ToImmutable());
        }

        private AttributeDeclarationSyntax ParseAttributeDeclaration(ImmutableArray<AttributeListSyntax> attributes)
        {
            SyntaxToken keyword = Match(SyntaxKind.AttributeKeyword);
            SyntaxToken identifier = Match(SyntaxKind.IdentifierToken);

            SyntaxToken? openParen = null;
            SeparatedSyntaxList<ParameterSyntax> parameters = new SeparatedSyntaxList<ParameterSyntax>(ImmutableArray<SyntaxNode>.Empty);
            SyntaxToken? closeParen = null;

            if (Current.Kind == SyntaxKind.LeftParenthesisToken)
            {
                openParen = Match(SyntaxKind.LeftParenthesisToken);
                parameters = ParseParameterList();
                closeParen = Match(SyntaxKind.RightParenthesisToken);
            }

            SyntaxToken? semicolon = Current.Kind == SyntaxKind.SemiColonToken
                ? Match(SyntaxKind.SemiColonToken)
                : null;

            return new AttributeDeclarationSyntax(
                _syntaxTree,
                attributes,
                keyword,
                identifier,
                openParen,
                parameters,
                closeParen,
                semicolon);
        }

        private AttributeListSyntax ParseAttributeList()
        {
            SyntaxToken atToken = Match(SyntaxKind.AtToken);
            SyntaxToken openBracket = Match(SyntaxKind.LeftBracketToken);
            ImmutableArray<SyntaxNode>.Builder nodesAndSeparators = ImmutableArray.CreateBuilder<SyntaxNode>();

            if (Current.Kind == SyntaxKind.RightBracketToken)
            {
                // Reject empty `@[]` cleanly by expecting an attribute name.
                AttributeSyntax missing = ParseAttribute();
                nodesAndSeparators.Add(missing);
            }
            else
            {
                while (Current.Kind != SyntaxKind.RightBracketToken && Current.Kind != SyntaxKind.EofToken)
                {
                    SyntaxToken startToken = Current;
                    AttributeSyntax attribute = ParseAttribute();
                    nodesAndSeparators.Add(attribute);

                    if (Current.Kind == SyntaxKind.CommaToken)
                    {
                        SyntaxToken comma = Match(SyntaxKind.CommaToken);
                        nodesAndSeparators.Add(comma);
                    }
                    else
                    {
                        break;
                    }

                    if (Current == startToken)
                    {
                        NextToken();
                    }
                }
            }

            SyntaxToken closeBracket = Match(SyntaxKind.RightBracketToken);

            return new AttributeListSyntax(
                _syntaxTree,
                atToken,
                openBracket,
                new SeparatedSyntaxList<AttributeSyntax>(nodesAndSeparators.ToImmutable()),
                closeBracket);
        }

        private ImmutableArray<AttributeListSyntax> ParseAttributeLists()
        {
            if (Current.Kind != SyntaxKind.AtToken)
            {
                return ImmutableArray<AttributeListSyntax>.Empty;
            }

            ImmutableArray<AttributeListSyntax>.Builder lists = ImmutableArray.CreateBuilder<AttributeListSyntax>();

            while (Current.Kind == SyntaxKind.AtToken)
            {
                lists.Add(ParseAttributeList());
            }

            return lists.ToImmutable();
        }

        private SyntaxToken ParseAttributeNameToken()
        {
            if (Current.Kind == SyntaxKind.IdentifierToken || SyntaxFacts.IsKeyword(Current.Kind))
            {
                return NextToken();
            }

            return Match(SyntaxKind.IdentifierToken);
        }

        private StatementSyntax ParseAnyStatement()
        {
            StatementSyntax statement = Current.Kind switch
            {
                SyntaxKind.LetKeyword => ParseVariableStatement(),
                SyntaxKind.LessThanToken => ParseHtmlStatement(),
                SyntaxKind.LeftCurlyToken => ParseBlockStatement(),
                SyntaxKind.IfKeyword => ParseIfStatement(),
                SyntaxKind.WhileKeyword => ParseWhileStatement(),
                SyntaxKind.ForKeyword => ParseForStatement(),
                SyntaxKind.ReturnKeyword => ParseReturnStatement(),
                SyntaxKind.AsmKeyword => ParseAsmStatement(),
                _ => ParseExpressionStatement()
            };

            return statement;
        }

        /// <summary>
        /// One argument, either positional or written as <c>name: value</c>.
        /// </summary>
        /// <remarks>
        /// An identifier followed by a colon is unambiguous in argument position: the only other place a
        /// colon appears in an expression is a map literal, and that is always inside braces.
        /// </remarks>
        private ExpressionSyntax ParseArgument()
        {
            if (Current.Kind == SyntaxKind.IdentifierToken && Peek(1).Kind == SyntaxKind.ColonToken)
            {
                SyntaxToken identifier = Match(SyntaxKind.IdentifierToken);
                SyntaxToken colon = Match(SyntaxKind.ColonToken);
                ExpressionSyntax value = ParseExpression();

                return new NamedArgumentSyntax(_syntaxTree, identifier, colon, value);
            }

            return ParseExpression();
        }

        private SeparatedSyntaxList<ExpressionSyntax> ParseArguments()
        {
            ImmutableArray<SyntaxNode>.Builder nodesAndSeparators = ImmutableArray.CreateBuilder<SyntaxNode>();

            bool parseNextArgument = true;

            while (parseNextArgument && Current.Kind != SyntaxKind.RightParenthesisToken && Current.Kind != SyntaxKind.EofToken)
            {
                ExpressionSyntax expression = ParseArgument();
                nodesAndSeparators.Add(expression);

                if (Current.Kind == SyntaxKind.CommaToken)
                {
                    SyntaxToken comma = Match(SyntaxKind.CommaToken);
                    nodesAndSeparators.Add(comma);
                }
                else
                {
                    parseNextArgument = false;
                }

            }

            return new SeparatedSyntaxList<ExpressionSyntax>(nodesAndSeparators.ToImmutable());
        }

        private SeparatedSyntaxList<ExpressionSyntax> ParseArrayElements()
        {
            ImmutableArray<SyntaxNode>.Builder nodesAndSeparators = ImmutableArray.CreateBuilder<SyntaxNode>();

            bool parseNextElement = true;

            while (parseNextElement && Current.Kind != SyntaxKind.RightBracketToken && Current.Kind != SyntaxKind.EofToken)
            {
                ExpressionSyntax expression = ParseExpression();
                nodesAndSeparators.Add(expression);

                if (Current.Kind == SyntaxKind.CommaToken)
                {
                    SyntaxToken comma = Match(SyntaxKind.CommaToken);
                    nodesAndSeparators.Add(comma);
                }
                else
                {
                    parseNextElement = false;
                }
            }

            return new SeparatedSyntaxList<ExpressionSyntax>(nodesAndSeparators.ToImmutable());
        }

        private ExpressionSyntax ParseArrayLiteral()
        {
            SyntaxToken leftBracket = Match(SyntaxKind.LeftBracketToken);

            if (Current.Kind == SyntaxKind.RightBracketToken)
            {
                SyntaxToken emptyRightBracket = Match(SyntaxKind.RightBracketToken);
                return new ArrayExpressionSyntax(
                    _syntaxTree,
                    leftBracket,
                    new SeparatedSyntaxList<ExpressionSyntax>(ImmutableArray<SyntaxNode>.Empty),
                    emptyRightBracket);
            }

            ExpressionSyntax first = ParseExpression();

            // Repeat initializer: `[value; count]`
            if (Current.Kind == SyntaxKind.SemiColonToken)
            {
                SyntaxToken semiColon = Match(SyntaxKind.SemiColonToken);
                ExpressionSyntax count = ParseExpression();
                SyntaxToken repeatRightBracket = Match(SyntaxKind.RightBracketToken);

                return new ArrayRepeatExpressionSyntax(_syntaxTree, leftBracket, first, semiColon, count, repeatRightBracket);
            }

            ImmutableArray<SyntaxNode>.Builder nodesAndSeparators = ImmutableArray.CreateBuilder<SyntaxNode>();
            nodesAndSeparators.Add(first);

            while (Current.Kind == SyntaxKind.CommaToken)
            {
                SyntaxToken comma = Match(SyntaxKind.CommaToken);
                nodesAndSeparators.Add(comma);

                if (Current.Kind == SyntaxKind.RightBracketToken || Current.Kind == SyntaxKind.EofToken)
                {
                    break;
                }

                nodesAndSeparators.Add(ParseExpression());
            }

            SyntaxToken rightBracket = Match(SyntaxKind.RightBracketToken);

            return new ArrayExpressionSyntax(
                _syntaxTree,
                leftBracket,
                new SeparatedSyntaxList<ExpressionSyntax>(nodesAndSeparators.ToImmutable()),
                rightBracket);
        }

        private TypeSyntax ParseArraySuffix(TypeSyntax baseType)
        {
            TypeSyntax type = baseType;
            while (Current.Kind == SyntaxKind.LeftBracketToken)
            {
                SyntaxToken openBracket = Match(SyntaxKind.LeftBracketToken);
                SyntaxToken closeBracket = Match(SyntaxKind.RightBracketToken);
                type = new ArrayTypeSyntax(_syntaxTree, type, openBracket, closeBracket);
            }

            return type;
        }

        private ExpressionSyntax ParseAssignmentExpression()
        {
            ExpressionSyntax left = ParseBinaryExpression();

            if (Current.Kind == SyntaxKind.EqualsToken ||
                Current.Kind == SyntaxKind.PlusEqualsToken ||
                Current.Kind == SyntaxKind.MinusEqualsToken ||
                Current.Kind == SyntaxKind.StarEqualsToken ||
                Current.Kind == SyntaxKind.SlashEqualsToken)
            {
                SyntaxToken operatorToken = NextToken();
                if (!EnterNesting())
                {
                    return left;
                }

                try
                {
                    ExpressionSyntax right = ParseAssignmentExpression();
                    return new AssignmentExpressionSyntax(_syntaxTree, left, operatorToken, right);
                }
                finally
                {
                    ExitNesting();
                }
            }

            return left;
        }

        private ExpressionSyntax ParseBinaryExpression(int parentPrecedence = 0)
        {
            ExpressionSyntax left;

            if (Current.Kind == SyntaxKind.AmpersandToken && 10 >= parentPrecedence)
            {
                SyntaxToken ampersand = Match(SyntaxKind.AmpersandToken);
                SyntaxToken? mutKeyword = Current.Kind == SyntaxKind.MutKeyword ? Match(SyntaxKind.MutKeyword) : null;
                if (!EnterNesting())
                {
                    return new LiteralExpressionSyntax(_syntaxTree, new SyntaxToken(_syntaxTree, SyntaxKind.NumberToken, ampersand.Position, "0", 0));
                }

                try
                {
                    ExpressionSyntax operand = ParseBinaryExpression(10);
                    left = new AddressOfExpressionSyntax(_syntaxTree, ampersand, mutKeyword, operand);
                }
                finally
                {
                    ExitNesting();
                }
            }
            else if (Current.Kind == SyntaxKind.StarToken && 10 >= parentPrecedence)
            {
                SyntaxToken starToken = Match(SyntaxKind.StarToken);
                if (!EnterNesting())
                {
                    return new LiteralExpressionSyntax(_syntaxTree, new SyntaxToken(_syntaxTree, SyntaxKind.NumberToken, starToken.Position, "0", 0));
                }

                try
                {
                    ExpressionSyntax operand = ParseBinaryExpression(10);
                    left = new DereferenceExpressionSyntax(_syntaxTree, operand, null, starToken);
                }
                finally
                {
                    ExitNesting();
                }
            }
            else
            {
                int unaryOperator = Current.Kind.GetUnaryOperatorPrecedence();

                if (unaryOperator != 0 && unaryOperator >= parentPrecedence)
                {
                    SyntaxToken operatorToken = NextToken();
                    if (!EnterNesting())
                    {
                        return new LiteralExpressionSyntax(_syntaxTree, new SyntaxToken(_syntaxTree, SyntaxKind.NumberToken, operatorToken.Position, "0", 0));
                    }

                    try
                    {
                        ExpressionSyntax operand = ParseBinaryExpression(unaryOperator);
                        left = new UnaryExpressionSyntax(_syntaxTree, operatorToken, operand);
                    }
                    finally
                    {
                        ExitNesting();
                    }
                }
                else
                {
                    left = ParsePrimaryExpression();
                }
            }

            while (true)
            {
                // Check for cast expression (as operator has high precedence)
                if (Current.Kind == SyntaxKind.AsKeyword)
                {
                    SyntaxToken asKeyword = NextToken();
                    TypeSyntax typeSyntax = ParseTypeSyntax();
                    TypeClauseSyntax targetType = new TypeClauseSyntax(_syntaxTree, null!, typeSyntax);
                    left = new CastExpressionSyntax(_syntaxTree, left, asKeyword, targetType);
                }
                else
                {
                    int precedence = Current.Kind.GetBinaryOperatorPrecedence();
                    if (precedence == 0 || precedence <= parentPrecedence)
                    {
                        break;
                    }

                    SyntaxToken operatorToken = NextToken();
                    ExpressionSyntax right = ParseBinaryExpression(precedence);

                    left = new BinaryExpressionSyntax(_syntaxTree, left, operatorToken, right);
                }
            }

            return left;
        }

        private StatementSyntax ParseBlockStatement()
        {
            SyntaxToken openCurlyToken = Match(SyntaxKind.LeftCurlyToken);

            if (!EnterNesting())
            {
                SyntaxToken missingClose = new SyntaxToken(_syntaxTree, SyntaxKind.RightCurlyToken, openCurlyToken.Position, "}", null);
                return new BlockStatementSyntax(_syntaxTree, openCurlyToken, ImmutableArray<StatementSyntax>.Empty, missingClose);
            }

            try
            {
                ImmutableArray<StatementSyntax>.Builder proLangStatements = ImmutableArray.CreateBuilder<StatementSyntax>();

                while (Current.Kind != SyntaxKind.EofToken && Current.Kind != SyntaxKind.RightCurlyToken)
                {
                    SyntaxToken startToken = Current;

                    StatementSyntax proLangStatement = ParseProLangStatement();

                    proLangStatements.Add(proLangStatement);

                    if (Current == startToken)
                    {
                        NextToken();
                    }

                }

                SyntaxToken closeCurlyToken = Match(SyntaxKind.RightCurlyToken);

                return new BlockStatementSyntax(_syntaxTree, openCurlyToken, proLangStatements.ToImmutable(), closeCurlyToken);
            }
            finally
            {
                ExitNesting();
            }
        }

        private ExpressionSyntax ParseBooleanLiteral()
        {
            bool isTrue = Current.Kind == SyntaxKind.TrueKeyword;

            SyntaxToken keywordToken = isTrue ? Match(SyntaxKind.TrueKeyword) : Match(SyntaxKind.FalseKeyword);

            return new LiteralExpressionSyntax(_syntaxTree, keywordToken, isTrue);
        }

        private StatementSyntax ParseBreakStatement()
        {
            SyntaxToken keyword = Match(SyntaxKind.BreakKeyword);

            return new BreakStatementSyntax(_syntaxTree, keyword);
        }

        private ExpressionSyntax ParseCallExpression()
        {
            SyntaxToken identifier = Match(SyntaxKind.IdentifierToken);

            ImmutableArray<TypeSyntax> typeArguments = ImmutableArray<TypeSyntax>.Empty;
            if (Current.Kind == SyntaxKind.LessThanToken)
            {
                Match(SyntaxKind.LessThanToken);
                typeArguments = ParseTypeArgumentList();
                Match(SyntaxKind.GreaterThanToken);
            }

            SyntaxToken openParenthesisToken = Match(SyntaxKind.LeftParenthesisToken);
            SeparatedSyntaxList<ExpressionSyntax> arguments = ParseArguments();
            SyntaxToken closeParenthesisToken = Match(SyntaxKind.RightParenthesisToken);

            return new CallExpressionSyntax(_syntaxTree, identifier, typeArguments, openParenthesisToken, arguments, closeParenthesisToken);
        }

        private ExpressionSyntax ParseCharLiteral()
        {
            SyntaxToken charToken = Match(SyntaxKind.CharToken);

            return new LiteralExpressionSyntax(_syntaxTree, charToken);
        }

        private StatementSyntax ParseContinueStatement()
        {
            SyntaxToken keyword = Match(SyntaxKind.ContinueKeyword);

            return new ContinueStatementSyntax(_syntaxTree, keyword);
        }

        private DeclarationSyntax ParseDeclaration()
        {
            ImmutableArray<AttributeListSyntax> attributes = ParseAttributeLists();

            if (Current.Kind == SyntaxKind.ExternKeyword || Current.Kind == SyntaxKind.FunctionKeyword)
            {
                return ParseFunctionDeclaration(attributes);
            }

            if (Current.Kind == SyntaxKind.StructKeyword || Current.Kind == SyntaxKind.ClassKeyword)
            {
                return ParseStructDeclaration(attributes);
            }

            if (Current.Kind == SyntaxKind.ImpKeyword)
            {
                return ParseImpDeclaration(attributes);
            }

            if (Current.Kind == SyntaxKind.EnumKeyword)
            {
                return ParseEnumDeclaration(attributes);
            }

            if (Current.Kind == SyntaxKind.GlobalKeyword)
            {
                return ParseGlobalVariableDeclaration(attributes);
            }

            if (Current.Kind == SyntaxKind.AttributeKeyword)
            {
                return ParseAttributeDeclaration(attributes);
            }

            if (attributes.Length > 0)
            {
                _diagnostics.ReportAttributeNotValidOnDeclaration(attributes[0].Location, Current.Text);
            }

            if (Current.Kind == SyntaxKind.ImportKeyword)
            {
                return ParseImportDeclaration();
            }

            if (Current.Kind == SyntaxKind.LessThanToken)
            {
                return ParseHtmlDeclaration();
            }

            return ParseGlobalStatement();
        }

        private ImmutableArray<DeclarationSyntax> ParseDeclarations()
        {
            ImmutableArray<DeclarationSyntax>.Builder statements = ImmutableArray.CreateBuilder<DeclarationSyntax>();

            while (Current.Kind != SyntaxKind.EofToken)
            {
                SyntaxToken startToken = Current;

                DeclarationSyntax statement = ParseDeclaration();

                statements.Add(statement);

                if (Current == startToken)
                {
                    NextToken();
                }
            }

            return statements.ToImmutable();
        }

        private ElseIfClauseSyntax? ParseElIfClause()
        {
            if (Current.Kind != SyntaxKind.ElIfKeyword)
            {
                return null;
            }

            SyntaxToken elseIfKeyword = Match(SyntaxKind.ElIfKeyword);

            ExpressionSyntax condition = ParseExpression();

            StatementSyntax blockStatement = ParseBlockStatement();

            return new ElseIfClauseSyntax(_syntaxTree, elseIfKeyword, condition, blockStatement);
        }

        private ElseClauseSyntax? ParseElseClause()
        {
            if (Current.Kind != SyntaxKind.ElseKeyword)
            {
                return null;
            }

            SyntaxToken elseKeyword = Match(SyntaxKind.ElseKeyword);

            // Support "else if" as syntactic sugar for "else { if ... }"
            if (Current.Kind == SyntaxKind.IfKeyword)
            {
                StatementSyntax ifStatement = ParseIfStatement();
                ImmutableArray<StatementSyntax> statements = ImmutableArray.Create<StatementSyntax>(ifStatement);

                // Create synthetic tokens for the block wrapper
                SyntaxToken openBrace = new SyntaxToken(_syntaxTree, SyntaxKind.LeftCurlyToken, 0, "", null);
                SyntaxToken closeBrace = new SyntaxToken(_syntaxTree, SyntaxKind.RightCurlyToken, 0, "", null);

                BlockStatementSyntax blockStatement = new BlockStatementSyntax(_syntaxTree, openBrace, statements, closeBrace);
                return new ElseClauseSyntax(_syntaxTree, elseKeyword, blockStatement);
            }

            StatementSyntax regularBlock = ParseBlockStatement();

            return new ElseClauseSyntax(_syntaxTree, elseKeyword, regularBlock);
        }

        private EnumDeclarationSyntax ParseEnumDeclaration(ImmutableArray<AttributeListSyntax> attributes = default)
        {
            SyntaxToken enumKeyword = Match(SyntaxKind.EnumKeyword);
            SyntaxToken identifier = Match(SyntaxKind.IdentifierToken);
            SyntaxToken openCurlyToken = Match(SyntaxKind.LeftCurlyToken);

            ImmutableArray<EnumMemberSyntax>.Builder members = ImmutableArray.CreateBuilder<EnumMemberSyntax>();

            while (Current.Kind != SyntaxKind.RightCurlyToken && Current.Kind != SyntaxKind.EofToken)
            {
                SyntaxToken startToken = Current;
                ImmutableArray<AttributeListSyntax> memberAttributes = ParseAttributeLists();
                SyntaxToken memberIdentifier = Match(SyntaxKind.IdentifierToken);

                SyntaxToken? equalsToken = null;
                ExpressionSyntax? initializer = null;

                if (Current.Kind == SyntaxKind.EqualsToken)
                {
                    equalsToken = Match(SyntaxKind.EqualsToken);
                    initializer = ParsePrimaryExpression();
                }

                // Accept commas or semicolons as member separators
                if (Current.Kind == SyntaxKind.CommaToken || Current.Kind == SyntaxKind.SemiColonToken)
                {
                    NextToken();
                }

                members.Add(new EnumMemberSyntax(_syntaxTree, memberIdentifier, equalsToken, initializer, memberAttributes));

                if (Current == startToken)
                {
                    NextToken();
                }
            }

            SyntaxToken closeCurlyToken = Match(SyntaxKind.RightCurlyToken);

            return new EnumDeclarationSyntax(_syntaxTree, enumKeyword, identifier, openCurlyToken, members.ToImmutable(), closeCurlyToken, attributes);
        }

        private ExpressionSyntax ParseExpression()
        {
            if (!EnterNesting())
            {
                return new LiteralExpressionSyntax(_syntaxTree, new SyntaxToken(_syntaxTree, SyntaxKind.NumberToken, Current.Position, "0", 0));
            }

            try
            {
                return ParseAssignmentExpression();
            }
            finally
            {
                ExitNesting();
            }
        }

        private StatementSyntax ParseExpressionStatement()
        {
            ExpressionSyntax expression = ParseExpression();

            return new ExpressionStatementSyntax(_syntaxTree, expression);
        }

        private StatementSyntax ParseForStatement()
        {
            SyntaxToken forKeyword = Match(SyntaxKind.ForKeyword);
            SyntaxToken openToken = Match(SyntaxKind.LeftParenthesisToken);

            SyntaxToken identifier;
            SyntaxToken equalToken;

            // Check if this is a variable declaration: for(let i = 0 to 10)
            if (Current.Kind == SyntaxKind.LetKeyword)
            {
                NextToken(); // consume 'let'
                identifier = Match(SyntaxKind.IdentifierToken);

                // Check for type annotation (optional): for(let i: int = 0 to 10)
                if (Current.Kind == SyntaxKind.ColonToken)
                {
                    NextToken(); // consume ':'
                    ParseTypeClause(); // parse and discard the type (we only care about the identifier)
                }

                equalToken = Match(SyntaxKind.EqualsToken);
            }
            else
            {
                // Original behavior: for(i = 0 to 10) where i is pre-declared
                identifier = Match(SyntaxKind.IdentifierToken);
                equalToken = Match(SyntaxKind.EqualsToken);
            }

            ExpressionSyntax lowerBound = ParseExpression();
            SyntaxToken toKeyword = Match(SyntaxKind.ToKeyword);
            ExpressionSyntax upBound = ParseExpression();
            SyntaxToken closeToken = Match(SyntaxKind.RightParenthesisToken);
            StatementSyntax body = ParseProLangStatement();

            return new ForStatementSyntax(_syntaxTree, forKeyword, openToken, identifier, equalToken, lowerBound, toKeyword, upBound, closeToken,
                body);
        }

        private DeclarationSyntax ParseFunctionDeclaration(ImmutableArray<AttributeListSyntax> attributes = default)
        {
            SyntaxToken? externKeyword = Current.Kind == SyntaxKind.ExternKeyword
                ? Match(SyntaxKind.ExternKeyword)
                : null;
            SyntaxToken functionKeyword = Match(SyntaxKind.FunctionKeyword);
            SyntaxToken identifier = Match(SyntaxKind.IdentifierToken);

            SyntaxToken? lessThanToken = null;
            SeparatedSyntaxList<SyntaxToken> typeParameters = new SeparatedSyntaxList<SyntaxToken>(ImmutableArray<SyntaxNode>.Empty);
            SyntaxToken? greaterThanToken = null;

            if (Current.Kind == SyntaxKind.LessThanToken)
            {
                lessThanToken = Match(SyntaxKind.LessThanToken);
                typeParameters = ParseTypeParameterList();
                greaterThanToken = Match(SyntaxKind.GreaterThanToken);
            }

            SyntaxToken openParenthesisToken = Match(SyntaxKind.LeftParenthesisToken);
            SeparatedSyntaxList<ParameterSyntax> parameters = ParseParameterList();
            SyntaxToken closeParenthesisToken = Match(SyntaxKind.RightParenthesisToken);
            TypeClauseSyntax? type = ParseOptionalTypeClause();

            BlockStatementSyntax? body = null;
            if (externKeyword is not null)
            {
                if (Current.Kind == SyntaxKind.SemiColonToken)
                {
                    NextToken();
                }
            }
            else
            {
                body = (BlockStatementSyntax)ParseBlockStatement();
            }

            return new FunctionDeclarationSyntax(_syntaxTree, functionKeyword, identifier,
                lessThanToken, typeParameters, greaterThanToken,
                openParenthesisToken, parameters, closeParenthesisToken, type, body, attributes, externKeyword);
        }

        /// <summary>
        /// Parses <c>func(T, U) : R</c>. The return clause is optional and means <c>void</c>.
        /// </summary>
        private TypeSyntax ParseFunctionType()
        {
            SyntaxToken functionKeyword = Match(SyntaxKind.FunctionKeyword);
            SyntaxToken openParenthesis = Match(SyntaxKind.LeftParenthesisToken);

            ImmutableArray<TypeSyntax>.Builder parameterTypes = ImmutableArray.CreateBuilder<TypeSyntax>();

            while (Current.Kind != SyntaxKind.RightParenthesisToken && Current.Kind != SyntaxKind.EofToken)
            {
                parameterTypes.Add(ParseTypeSyntax());

                if (Current.Kind == SyntaxKind.CommaToken)
                {
                    NextToken();
                }
                else
                {
                    break;
                }
            }

            SyntaxToken closeParenthesis = Match(SyntaxKind.RightParenthesisToken);
            TypeClauseSyntax? returnType = ParseOptionalTypeClause();

            return new FunctionTypeSyntax(_syntaxTree, functionKeyword, openParenthesis,
                parameterTypes.ToImmutable(), closeParenthesis, returnType);
        }

        private SeparatedSyntaxList<TypeSyntax> ParseGenericArguments()
        {
            ImmutableArray<SyntaxNode>.Builder nodesAndSeparators = ImmutableArray.CreateBuilder<SyntaxNode>();

            bool parseNextArgument = true;

            while (parseNextArgument && Current.Kind != SyntaxKind.GreaterThanToken && Current.Kind != SyntaxKind.EofToken)
            {
                TypeSyntax type = ParseTypeSyntax();
                nodesAndSeparators.Add(type);

                if (Current.Kind == SyntaxKind.CommaToken)
                {
                    SyntaxToken comma = Match(SyntaxKind.CommaToken);
                    nodesAndSeparators.Add(comma);
                }
                else
                {
                    parseNextArgument = false;
                }
            }

            return new SeparatedSyntaxList<TypeSyntax>(nodesAndSeparators.ToImmutable());
        }

        private GlobalStatementSyntax ParseGlobalStatement()
        {
            StatementSyntax statement = ParseProLangStatement();

            return new GlobalStatementSyntax(_syntaxTree, statement);
        }

        private GlobalVariableDeclarationSyntax ParseGlobalVariableDeclaration(ImmutableArray<AttributeListSyntax> attributes = default)
        {
            SyntaxToken globalKeyword = Match(SyntaxKind.GlobalKeyword);
            SyntaxToken identifier = Match(SyntaxKind.IdentifierToken);
            TypeClauseSyntax? typeClause = ParseOptionalTypeClause();
            SyntaxToken equalsToken = Match(SyntaxKind.EqualsToken);
            ExpressionSyntax expression = ParseExpression();

            return new GlobalVariableDeclarationSyntax(_syntaxTree, globalKeyword, identifier, typeClause, equalsToken, expression, attributes);
        }

        private HtmlDeclarationSyntax ParseHtmlDeclaration()
        {
            ImmutableArray<HtmlStatementSyntax>.Builder nodes = ImmutableArray.CreateBuilder<HtmlStatementSyntax>();

            while (Current.Kind != SyntaxKind.EofToken)
            {
                SyntaxToken startToken = Current;

                HtmlStatementSyntax statement = ParseHtmlStatement();

                nodes.Add(statement);

                if (Current == startToken)
                {
                    NextToken();
                }
            }

            return new HtmlDeclarationSyntax(_syntaxTree, nodes.ToImmutable());
        }

        private HtmlEndTagSyntax ParseHtmlEndTag()
        {
            SyntaxToken closeToken = Match(SyntaxKind.OpenAngleForwardSlashToken);
            SyntaxToken htmlKeyword = Match(SyntaxKind.IdentifierToken);
            SyntaxToken rightAngle = Match(SyntaxKind.GreaterThanToken);

            return new HtmlEndTagSyntax(_syntaxTree, closeToken, htmlKeyword, rightAngle);
        }

        private HtmlStartTagSyntax ParseHtmlStartTag()
        {
            SyntaxToken leftAngle = Match(SyntaxKind.LessThanToken);
            SyntaxToken htmlKeyword = Match(SyntaxKind.IdentifierToken);
            SyntaxToken rightAngle = Match(SyntaxKind.GreaterThanToken);

            return new HtmlStartTagSyntax(_syntaxTree, leftAngle, htmlKeyword, rightAngle);
        }

        private HtmlStatementSyntax ParseHtmlStatement()
        {
            HtmlStartTagSyntax htmlStartTag = ParseHtmlStartTag();

            ImmutableArray<StatementSyntax>.Builder statements = ImmutableArray.CreateBuilder<StatementSyntax>();

            while (Current.Kind != SyntaxKind.EofToken && Current.Kind != SyntaxKind.OpenAngleForwardSlashToken)
            {
                SyntaxToken startToken = Current;

                StatementSyntax statement = ParseProLangHtmlCompatibleStatement();

                statements.Add(statement);

                if (Current == startToken)
                {
                    NextToken();
                }
            }


            HtmlEndTagSyntax htmlEndTag = ParseHtmlEndTag();

            return new HtmlStatementSyntax(_syntaxTree, htmlStartTag, statements.ToImmutable(), htmlEndTag);
        }

        private StatementSyntax ParseIfStatement()
        {
            SyntaxToken ifKeyword = Match(SyntaxKind.IfKeyword);
            SyntaxToken openToken = Match(SyntaxKind.LeftParenthesisToken);
            ExpressionSyntax condition = ParseExpression();
            SyntaxToken closeToken = Match(SyntaxKind.RightParenthesisToken);
            StatementSyntax statement = ParseProLangStatement();// later we ll support html too

            // Collect ALL elif and else-if clauses iteratively so long chains never recurse.
            List<(bool IsElIf, SyntaxToken Keyword, SyntaxToken? IfKeyword, SyntaxToken? OpenParen, ExpressionSyntax Condition, SyntaxToken? CloseParen, StatementSyntax Body)> arms =
                new List<(bool, SyntaxToken, SyntaxToken?, SyntaxToken?, ExpressionSyntax, SyntaxToken?, StatementSyntax)>();

            while (!_nestingLimitExceeded)
            {
                if (Current.Kind == SyntaxKind.ElIfKeyword)
                {
                    SyntaxToken elifKw = Match(SyntaxKind.ElIfKeyword);
                    ExpressionSyntax elifCond = ParseExpression();
                    StatementSyntax elifBody = ParseBlockStatement();
                    arms.Add((true, elifKw, null, null, elifCond, null, elifBody));
                }
                else if (Current.Kind == SyntaxKind.ElseKeyword && Peek(1).Kind == SyntaxKind.IfKeyword)
                {
                    SyntaxToken elseKw = Match(SyntaxKind.ElseKeyword);
                    SyntaxToken armIfKw = Match(SyntaxKind.IfKeyword);
                    SyntaxToken armOpen = Match(SyntaxKind.LeftParenthesisToken);
                    ExpressionSyntax armCond = ParseExpression();
                    SyntaxToken armClose = Match(SyntaxKind.RightParenthesisToken);
                    StatementSyntax armBody = ParseProLangStatement();
                    arms.Add((false, elseKw, armIfKw, armOpen, armCond, armClose, armBody));
                }
                else
                {
                    break;
                }
            }

            ElseClauseSyntax? elseClause = ParseElseClause();

            return BuildIfChain(ifKeyword, openToken, condition, closeToken, statement, arms, elseClause);
        }

        /// <summary>
        /// Parses <c>imp Type { func ... }</c>.
        /// </summary>
        /// <remarks>
        /// Members go through <see cref="ParseFunctionDeclaration"/> unchanged, so an imp member is
        /// syntactically an ordinary function and everything downstream that expects a
        /// <c>FunctionDeclarationSyntax</c> keeps working.
        /// </remarks>
        private ImpDeclarationSyntax ParseImpDeclaration(ImmutableArray<AttributeListSyntax> attributes = default)
        {
            SyntaxToken impKeyword = Match(SyntaxKind.ImpKeyword);

            // Allow optional leading `imp<T> Box<T>` in addition to `imp Box<T>`.
            SyntaxToken? leadingLess = null;
            SeparatedSyntaxList<SyntaxToken>? leadingTypeParameters = null;
            SyntaxToken? leadingGreater = null;

            if (Current.Kind == SyntaxKind.LessThanToken)
            {
                leadingLess = Match(SyntaxKind.LessThanToken);
                leadingTypeParameters = ParseTypeParameterList();
                leadingGreater = Match(SyntaxKind.GreaterThanToken);
            }

            SyntaxToken identifier = Match(SyntaxKind.IdentifierToken);

            SyntaxToken? lessThanToken = leadingLess;
            SeparatedSyntaxList<SyntaxToken> typeParameters = leadingTypeParameters
                ?? new SeparatedSyntaxList<SyntaxToken>(ImmutableArray<SyntaxNode>.Empty);
            SyntaxToken? greaterThanToken = leadingGreater;

            if (Current.Kind == SyntaxKind.LessThanToken)
            {
                lessThanToken = Match(SyntaxKind.LessThanToken);
                typeParameters = ParseTypeParameterList();
                greaterThanToken = Match(SyntaxKind.GreaterThanToken);
            }

            SyntaxToken openCurlyToken = Match(SyntaxKind.LeftCurlyToken);

            ImmutableArray<FunctionDeclarationSyntax>.Builder functions = ImmutableArray.CreateBuilder<FunctionDeclarationSyntax>();

            while (Current.Kind != SyntaxKind.RightCurlyToken && Current.Kind != SyntaxKind.EofToken)
            {
                SyntaxToken startToken = Current;
                ImmutableArray<AttributeListSyntax> memberAttributes = ParseAttributeLists();

                if (Current.Kind == SyntaxKind.FunctionKeyword)
                {
                    // ParseFunctionDeclaration is typed to the shared declaration base, but its only
                    // production is a function declaration.
                    functions.Add((FunctionDeclarationSyntax)ParseFunctionDeclaration(memberAttributes));
                }
                else if (memberAttributes.Length > 0)
                {
                    _diagnostics.ReportAttributeNotValidOnDeclaration(memberAttributes[0].Location, Current.Text);
                }

                // Same no-progress guard the struct parser uses: without it, a stray token inside the
                // block spins forever.
                if (Current == startToken)
                {
                    NextToken();
                }
            }

            SyntaxToken closeCurlyToken = Match(SyntaxKind.RightCurlyToken);

            return new ImpDeclarationSyntax(_syntaxTree, impKeyword, identifier, lessThanToken, typeParameters, greaterThanToken, openCurlyToken, functions.ToImmutable(), closeCurlyToken, attributes);
        }

        private ImportDeclarationSyntax ParseImportDeclaration()
        {
            SyntaxToken importKeyword = Match(SyntaxKind.ImportKeyword);
            SyntaxToken pathToken = Match(SyntaxKind.StringToken);

            return new ImportDeclarationSyntax(_syntaxTree, importKeyword, pathToken);
        }

        private SeparatedSyntaxList<MapEntrySyntax> ParseMapEntries()
        {
            ImmutableArray<SyntaxNode>.Builder nodesAndSeparators = ImmutableArray.CreateBuilder<SyntaxNode>();

            bool parseNextEntry = true;

            while (parseNextEntry && Current.Kind != SyntaxKind.RightCurlyToken && Current.Kind != SyntaxKind.EofToken)
            {
                MapEntrySyntax entry = ParseMapEntry();
                nodesAndSeparators.Add(entry);

                if (Current.Kind == SyntaxKind.CommaToken)
                {
                    SyntaxToken comma = Match(SyntaxKind.CommaToken);
                    nodesAndSeparators.Add(comma);
                }
                else
                {
                    parseNextEntry = false;
                }
            }

            return new SeparatedSyntaxList<MapEntrySyntax>(nodesAndSeparators.ToImmutable());
        }

        private MapEntrySyntax ParseMapEntry()
        {
            ExpressionSyntax key = ParseExpression();
            SyntaxToken colon = Match(SyntaxKind.ColonToken);
            ExpressionSyntax value = ParseExpression();

            return new MapEntrySyntax(_syntaxTree, key, colon, value);
        }

        private ExpressionSyntax ParseMapLiteral()
        {
            SyntaxToken leftCurly = Match(SyntaxKind.LeftCurlyToken);
            SeparatedSyntaxList<MapEntrySyntax> entries = ParseMapEntries();
            SyntaxToken rightCurly = Match(SyntaxKind.RightCurlyToken);

            return new MapExpressionSyntax(_syntaxTree, leftCurly, entries, rightCurly);
        }

        private ExpressionSyntax ParseNameExpression()
        {
            SyntaxToken identifierToken = Match(SyntaxKind.IdentifierToken);

            return new NameExpressionSyntax(_syntaxTree, identifierToken);
        }

        private ExpressionSyntax ParseNameOrCallExpression()
        {
            if (Peek(0).Kind == SyntaxKind.IdentifierToken && Peek(1).Kind == SyntaxKind.LeftParenthesisToken)
            {
                return ParseCallExpression();
            }

            if (Peek(0).Kind == SyntaxKind.IdentifierToken && Peek(1).Kind == SyntaxKind.LessThanToken)
            {
                if (LookAheadGenericEnd(SyntaxKind.LeftParenthesisToken, out _))
                {
                    return ParseCallExpression();
                }

                if (LookAheadGenericEnd(SyntaxKind.MinusGreaterThanToken, out _))
                {
                    SyntaxToken identifier = Match(SyntaxKind.IdentifierToken);
                    SyntaxToken lessThan = Match(SyntaxKind.LessThanToken);
                    ImmutableArray<TypeSyntax> typeArguments = ParseTypeArgumentList();
                    SyntaxToken greaterThan = Match(SyntaxKind.GreaterThanToken);

                    return new GenericNameExpressionSyntax(_syntaxTree, identifier, lessThan, typeArguments, greaterThan);
                }
            }

            return ParseNameExpression();
        }

        private ExpressionSyntax ParseNullLiteral()
        {
            SyntaxToken nullToken = Match(SyntaxKind.NullKeyword);

            return new LiteralExpressionSyntax(_syntaxTree, nullToken, null);
        }

        private ExpressionSyntax ParseNumberLiteral()
        {
            SyntaxToken numberToken = Match(SyntaxKind.NumberToken);

            return new LiteralExpressionSyntax(_syntaxTree, numberToken);
        }

        private TypeClauseSyntax? ParseOptionalTypeClause()
        {
            if (Current.Kind != SyntaxKind.ColonToken)
            {
                return null;
            }

            return ParseTypeClause();
        }

        private ParameterSyntax ParseParameter()
        {
            ImmutableArray<AttributeListSyntax> attributes = ParseAttributeLists();
            SyntaxToken identifier = Match(SyntaxKind.IdentifierToken);
            TypeClauseSyntax type = ParseTypeClause();

            // An optional default value: `func f(pad: int = 0)`. The binder requires it to fold to a
            // constant, so there is nothing here that has to be re-bound in the caller's scope.
            SyntaxToken? equalsToken = null;
            ExpressionSyntax? defaultValue = null;

            if (Current.Kind == SyntaxKind.EqualsToken)
            {
                equalsToken = Match(SyntaxKind.EqualsToken);
                defaultValue = ParseExpression();
            }

            return new ParameterSyntax(_syntaxTree, identifier, type, equalsToken, defaultValue, attributes);
        }

        private SeparatedSyntaxList<ParameterSyntax> ParseParameterList()
        {
            ImmutableArray<SyntaxNode>.Builder nodesAndSeparators = ImmutableArray.CreateBuilder<SyntaxNode>();

            bool parseNextParameter = true;

            while (parseNextParameter && Current.Kind != SyntaxKind.RightParenthesisToken && Current.Kind != SyntaxKind.EofToken)
            {
                ParameterSyntax parameter = ParseParameter();
                nodesAndSeparators.Add(parameter);

                if (Current.Kind == SyntaxKind.CommaToken)
                {
                    SyntaxToken comma = Match(SyntaxKind.CommaToken);
                    nodesAndSeparators.Add(comma);
                }
                else
                {
                    parseNextParameter = false;
                }
            }

            return new SeparatedSyntaxList<ParameterSyntax>(nodesAndSeparators.ToImmutable());
        }

        private ExpressionSyntax ParseParenthesizedExpression()
        {
            SyntaxToken left = Match(SyntaxKind.LeftParenthesisToken);
            ExpressionSyntax expression = ParseExpression();
            SyntaxToken right = Match(SyntaxKind.RightParenthesisToken);

            return new ParenthesisExpressionSyntax(_syntaxTree, left, expression, right);
        }

        private ExpressionSyntax ParsePostFixExpression()
        {
            ExpressionSyntax expression = ParseNameOrCallExpression();

            while (true)
            {
                if (Current.Kind == SyntaxKind.LeftBracketToken)
                {
                    SyntaxToken leftBracket = Match(SyntaxKind.LeftBracketToken);

                    if (Current.Kind == SyntaxKind.DotDotToken)
                    {
                        SyntaxToken dotDot = Match(SyntaxKind.DotDotToken);
                        ExpressionSyntax? end = Current.Kind != SyntaxKind.RightBracketToken ? ParseExpression() : null;
                        SyntaxToken rightBracket = Match(SyntaxKind.RightBracketToken);
                        expression = new SliceExpressionSyntax(_syntaxTree, expression, leftBracket, null, dotDot, end, rightBracket);
                    }
                    else
                    {
                        ExpressionSyntax indexOrStart = ParseExpression();
                        if (Current.Kind == SyntaxKind.DotDotToken)
                        {
                            SyntaxToken dotDot = Match(SyntaxKind.DotDotToken);
                            ExpressionSyntax? end = Current.Kind != SyntaxKind.RightBracketToken ? ParseExpression() : null;
                            SyntaxToken rightBracket = Match(SyntaxKind.RightBracketToken);
                            expression = new SliceExpressionSyntax(_syntaxTree, expression, leftBracket, indexOrStart, dotDot, end, rightBracket);
                        }
                        else
                        {
                            SyntaxToken rightBracket = Match(SyntaxKind.RightBracketToken);
                            expression = new IndexExpressionSyntax(_syntaxTree, expression, leftBracket, indexOrStart, rightBracket);
                        }
                    }
                }
                else if (Current.Kind == SyntaxKind.MinusGreaterThanToken && Peek(1).Kind == SyntaxKind.IdentifierToken)
                {
                    SyntaxToken arrowToken = Match(SyntaxKind.MinusGreaterThanToken);
                    SyntaxToken name = Match(SyntaxKind.IdentifierToken);

                    SyntaxToken? lessThanToken = null;
                    ImmutableArray<TypeSyntax> typeArguments = ImmutableArray<TypeSyntax>.Empty;
                    SyntaxToken? greaterThanToken = null;

                    // `a->get<int>(0)`. Offset 1 rather than 2, because the arrow and the name have
                    // already been consumed and `<` is now the current token.
                    if (Current.Kind == SyntaxKind.LessThanToken &&
                        LookAheadGenericEnd(1, SyntaxKind.LeftParenthesisToken, out _))
                    {
                        lessThanToken = Match(SyntaxKind.LessThanToken);
                        typeArguments = ParseTypeArgumentList();
                        greaterThanToken = Match(SyntaxKind.GreaterThanToken);
                    }

                    if (Current.Kind == SyntaxKind.LeftParenthesisToken)
                    {
                        SyntaxToken arrowOpenParen = Match(SyntaxKind.LeftParenthesisToken);
                        SeparatedSyntaxList<ExpressionSyntax> arrowArguments = ParseArguments();
                        SyntaxToken arrowCloseParen = Match(SyntaxKind.RightParenthesisToken);

                        expression = new ArrowCallExpressionSyntax(
                            _syntaxTree, expression, arrowToken, name,
                            lessThanToken, typeArguments, greaterThanToken,
                            arrowOpenParen, arrowArguments, arrowCloseParen);
                    }
                    else
                    {
                        // No argument list: this is a function value, `Rect->area`.
                        expression = new ArrowAccessExpressionSyntax(_syntaxTree, expression, arrowToken, name);
                    }
                }
                else if (Current.Kind == SyntaxKind.DotToken && Peek(1).Kind == SyntaxKind.StarToken)
                {
                    SyntaxToken dotToken = Match(SyntaxKind.DotToken);
                    SyntaxToken starToken = Match(SyntaxKind.StarToken);
                    expression = new DereferenceExpressionSyntax(_syntaxTree, expression, dotToken, starToken);
                }
                else if (Current.Kind == SyntaxKind.DotToken && Peek(1).Kind == SyntaxKind.IdentifierToken)
                {
                    if (Peek(2).Kind == SyntaxKind.LeftParenthesisToken)
                    {
                        SyntaxToken dotToken = Match(SyntaxKind.DotToken);
                        SyntaxToken methodName = Match(SyntaxKind.IdentifierToken);
                        SyntaxToken openParen = Match(SyntaxKind.LeftParenthesisToken);
                        SeparatedSyntaxList<ExpressionSyntax> arguments = ParseArguments();
                        SyntaxToken closeParen = Match(SyntaxKind.RightParenthesisToken);
                        expression = new MethodCallExpressionSyntax(_syntaxTree, expression, dotToken, methodName, openParen, arguments, closeParen);
                    }
                    else
                    {
                        SyntaxToken dotToken = Match(SyntaxKind.DotToken);
                        SyntaxToken fieldName = Match(SyntaxKind.IdentifierToken);
                        expression = new FieldAccessExpressionSyntax(_syntaxTree, expression, dotToken, fieldName);
                    }
                }
                else
                {
                    break;
                }
            }

            return expression;
        }

        private ExpressionSyntax ParsePrimaryExpression()
        {
            switch (Current.Kind)
            {
                case SyntaxKind.TrueKeyword:
                case SyntaxKind.FalseKeyword:
                    {
                        return ParseBooleanLiteral();
                    }
                case SyntaxKind.NullKeyword:
                    {
                        return ParseNullLiteral();
                    }
                case SyntaxKind.LeftParenthesisToken:
                    {
                        return ParseParenthesizedExpression();
                    }
                case SyntaxKind.NumberToken:
                    return ParseNumberLiteral();
                case SyntaxKind.StringToken:
                    return ParseStringLiteral();
                case SyntaxKind.CharToken:
                    return ParseCharLiteral();
                case SyntaxKind.LeftBracketToken:
                    return ParseArrayLiteral();
                case SyntaxKind.LeftCurlyToken:
                    return ParseMapLiteral();
                case SyntaxKind.IdentifierToken:
                    if (Peek(1).Kind == SyntaxKind.LeftCurlyToken)
                    {
                        return ParseStructCreationExpression();
                    }
                    if (Peek(1).Kind == SyntaxKind.LessThanToken
                        && LookAheadGenericEnd(SyntaxKind.LeftCurlyToken, out _))
                    {
                        return ParseStructCreationExpression();
                    }
                    return ParsePostFixExpression();
                default:
                    return ParsePostFixExpression();
            }
        }

        private StatementSyntax ParseProLangBlockStatement()
        {
            SyntaxToken openCurlyToken = Match(SyntaxKind.DollarCurlyToken);

            ImmutableArray<StatementSyntax>.Builder proLangStatements = ImmutableArray.CreateBuilder<StatementSyntax>();

            while (Current.Kind != SyntaxKind.EofToken && Current.Kind != SyntaxKind.RightCurlyToken)
            {
                SyntaxToken startToken = Current;
                //we want to only parse ProLang syntax here
                StatementSyntax proLangStatement = ParseProLangStatement();

                proLangStatements.Add(proLangStatement);

                if (Current == startToken)
                {
                    NextToken();
                }

            }

            SyntaxToken closeCurlyToken = Match(SyntaxKind.RightCurlyToken);

            return new HtmlProLangBlockStatementSyntax(_syntaxTree, openCurlyToken, proLangStatements.ToImmutable(), closeCurlyToken);
        }

        private StatementSyntax ParseProLangHtmlCompatibleStatement()
        {
            StatementSyntax statement = Current.Kind switch
            {
                SyntaxKind.DollarCurlyToken => ParseProLangBlockStatement(),
                SyntaxKind.LessThanToken => ParseHtmlStatement(),
                _ => ParseExpressionStatement()
            };

            return statement;
        }

        private StatementSyntax ParseProLangStatement()
        {
            StatementSyntax statement = Current.Kind switch
            {
                SyntaxKind.LetKeyword => ParseVariableStatement(),
                SyntaxKind.LeftCurlyToken => ParseBlockStatement(),
                SyntaxKind.IfKeyword => ParseIfStatement(),
                SyntaxKind.WhileKeyword => ParseWhileStatement(),
                SyntaxKind.ForKeyword => ParseForStatement(),
                SyntaxKind.ContinueKeyword => ParseContinueStatement(),
                SyntaxKind.BreakKeyword => ParseBreakStatement(),
                SyntaxKind.ReturnKeyword => ParseReturnStatement(),
                SyntaxKind.AsmKeyword => ParseAsmStatement(),
                _ => ParseExpressionStatement()
            };

            return statement;

        }

        private StatementSyntax ParseReturnStatement()
        {
            SyntaxToken returnKeyword = Match(SyntaxKind.ReturnKeyword);
            int keywordLine = _text.GetLineIndex(returnKeyword.Span.Start);
            int currentLine = _text.GetLineIndex(Current.Span.Start);

            bool isEof = Current.Kind == SyntaxKind.EofToken;

            bool sameLine = !isEof && keywordLine == currentLine;

            ExpressionSyntax? expression = sameLine ? ParseExpression() : null;

            return new ReturnStatementSyntax(_syntaxTree, returnKeyword, expression);
        }

        private ExpressionSyntax ParseStringLiteral()
        {
            SyntaxToken stringToken = Match(SyntaxKind.StringToken);

            return new LiteralExpressionSyntax(_syntaxTree, stringToken);
        }

        private StructCreationExpressionSyntax ParseStructCreationExpression()
        {
            SyntaxToken typeName = Match(SyntaxKind.IdentifierToken);

            ImmutableArray<TypeSyntax> typeArguments = ImmutableArray<TypeSyntax>.Empty;
            if (Current.Kind == SyntaxKind.LessThanToken)
            {
                Match(SyntaxKind.LessThanToken);
                typeArguments = ParseTypeArgumentList();
                Match(SyntaxKind.GreaterThanToken);
            }

            SyntaxToken openCurlyToken = Match(SyntaxKind.LeftCurlyToken);

            ImmutableArray<FieldInitializerSyntax>.Builder initializers = ImmutableArray.CreateBuilder<FieldInitializerSyntax>();

            bool parseNextField = true;

            while (parseNextField && Current.Kind != SyntaxKind.RightCurlyToken && Current.Kind != SyntaxKind.EofToken)
            {
                SyntaxToken fieldName = Match(SyntaxKind.IdentifierToken);
                SyntaxToken colonToken = Match(SyntaxKind.ColonToken);
                ExpressionSyntax value = ParseExpression();
                initializers.Add(new FieldInitializerSyntax(_syntaxTree, fieldName, colonToken, value));

                if (Current.Kind == SyntaxKind.CommaToken)
                {
                    SyntaxToken comma = Match(SyntaxKind.CommaToken);
                }
                else
                {
                    parseNextField = false;
                }
            }

            SyntaxToken closeCurlyToken = Match(SyntaxKind.RightCurlyToken);

            return new StructCreationExpressionSyntax(_syntaxTree, typeName, typeArguments, openCurlyToken, initializers.ToImmutable(), closeCurlyToken);
        }

        private StructDeclarationSyntax ParseStructDeclaration(ImmutableArray<AttributeListSyntax> attributes = default)
        {
            // `class` and `struct` differ only in whether the type is a reference; everything after the
            // keyword parses identically, so they share this method and the node it produces.
            SyntaxToken structKeyword = Current.Kind == SyntaxKind.ClassKeyword
                ? Match(SyntaxKind.ClassKeyword)
                : Match(SyntaxKind.StructKeyword);

            SyntaxToken identifier = Match(SyntaxKind.IdentifierToken);

            SyntaxToken? lessThanToken = null;
            SeparatedSyntaxList<SyntaxToken> typeParameters = new SeparatedSyntaxList<SyntaxToken>(ImmutableArray<SyntaxNode>.Empty);
            SyntaxToken? greaterThanToken = null;

            if (Current.Kind == SyntaxKind.LessThanToken)
            {
                lessThanToken = Match(SyntaxKind.LessThanToken);
                typeParameters = ParseTypeParameterList();
                greaterThanToken = Match(SyntaxKind.GreaterThanToken);
            }

            SyntaxToken openCurlyToken = Match(SyntaxKind.LeftCurlyToken);

            ImmutableArray<FieldDeclarationSyntax>.Builder fields = ImmutableArray.CreateBuilder<FieldDeclarationSyntax>();

            while (Current.Kind != SyntaxKind.RightCurlyToken && Current.Kind != SyntaxKind.EofToken)
            {
                SyntaxToken startToken = Current;
                ImmutableArray<AttributeListSyntax> fieldAttributes = ParseAttributeLists();
                SyntaxToken fieldIdentifier = Match(SyntaxKind.IdentifierToken);
                TypeClauseSyntax fieldType = ParseTypeClause();
                // Accept both semicolons and commas as field separators
                if (Current.Kind == SyntaxKind.SemiColonToken || Current.Kind == SyntaxKind.CommaToken)
                {
                    NextToken();
                }

                fields.Add(new FieldDeclarationSyntax(_syntaxTree, fieldIdentifier, fieldType, fieldAttributes));
                // Guard: if no progress was made, skip the offending token to avoid infinite loop
                if (Current == startToken)
                {
                    NextToken();
                }
            }

            SyntaxToken closeCurlyToken = Match(SyntaxKind.RightCurlyToken);

            return new StructDeclarationSyntax(_syntaxTree, structKeyword, identifier, lessThanToken, typeParameters, greaterThanToken, openCurlyToken, fields.ToImmutable(), closeCurlyToken, attributes);
        }

        private ImmutableArray<TypeSyntax> ParseTypeArgumentList()
        {
            ImmutableArray<TypeSyntax>.Builder args = ImmutableArray.CreateBuilder<TypeSyntax>();
            while (Current.Kind != SyntaxKind.GreaterThanToken && Current.Kind != SyntaxKind.EofToken)
            {
                args.Add(ParseTypeSyntax());
                if (Current.Kind == SyntaxKind.CommaToken)
                {
                    NextToken();
                }
                else
                {
                    break;
                }
            }

            return args.ToImmutable();
        }

        private TypeSyntax ParseTypeBase()
        {
            if (Current.Kind == SyntaxKind.FunctionKeyword)
            {
                return ParseFunctionType();
            }

            if (Current.Kind == SyntaxKind.StarToken)
            {
                SyntaxToken starToken = Match(SyntaxKind.StarToken);
                SyntaxToken? mutKeyword = Current.Kind == SyntaxKind.MutKeyword ? Match(SyntaxKind.MutKeyword) : null;
                TypeSyntax elementType = ParseTypeSyntax();

                return new PointerTypeSyntax(_syntaxTree, starToken, mutKeyword, elementType);
            }

            if (Current.Kind == SyntaxKind.MutKeyword)
            {
                SyntaxToken mutKeyword = Match(SyntaxKind.MutKeyword);
                SyntaxToken openBracket = Match(SyntaxKind.LeftBracketToken);
                TypeSyntax elementType = ParseTypeSyntax();
                SyntaxToken closeBracket = Match(SyntaxKind.RightBracketToken);

                return new SliceTypeSyntax(_syntaxTree, mutKeyword, openBracket, elementType, closeBracket);
            }

            if (Current.Kind == SyntaxKind.LeftBracketToken)
            {
                SyntaxToken openBracket = Match(SyntaxKind.LeftBracketToken);
                TypeSyntax elementType = ParseTypeSyntax();

                if (Current.Kind == SyntaxKind.SemiColonToken)
                {
                    SyntaxToken semiColon = Match(SyntaxKind.SemiColonToken);
                    ExpressionSyntax lengthExpression = ParseExpression();
                    SyntaxToken closeBracket = Match(SyntaxKind.RightBracketToken);

                    return new FixedArrayTypeSyntax(_syntaxTree, openBracket, elementType, semiColon, lengthExpression, closeBracket);
                }

                SyntaxToken sliceCloseBracket = Match(SyntaxKind.RightBracketToken);

                return new SliceTypeSyntax(_syntaxTree, null, openBracket, elementType, sliceCloseBracket);
            }

            SyntaxToken identifier = Match(SyntaxKind.IdentifierToken);
            if (Current.Kind == SyntaxKind.LessThanToken)
            {
                SyntaxToken lessThan = Match(SyntaxKind.LessThanToken);
                SeparatedSyntaxList<TypeSyntax> arguments = ParseGenericArguments();
                SyntaxToken greaterThan = Match(SyntaxKind.GreaterThanToken);
                return new GenericTypeSyntax(_syntaxTree, identifier, lessThan, arguments, greaterThan);
            }

            return new NameTypeSyntax(_syntaxTree, identifier);
        }

        private TypeClauseSyntax ParseTypeClause()
        {
            SyntaxToken colonToken = Match(SyntaxKind.ColonToken);
            TypeSyntax type = ParseTypeSyntax();

            return new TypeClauseSyntax(_syntaxTree, colonToken, type);
        }

        private SeparatedSyntaxList<SyntaxToken> ParseTypeParameterList()
        {
            ImmutableArray<SyntaxNode>.Builder nodesAndSeparators = ImmutableArray.CreateBuilder<SyntaxNode>();

            bool parseNextParameter = true;

            while (parseNextParameter && Current.Kind != SyntaxKind.GreaterThanToken && Current.Kind != SyntaxKind.EofToken)
            {
                SyntaxToken parameter = Match(SyntaxKind.IdentifierToken);
                nodesAndSeparators.Add(parameter);

                if (Current.Kind == SyntaxKind.CommaToken)
                {
                    SyntaxToken comma = Match(SyntaxKind.CommaToken);
                    nodesAndSeparators.Add(comma);
                }
                else
                {
                    parseNextParameter = false;
                }
            }

            return new SeparatedSyntaxList<SyntaxToken>(nodesAndSeparators.ToImmutable());
        }

        private TypeSyntax ParseTypeSyntax()
        {
            if (!EnterNesting())
            {
                return new NameTypeSyntax(_syntaxTree, new SyntaxToken(_syntaxTree, SyntaxKind.IdentifierToken, Current.Position, "int", null));
            }

            try
            {
                TypeSyntax baseType = ParseTypeBase();

                return ParseArraySuffix(baseType);
            }
            finally
            {
                ExitNesting();
            }
        }

        private StatementSyntax ParseVariableStatement()
        {
            SyntaxToken letKeyword = Match(SyntaxKind.LetKeyword);
            SyntaxToken identifier = Match(SyntaxKind.IdentifierToken);
            TypeClauseSyntax? typeClause = ParseOptionalTypeClause();
            SyntaxToken equalsToken = Match(SyntaxKind.EqualsToken);
            ExpressionSyntax expression = ParseExpression();

            return new VariableStatementSyntax(_syntaxTree, letKeyword, identifier, typeClause, equalsToken, expression);
        }

        private StatementSyntax ParseWhileStatement()
        {
            SyntaxToken whileKeyword = Match(SyntaxKind.WhileKeyword);
            SyntaxToken openToken = Match(SyntaxKind.LeftParenthesisToken);
            ExpressionSyntax condition = ParseExpression();
            SyntaxToken closeToken = Match(SyntaxKind.RightParenthesisToken);

            StatementSyntax blockStatement = ParseProLangStatement();

            return new WhileStatementSyntax(_syntaxTree, whileKeyword, openToken, condition, closeToken, blockStatement);
        }

        private SyntaxToken Peek(int offset)
        {
            int index = _position + offset;

            if (index >= _tokens.Length)
            {
                return _tokens[_tokens.Length - 1];
            }

            return _tokens[index];
        }

        #endregion

    }
}
