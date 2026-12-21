namespace ProLang.Syntax
{
    public enum SyntaxKind
    {
        BadToken,

        //tokens
        EofToken, // '\0'
        WhitespaceToken,// '\t', '\r', ' '
        NumberToken,// '1'
        StringToken,//"test"
        CharToken,//'a'
        IdentifierToken,//foo

        PlusToken,// '+'
        MinusToken,// '-'
        StarToken,// '*'
        SlashToken,// '/'
        BangToken,// '!'
        EqualsToken,// '='
        SemiColonToken,// ';'
        PercentageToken,// '%',
        TildeToken,//'~'
        AmpersandToken,//'&'
        PipeToken,//'|'
        CommaToken,//','
        ColonToken,//':'


        LeftParenthesisToken,// '('
        RightParenthesisToken,// ')'
        LeftCurlyToken,// '{'
        RightCurlyToken,// '}'
        LeftBracketToken, // '['
        RightBracketToken, // ']'
        HatToken, // '^'
        LessThanToken,//Can be used as open angle in html '<'div..
        GreaterThanToken,//Can be used as open angle in html ..div'>'
        DollarToken,// '$"
        AtToken, // '@'

        AmpersandAmpersandToken, // '&&'
        PipePipeToken, // '||'
        DotToken, // '.'
        DotDotToken, // '..'

        EqualsEqualsToken,// '=='
        LessThanEqualToken,// '<='
        GreaterThanEqualToken,// '>='

        BangEqualsToken, // '!='
        PlusEqualsToken, // '+='
        MinusEqualsToken,// '-='
        MinusGreaterThanToken,// '->' — reaches an imp function on a type or a value
        SlashEqualsToken,// '/='
        StarEqualsToken,// '*='
        HatEqualsToken,// '^='

        LessThanLessThanToken, // <<
        GreaterThanGreaterThanToken,// >>

        //html tokens
        ForwardSlashCloseAngleToken, // <input '/>'
        OpenAngleForwardSlashToken, //<div> '</' div>
        DollarCurlyToken,// '${'

        //keywords
        LetKeyword,
        FalseKeyword,
        TrueKeyword,
        NullKeyword,
        WhileKeyword,
        ForKeyword,
        IfKeyword,
        ElIfKeyword,
        ElseKeyword,
        ToKeyword,
        FunctionKeyword,
        BreakKeyword,
        ContinueKeyword,
        ReturnKeyword,
        ImportKeyword,
        StructKeyword,
        ClassKeyword,
        ImpKeyword,
        AsKeyword,
        EnumKeyword,
        GlobalKeyword,
        MutKeyword,
        ExternKeyword,
        AsmKeyword,
        AttributeKeyword,

        //html keywords
        ScriptKeyword,

        //expressions
        BinaryExpression,
        NumberExpression,
        ParethensisExpression,
        LiteralExpression,
        UnaryExpression,
        AssignmentExpression,
        NameExpression,
        GenericNameExpression,
        CallExpression,
        ArrayExpression,
        ArrayRepeatExpression,
        MapExpression,
        IndexExpression,
        SliceExpression,
        MethodCallExpression,
        ArrowCallExpression,
        ArrowAccessExpression,
        MapEntry,
        CastExpression,
        AddressOfExpression,
        DereferenceExpression,

        //statements
        VariableDeclaration,
        ExpressionStatement,
        HtmlStatement,
        ProLangBlockStatement,
        BlockStatement,
        IfStatement,
        WhileStatement,
        ElseClause,
        ElseIfClause,
        ForStatement,
        BreakStatement,
        ContinueStatement,
        ReturnStatement,
        AsmStatement,


        //nodes
        AttributeList,
        Attribute,
        AttributeArgument,
        AttributeDeclaration,
        GlobalDeclaration,
        GlobalStatement,
        GlobalVariableDeclaration,
        HtmlDeclaration,
        FunctionDeclaration,
        ImportDeclaration,
        TypeClause,
        NameType,
        GenericType,
        ArrayType,
        FixedArrayType,
        SliceType,
        PointerType,
        FunctionType,
        Parameter,
        NamedArgument,
        StructDeclaration,
        ImpDeclaration,
        FieldDeclaration,
        EnumDeclaration,
        EnumMemberDeclaration,
        StructCreationExpression,
        FieldInitializer,
        FieldAccessExpression,

        //html groups
        HtmlStartTag,
        HtmlEndTag,
    }
}
