using System.Collections.Immutable;

using ProLang.Syntax;
using ProLang.Text;

namespace ProLang.Tests.Parse
{
    /// <summary>
    /// Raw string literals: text between a line ending in <c>"""</c> and a line starting with
    /// <c>"""</c>, taken exactly as written.
    /// </summary>
    /// <remarks>
    /// These pin the value the lexer produces — indentation removed, line breaks as <c>\n</c>, no
    /// escapes — and the two ways a literal can be malformed. The self-hosted compiler implements
    /// the same rules in <c>compiler/token.prl</c>; <c>ProLangCSecurityAndCorrectnessTests</c>
    /// runs one program through both and compares the output.
    /// </remarks>
    public class RawStringLiteralTests
    {

        #region Public Methods

        /// <summary>
        /// A regular literal that begins with a doubled quote keeps its meaning: four quotes are
        /// still the one-character string <c>"</c>, because three quotes only open a raw string at
        /// the end of a line.
        /// </summary>
        [Theory]
        [InlineData("\"\"\"\"", "\"")]
        [InlineData("\"\"\"a\"", "\"a")]
        [InlineData("\"\"\"\" + x", "\"")]
        public void DoubledQuoteAtTheStartOfARegularString_IsStillAQuote(string source, string expected)
        {
            ImmutableArray<SyntaxToken> tokens = SyntaxTree.ParseTokens(source, out ImmutableArray<ProLang.Parse.Diagnostic> diagnostics);

            Assert.Empty(diagnostics);
            Assert.Equal(SyntaxKind.StringToken, tokens[0].Kind);
            Assert.Equal(expected, tokens[0].Value);
        }

        /// <summary>
        /// A content line that does not start with the whitespace before the closing quotes is an
        /// error at that line's own whitespace, and the line is kept without it.
        /// </summary>
        [Fact]
        public void LineIndentedLessThanTheClosingQuotes_ReportsExactDiagnostic()
        {
            const string Source = "\"\"\"\n    ok\n  short\n    \"\"\"";
            SourceText sourceText = SourceText.From(Source, "test.prl");

            ImmutableArray<SyntaxToken> tokens = SyntaxTree.ParseTokens(sourceText, out ImmutableArray<ProLang.Parse.Diagnostic> diagnostics);

            ProLang.Parse.Diagnostic diagnostic = Assert.Single(diagnostics);
            Assert.Equal("Raw string line does not start with the whitespace before the closing '\"\"\"'", diagnostic.Message);
            Assert.Equal(new TextSpan(11, 2), diagnostic.Location.Span);
            Assert.Equal("ok\nshort", tokens[0].Value);
        }

        /// <summary>
        /// The token ends at the closing quotes, so whatever follows them on that line is lexed as
        /// ordinary code and the stream still reproduces the source.
        /// </summary>
        [Fact]
        public void TokensAfterTheClosingQuotes_AreLexedNormally()
        {
            const string Source = "\"\"\"\n  a\n  \"\"\" + 1";

            ImmutableArray<SyntaxToken> tokens = SyntaxTree.ParseTokens(Source, out ImmutableArray<ProLang.Parse.Diagnostic> diagnostics);

            Assert.Empty(diagnostics);
            SyntaxKind[] kinds = [.. tokens.Where(t => t.Kind is not (SyntaxKind.WhitespaceToken or SyntaxKind.EofToken)).Select(t => t.Kind)];
            Assert.Equal([SyntaxKind.StringToken, SyntaxKind.PlusToken, SyntaxKind.NumberToken], kinds);
            Assert.Equal("a", tokens[0].Value);
            Assert.Equal("\"\"\"\n  a\n  \"\"\"", tokens[0].Text);
            Assert.Equal(Source, string.Concat(tokens.Select(t => t.Text)));
        }

        /// <summary>
        /// A raw string with no closing line is reported once, at its opening quotes, and consumes
        /// the rest of the file.
        /// </summary>
        [Fact]
        public void UnterminatedRawString_ReportsExactDiagnosticAtTheOpeningQuotes()
        {
            const string Source = "let s = \"\"\"\n    never closed\nprint(s)";
            SourceText sourceText = SourceText.From(Source, "test.prl");

            ImmutableArray<SyntaxToken> tokens = SyntaxTree.ParseTokens(sourceText, out ImmutableArray<ProLang.Parse.Diagnostic> diagnostics);

            ProLang.Parse.Diagnostic diagnostic = Assert.Single(diagnostics);
            Assert.Equal("Unterminated raw string literal: '\"\"\"' has no closing '\"\"\"' at the start of a later line", diagnostic.Message);
            Assert.Equal(new TextSpan(8, 3), diagnostic.Location.Span);
            SyntaxToken last = tokens.Last(t => t.Kind != SyntaxKind.EofToken);
            Assert.Equal(SyntaxKind.StringToken, last.Kind);
            Assert.Equal(string.Empty, last.Value);
        }

        /// <summary>
        /// The value of a well-formed raw string: content lines joined by <c>\n</c>, the closing
        /// line's indentation removed, nothing escaped.
        /// </summary>
        [Theory]
        [InlineData("\"\"\"\n    one\n    two\n    \"\"\"", "one\ntwo")]
        [InlineData("\"\"\"\r\n    one\r\n    two\r\n    \"\"\"", "one\ntwo")]
        [InlineData("\"\"\"\r    one\r    two\r    \"\"\"", "one\ntwo")]
        [InlineData("\"\"\"\n  a\n    b\n  \"\"\"", "a\n  b")]
        [InlineData("\"\"\"\n  a\n\n   \n  b\n  \"\"\"", "a\n\n\nb")]
        [InlineData("\"\"\"\n  C:\\dir\\n \"x\" and \"\"\n  \"\"\"", "C:\\dir\\n \"x\" and \"\"")]
        [InlineData("\"\"\"\n  tail  \n  \"\"\"", "tail  ")]
        [InlineData("\"\"\"\n\"\"\"", "")]
        [InlineData("\"\"\"\nx\n\"\"\"", "x")]
        [InlineData("\"\"\"  \t\n  x\n  \"\"\"", "x")]
        [InlineData("\"\"\"\n\tx\n\t\"\"\"", "x")]
        [InlineData("\"\"\"\n  \n  \"\"\"", "")]
        [InlineData("\"\"\"\n  a\n\n  \"\"\"", "a\n")]
        public void WellFormedRawString_HasExactValue(string source, string expected)
        {
            ImmutableArray<SyntaxToken> tokens = SyntaxTree.ParseTokens(source, out ImmutableArray<ProLang.Parse.Diagnostic> diagnostics);

            Assert.Empty(diagnostics);
            SyntaxToken token = Assert.Single(tokens, t => t.Kind != SyntaxKind.EofToken);
            Assert.Equal(SyntaxKind.StringToken, token.Kind);
            Assert.Equal(expected, token.Value);
            Assert.Equal(source, token.Text);
        }

        #endregion

    }
}
