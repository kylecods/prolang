using System.Collections.Immutable;

using ProLang.Parse;
using ProLang.Text;

namespace ProLang.Syntax
{
    public sealed class SyntaxTree
    {

        #region Properties

        public ImmutableArray<Diagnostic> Diagnostics { get; }

        public GlobalDeclarationSyntax Root { get; }

        public SourceText Text { get; }

        #endregion

        #region Constructors

        private SyntaxTree(SourceText text, ParserHandler handler)
        {
            Text = text;
            handler(this, out GlobalDeclarationSyntax? root, out ImmutableArray<Diagnostic> diagnostics);
            Diagnostics = diagnostics;
            Root = root;

        }

        #endregion

        #region Public Methods

        public static SyntaxTree Load(string fileName)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

            string text = File.ReadAllText(fileName);
            SourceText sourceText = SourceText.From(text, fileName);

            return Parse(sourceText);
        }

        public static SyntaxTree Parse(SourceText text)
        {
            ArgumentNullException.ThrowIfNull(text);

            return new SyntaxTree(text, Parse);
        }

        public static SyntaxTree Parse(string text)
        {
            ArgumentNullException.ThrowIfNull(text);

            SourceText sourceText = SourceText.From(text);

            return Parse(sourceText);
        }

        public static ImmutableArray<SyntaxToken> ParseTokens(string text)
        {
            ArgumentNullException.ThrowIfNull(text);

            SourceText sourceText = SourceText.From(text);

            return ParseTokens(sourceText);
        }

        public static ImmutableArray<SyntaxToken> ParseTokens(string text, out ImmutableArray<Diagnostic> diagnostics)
        {
            ArgumentNullException.ThrowIfNull(text);

            SourceText sourceText = SourceText.From(text);

            return ParseTokens(sourceText, out diagnostics);
        }

        public static ImmutableArray<SyntaxToken> ParseTokens(SourceText text)
        {
            ArgumentNullException.ThrowIfNull(text);

            return ParseTokens(text, out _);
        }

        public static ImmutableArray<SyntaxToken> ParseTokens(SourceText text, out ImmutableArray<Diagnostic> diagnostics)
        {
            ArgumentNullException.ThrowIfNull(text);

            List<SyntaxToken> tokens = new List<SyntaxToken>();

            void ParseTokens(SyntaxTree st, out GlobalDeclarationSyntax root, out ImmutableArray<Diagnostic> d)
            {
                root = null!;
                Lexer l = new Lexer(st);
                while (true)
                {
                    SyntaxToken token = l.Lex();
                    if (token.Kind == SyntaxKind.EofToken)
                    {
                        root = new GlobalDeclarationSyntax(st, ImmutableArray<DeclarationSyntax>.Empty, token);
                        break;
                    }

                    tokens.Add(token);
                }

                d = l.Diagnostics.ToImmutableArray();
            }

            SyntaxTree syntaxTree = new SyntaxTree(text, ParseTokens);
            diagnostics = syntaxTree.Diagnostics.ToImmutableArray();

            return tokens.ToImmutableArray();
        }

        #endregion

        #region Private Methods

        private static void Parse(SyntaxTree syntaxTree, out GlobalDeclarationSyntax root,
            out ImmutableArray<Diagnostic> diagnostics)
        {
            Parser parser = new Parser(syntaxTree);
            root = parser.ParseGlobalDeclaration();
            diagnostics = parser.Diagnostics.ToImmutableArray();
        }

        #endregion

        #region Nested Types

        private delegate void ParserHandler(SyntaxTree syntaxTree, out GlobalDeclarationSyntax root,
            out ImmutableArray<Diagnostic> diagnostics);

        #endregion

    }
}
