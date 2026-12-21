using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace ProLang.Syntax
{
    internal static partial class SyntaxFacts
    {

        #region Fields

        private static readonly FrozenDictionary<SyntaxKind, int> BinaryOperatorPrecedenceMap =
            new Dictionary<SyntaxKind, int>
            {
                { SyntaxKind.StarToken, 9 },
                { SyntaxKind.SlashToken, 9 },
                { SyntaxKind.PercentageToken, 9 },
                { SyntaxKind.PlusToken, 8 },
                { SyntaxKind.MinusToken, 8 },
                { SyntaxKind.LessThanLessThanToken, 7 },
                { SyntaxKind.GreaterThanGreaterThanToken, 7 },
                { SyntaxKind.LessThanToken, 6 },
                { SyntaxKind.LessThanEqualToken, 6 },
                { SyntaxKind.GreaterThanToken, 6 },
                { SyntaxKind.GreaterThanEqualToken, 6 },
                { SyntaxKind.BangEqualsToken, 6 },
                { SyntaxKind.EqualsEqualsToken, 6 },
                { SyntaxKind.AmpersandToken, 5 },
                { SyntaxKind.HatToken, 4 },
                { SyntaxKind.PipeToken, 3 },
                { SyntaxKind.AmpersandAmpersandToken, 2 },
                { SyntaxKind.PipePipeToken, 1 },
            }.ToFrozenDictionary();

        private static readonly FrozenDictionary<string, SyntaxKind> KeywordLookup =
            new Dictionary<string, SyntaxKind>(StringComparer.Ordinal)
            {
                { "let", SyntaxKind.LetKeyword },
                { "true", SyntaxKind.TrueKeyword },
                { "false", SyntaxKind.FalseKeyword },
                { "null", SyntaxKind.NullKeyword },
                { "while", SyntaxKind.WhileKeyword },
                { "for", SyntaxKind.ForKeyword },
                { "script", SyntaxKind.ScriptKeyword },
                { "if", SyntaxKind.IfKeyword },
                { "elif", SyntaxKind.ElIfKeyword },
                { "else", SyntaxKind.ElseKeyword },
                { "to", SyntaxKind.ToKeyword },
                { "func", SyntaxKind.FunctionKeyword },
                { "break", SyntaxKind.BreakKeyword },
                { "continue", SyntaxKind.ContinueKeyword },
                { "return", SyntaxKind.ReturnKeyword },
                { "import", SyntaxKind.ImportKeyword },
                { "struct", SyntaxKind.StructKeyword },
                { "class", SyntaxKind.ClassKeyword },
                { "imp", SyntaxKind.ImpKeyword },
                { "as", SyntaxKind.AsKeyword },
                { "enum", SyntaxKind.EnumKeyword },
                { "global", SyntaxKind.GlobalKeyword },
                { "mut", SyntaxKind.MutKeyword },
                { "extern", SyntaxKind.ExternKeyword },
                { "asm", SyntaxKind.AsmKeyword },
                { "attribute", SyntaxKind.AttributeKeyword },
            }.ToFrozenDictionary(StringComparer.Ordinal);

        private static readonly FrozenDictionary<string, SyntaxKind>.AlternateLookup<ReadOnlySpan<char>> KeywordSpanLookup =
            KeywordLookup.GetAlternateLookup<ReadOnlySpan<char>>();

        private static readonly FrozenDictionary<SyntaxKind, int> UnaryOperatorPrecedenceMap =
            new Dictionary<SyntaxKind, int>
            {
                { SyntaxKind.PlusToken, 6 },
                { SyntaxKind.MinusToken, 6 },
                { SyntaxKind.BangToken, 6 },
            }.ToFrozenDictionary();

        #endregion

        #region Public Methods

        public static int GetBinaryOperatorPrecedence(this SyntaxKind kind)
        {
            return BinaryOperatorPrecedenceMap.TryGetValue(kind, out int precedence) ? precedence : 0;
        }

        public static SyntaxKind GetKeywordKind(ReadOnlySpan<char> text)
        {
            return KeywordSpanLookup.TryGetValue(text, out SyntaxKind kind) ? kind : SyntaxKind.IdentifierToken;
        }

        public static SyntaxKind GetKeywordKind(string text)
        {
            ArgumentNullException.ThrowIfNull(text);

            return KeywordLookup.TryGetValue(text, out SyntaxKind kind) ? kind : SyntaxKind.IdentifierToken;
        }

        public static string? GetText(SyntaxKind kind)
        {
            switch (kind)
            {
                case SyntaxKind.PlusToken:
                    return "+";
                case SyntaxKind.PlusEqualsToken:
                    return "+=";
                case SyntaxKind.MinusToken:
                    return "-";
                case SyntaxKind.MinusEqualsToken:
                    return "-=";
                case SyntaxKind.StarToken:
                    return "*";
                case SyntaxKind.StarEqualsToken:
                    return "*=";
                case SyntaxKind.SlashToken:
                    return "/";
                case SyntaxKind.SlashEqualsToken:
                    return "/=";
                case SyntaxKind.BangToken:
                    return "!";
                case SyntaxKind.EqualsToken:
                    return "=";
                case SyntaxKind.AmpersandAmpersandToken:
                    return "&&";
                case SyntaxKind.PipePipeToken:
                    return "||";
                case SyntaxKind.HatToken:
                    return "^";
                case SyntaxKind.HatEqualsToken:
                    return "^=";
                case SyntaxKind.EqualsEqualsToken:
                    return "==";
                case SyntaxKind.BangEqualsToken:
                    return "!=";
                case SyntaxKind.LeftParenthesisToken:
                    return "(";
                case SyntaxKind.RightParenthesisToken:
                    return ")";
                case SyntaxKind.FalseKeyword:
                    return "false";
                case SyntaxKind.LetKeyword:
                    return "let";
                case SyntaxKind.TrueKeyword:
                    return "true";
                case SyntaxKind.NullKeyword:
                    return "null";
                case SyntaxKind.LessThanToken:
                    return "<";
                case SyntaxKind.GreaterThanToken:
                    return ">";
                case SyntaxKind.OpenAngleForwardSlashToken:
                    return "</";
                case SyntaxKind.ForwardSlashCloseAngleToken:
                    return "/>";
                case SyntaxKind.GreaterThanEqualToken:
                    return ">=";
                case SyntaxKind.LessThanEqualToken:
                    return "<=";
                case SyntaxKind.DollarToken:
                    return "$";
                case SyntaxKind.DollarCurlyToken:
                    return "${";
                case SyntaxKind.AtToken:
                    return "@";
                case SyntaxKind.LeftCurlyToken:
                    return "{";
                case SyntaxKind.RightCurlyToken:
                    return "}";
                case SyntaxKind.LeftBracketToken:
                    return "[";
                case SyntaxKind.RightBracketToken:
                    return "]";
                case SyntaxKind.ColonToken:
                    return ":";
                case SyntaxKind.CommaToken:
                    return ",";
                case SyntaxKind.DotToken:
                    return ".";
                case SyntaxKind.DotDotToken:
                    return "..";
                case SyntaxKind.IfKeyword:
                    return "if";
                case SyntaxKind.ElIfKeyword:
                    return "elif";
                case SyntaxKind.WhileKeyword:
                    return "while";
                case SyntaxKind.ElseKeyword:
                    return "else";
                case SyntaxKind.ForKeyword:
                    return "for";
                case SyntaxKind.ToKeyword:
                    return "to";
                case SyntaxKind.FunctionKeyword:
                    return "func";
                case SyntaxKind.BreakKeyword:
                    return "break";
                case SyntaxKind.ContinueKeyword:
                    return "continue";
                case SyntaxKind.ReturnKeyword:
                    return "return";
                case SyntaxKind.ImportKeyword:
                    return "import";
                case SyntaxKind.StructKeyword:
                    return "struct";
                case SyntaxKind.ClassKeyword:
                    return "class";
                case SyntaxKind.ImpKeyword:
                    return "imp";
                case SyntaxKind.MinusGreaterThanToken:
                    return "->";
                case SyntaxKind.AsKeyword:
                    return "as";
                case SyntaxKind.EnumKeyword:
                    return "enum";
                case SyntaxKind.GlobalKeyword:
                    return "global";
                case SyntaxKind.MutKeyword:
                    return "mut";
                case SyntaxKind.ExternKeyword:
                    return "extern";
                case SyntaxKind.AsmKeyword:
                    return "asm";
                case SyntaxKind.AttributeKeyword:
                    return "attribute";
                default:
                    return null;
            }
        }

        public static int GetUnaryOperatorPrecedence(this SyntaxKind kind)
        {
            return UnaryOperatorPrecedenceMap.TryGetValue(kind, out int precedence) ? precedence : 0;
        }

        public static bool IsKeyword(SyntaxKind kind)
        {
            return kind >= SyntaxKind.LetKeyword && kind <= SyntaxKind.ScriptKeyword;
        }

        #endregion

        #region Private Methods

        [GeneratedRegex(@"^[a-zA-Z_][a-zA-Z0-9_]*$", RegexOptions.Compiled)]
        private static partial Regex IdentifierPattern();

        [GeneratedRegex(@"^-?\d+$", RegexOptions.Compiled)]
        private static partial Regex NumberPattern();

        #endregion

    }
}
