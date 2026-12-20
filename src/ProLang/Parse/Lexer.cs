using System.Text;

using ProLang.Symbols;
using ProLang.Syntax;
using ProLang.Text;

namespace ProLang.Parse
{
    internal sealed class Lexer
    {

        #region Fields

        private readonly DiagnosticBag _diagnostics = new();

        private SyntaxKind _kind;

        private int _position;

        private int _start;

        private readonly StringBuilder _stringBuilder = new(32);

        private readonly SyntaxTree _syntaxTree;

        private readonly SourceText _text;

        private object? _value;

        #endregion

        #region Properties

        public DiagnosticBag Diagnostics => _diagnostics;

        private char Current => Peek(0);

        private char LookAhead => Peek(1);

        #endregion

        #region Constructors

        public Lexer(SyntaxTree syntaxTree)
        {
            _syntaxTree = syntaxTree;
            _text = syntaxTree.Text;
        }

        #endregion

        #region Public Methods

        public SyntaxToken Lex()
        {
            _start = _position;
            _kind = SyntaxKind.BadToken;
            _value = null!;

            switch (Current)
            {
                case '\0':
                    _kind = SyntaxKind.EofToken;
                    break;
                case '+':
                    _position++;
                    if (Current != '=')
                    {
                        _kind = SyntaxKind.PlusToken;
                    }
                    else
                    {
                        _position++;
                        _kind = SyntaxKind.PlusEqualsToken;
                    }
                    break;
                case '-':
                    _position++;
                    if (Current == '=')
                    {
                        _position++;
                        _kind = SyntaxKind.MinusEqualsToken;
                    }
                    else if (Current == '>')
                    {
                        // Recognised here rather than in the '>' arm, which is only reached when '>' is
                        // the first character. That is what keeps '->' clear of the '>>' shift token.
                        _position++;
                        _kind = SyntaxKind.MinusGreaterThanToken;
                    }
                    else
                    {
                        _kind = SyntaxKind.MinusToken;
                    }
                    break;
                case '/':
                    _position++;
                    if (Current == '/')
                    {
                        // Line comment - skip to end of line
                        while (Current != '\n' && Current != '\0')
                        {
                            _position++;
                        }
                        // Return whitespace token (comments are ignored)
                        _kind = SyntaxKind.WhitespaceToken;
                    }
                    else if (Current == '*')
                    {
                        // Block comment - skip to */
                        _position++; // skip the *
                        while (true)
                        {
                            if (Current == '\0')
                            {
                                // Unterminated block comment
                                TextSpan span = new TextSpan(_start, 2);
                                TextLocation location = new TextLocation(_text, span);
                                _diagnostics.ReportUnterminatedBlockComment(location);
                                break;
                            }
                            if (Current == '*' && LookAhead == '/')
                            {
                                _position += 2; // skip */
                                break;
                            }
                            _position++;
                        }
                        // Return whitespace token (comments are ignored)
                        _kind = SyntaxKind.WhitespaceToken;
                    }
                    else if (Current == '=')
                    {
                        _position++;
                        _kind = SyntaxKind.SlashEqualsToken;
                    }
                    else if (Current != '>')
                    {
                        _kind = SyntaxKind.SlashToken;
                    }
                    else
                    {
                        _position++;
                        _kind = SyntaxKind.ForwardSlashCloseAngleToken;
                    }
                    break;
                case '*':
                    _position++;
                    if (Current != '=')
                    {
                        _kind = SyntaxKind.StarToken;
                    }
                    else
                    {
                        _position++;
                        _kind = SyntaxKind.StarEqualsToken;
                    }
                    break;
                case '%':
                    _kind = SyntaxKind.PercentageToken;
                    _position++;
                    break;
                case '<':
                    if (LookAhead == '/')
                    {
                        _kind = SyntaxKind.OpenAngleForwardSlashToken;
                        _position += 2;

                    }
                    else if (LookAhead == '=')
                    {
                        _kind = SyntaxKind.LessThanEqualToken;
                        _position += 2;
                    }
                    else if (LookAhead == '<')
                    {
                        _kind = SyntaxKind.LessThanLessThanToken;
                        _position += 2;
                    }
                    else
                    {
                        _position++;
                        _kind = SyntaxKind.LessThanToken;
                    }
                    break;
                case '>':
                    _position++;
                    if (Current == '=')
                    {
                        _kind = SyntaxKind.GreaterThanEqualToken;
                        _position++;
                    }
                    else if (Current == '>')
                    {
                        _kind = SyntaxKind.GreaterThanGreaterThanToken;
                        _position++;
                    }
                    else
                    {
                        _kind = SyntaxKind.GreaterThanToken;
                    }
                    break;
                case '=':
                    _position++;
                    if (Current != '=')
                    {
                        _kind = SyntaxKind.EqualsToken;
                    }
                    else
                    {
                        _kind = SyntaxKind.EqualsEqualsToken;
                        _position++;
                    }
                    break;
                case '(':
                    _kind = SyntaxKind.LeftParenthesisToken;
                    _position++;
                    break;
                case ')':
                    _kind = SyntaxKind.RightParenthesisToken;
                    _position++;
                    break;
                case '&':
                    _position++;
                    if (Current != '&')
                    {
                        _kind = SyntaxKind.AmpersandToken;
                    }
                    else
                    {
                        _kind = SyntaxKind.AmpersandAmpersandToken;
                        _position++;
                    }
                    break;
                case '|':
                    _position++;
                    if (Current != '|')
                    {
                        _kind = SyntaxKind.PipeToken;
                    }
                    else
                    {
                        _kind = SyntaxKind.PipePipeToken;
                        _position++;
                    }
                    break;
                case '!':
                    _position++;
                    if (Current != '=')
                    {
                        _kind = SyntaxKind.BangToken;
                    }
                    else
                    {
                        _kind = SyntaxKind.BangEqualsToken;
                        _position++;
                    }
                    break;
                case '0':
                case '1':
                case '2':
                case '3':
                case '4':
                case '5':
                case '6':
                case '7':
                case '8':
                case '9':
                    ReadNumberToken();
                    break;
                case ' ':
                case '\t':
                case '\n':
                case '\r':
                    ReadWhiteSpace();
                    break;
                case '$':
                    _position++;
                    if (Current != '{')
                    {
                        _kind = SyntaxKind.DollarToken;
                    }
                    else
                    {
                        _kind = SyntaxKind.DollarCurlyToken;
                        _position++;
                    }
                    break;
                case '{':
                    _kind = SyntaxKind.LeftCurlyToken;
                    _position++;
                    break;
                case '}':
                    _kind = SyntaxKind.RightCurlyToken;
                    _position++;
                    break;
                case '[':
                    _kind = SyntaxKind.LeftBracketToken;
                    _position++;
                    break;
                case ']':
                    _kind = SyntaxKind.RightBracketToken;
                    _position++;
                    break;
                case '"':
                    if (IsRawStringStart())
                    {
                        ReadRawString();
                    }
                    else
                    {
                        ReadString();
                    }

                    break;
                case '\'':
                    ReadCharLiteral();
                    break;
                case '~':
                    _kind = SyntaxKind.TildeToken;
                    _position++;
                    break;
                case '^':
                    _kind = SyntaxKind.HatToken;
                    _position++;
                    break;
                case ',':
                    _kind = SyntaxKind.CommaToken;
                    _position++;
                    break;
                case ':':
                    _kind = SyntaxKind.ColonToken;
                    _position++;
                    break;
                case ';':
                    _kind = SyntaxKind.SemiColonToken;
                    _position++;
                    break;
                case '.':
                    _position++;
                    if (Current == '.')
                    {
                        _position++;
                        _kind = SyntaxKind.DotDotToken;
                    }
                    else
                    {
                        _kind = SyntaxKind.DotToken;
                    }
                    break;
                case '@':
                    _kind = SyntaxKind.AtToken;
                    _position++;
                    break;
                default:
                    char c = Current;
                    if (char.IsLetter(c))
                    {
                        ReadIdentifierOrKeyword();
                    }
                    else if (char.IsWhiteSpace(c))
                    {
                        ReadWhiteSpace();
                    }
                    else
                    {
                        _diagnostics.ReportBadCharacter(CreateErrorLocation(1), c);
                        _position++;
                    }
                    break;
            }

            int length = _position - _start;
            string? text = SyntaxFacts.GetText(_kind);

            if (text is null)
            {
                text = _text.ToString(_start, length);
            }

            // _start, not _position: _position has already advanced past the token by now, so passing
            // it put every token's span one token-length to the right of the text it describes — and
            // with it every node span and every diagnostic column in the compiler. Nothing reassigns
            // SyntaxToken.Position afterwards, and the diagnostic renderer swallows the resulting
            // out-of-range span in a catch, which is why this was invisible rather than merely wrong.
            return new SyntaxToken(_syntaxTree, _kind, _start, text, _value);
        }

        #endregion

        #region Private Methods

        /// <summary>
        /// Appends one character of string content, moving from the stack buffer to
        /// <see cref="_stringBuilder"/> the first time the string outgrows it.
        /// </summary>
        /// <remarks>
        /// A static helper taking the buffer by <c>ref</c> rather than a local function: a
        /// <see cref="Span{T}"/> is a ref struct and cannot be captured by one.
        /// </remarks>
        private void AppendStringChar(ref Span<char> stackBuffer, ref int bufferIndex, ref bool overflowed, char c)
        {
            if (!overflowed && bufferIndex < stackBuffer.Length)
            {
                stackBuffer[bufferIndex++] = c;
            }
            else if (!overflowed)
            {
                overflowed = true;
                _stringBuilder.Clear();
                _stringBuilder.Append(stackBuffer[..bufferIndex]);
                _stringBuilder.Append(c);
                bufferIndex++;
            }
            else
            {
                _stringBuilder.Append(c);
            }
        }

        private TextLocation CreateErrorLocation(int length = 1)
        {
            TextSpan span = new TextSpan(_position, length);

            return new TextLocation(_text, span);
        }

        /// <summary>
        /// Whether the quote at the current position opens a raw string literal: exactly three
        /// quotes with nothing after them on the line but spaces and tabs.
        /// </summary>
        /// <returns><see langword="true"/> when a raw string literal starts here.</returns>
        /// <remarks>
        /// Requiring the line break is what keeps every regular literal meaning what it did. A
        /// regular string may begin with a doubled quote (<c>""""</c> is the one-character string
        /// <c>"</c>), but it cannot contain a line break, so no valid regular string starts with
        /// three quotes at the end of a line.
        /// </remarks>
        private bool IsRawStringStart()
        {
            if (Peek(1) != '"' || Peek(2) != '"')
            {
                return false;
            }

            int offset = 3;
            while (Peek(offset) is ' ' or '\t')
            {
                offset++;
            }

            return Peek(offset) is '\r' or '\n';
        }

        private static bool IsValidDigitForRadix(char c, int radix) => radix switch
        {
            16 => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'),
            2 => c == '0' || c == '1',
            8 => c >= '0' && c <= '7',
            _ => false,
        };

        private char Peek(int offset)
        {
            int index = _position + offset;

            if (index >= _text.Length)
            {
                return '\0';
            }

            return _text[index];
        }

        /// <summary>
        /// Reads a character literal, positioned on its opening quote.
        /// </summary>
        /// <remarks>
        /// The value is one UTF-16 code unit, which is what <c>charAt()</c> and <c>charCode()</c>
        /// already speak. Anything but exactly one character between the quotes — empty, several
        /// characters, or nothing before the end of the line — reports an invalid character literal
        /// and yields '\0' so the parser can carry on with a well-formed tree.
        /// </remarks>
        private void ReadCharLiteral()
        {
            _position++;

            char value;
            if (Current == '\\')
            {
                value = ReadEscape();
            }
            else
            {
                value = Current;
                _position++;
            }

            if (Current == '\'')
            {
                _position++;
                _kind = SyntaxKind.CharToken;
                _value = value;
            }
            else
            {
                _diagnostics.ReportInvalidCharLiteral(CreateErrorLocation(1));
                _kind = SyntaxKind.CharToken;
                _value = '\0';
            }
        }

        /// <summary>
        /// Reads an escape sequence, positioned on its backslash.
        /// </summary>
        /// <returns>The character the sequence stands for.</returns>
        /// <remarks>
        /// An unknown escape reports a diagnostic and stands for the character after the backslash,
        /// so <c>\q</c> is a 'q' with an error rather than a silently different program.
        /// </remarks>
        private char ReadEscape()
        {
            int escapeStart = _position;
            _position++;
            char c = Current;
            _position++;

            return c switch
            {
                'n' => '\n',
                't' => '\t',
                'r' => '\r',
                '0' => '\0',
                '\\' => '\\',
                '\'' => '\'',
                '"' => '"',
                _ => ReportInvalidEscape(escapeStart, c),
            };
        }

        private void ReadIdentifierOrKeyword()
        {
            while (char.IsLetterOrDigit(Current) || Current == '_')
            {
                _position++;
            }

            int length = _position - _start;
            ReadOnlySpan<char> text = _text.AsSpan(_start, length);

            _kind = SyntaxFacts.GetKeywordKind(text);
        }

        private void ReadNumberToken()
        {
            // Detect non-decimal prefix: 0x (hex), 0b (binary), 0o (octal)
            if (Current == '0')
            {
                char next = char.ToLowerInvariant(LookAhead);
                if (next == 'x' || next == 'b' || next == 'o')
                {
                    _position += 2; // skip '0x' / '0b' / '0o'
                    int radix = next == 'x' ? 16 : next == 'b' ? 2 : 8;

                    while (IsValidDigitForRadix(Current, radix))
                    {
                        _position++;
                    }

                    int length = _position - _start;
                    string text = _text.ToString(_start, length);
                    string digits = text.Substring(2); // strip prefix

                    try
                    {
                        _value = Convert.ToInt32(digits, radix);
                    }
                    catch
                    {
                        _diagnostics.ReportInvalidNumber(CreateErrorLocation(length), text, TypeSymbol.Int);
                        _value = 0;
                    }

                    _kind = SyntaxKind.NumberToken;
                    return;
                }
            }

            // Read integer part
            while (char.IsDigit(Current))
            {
                _position++;
            }

            // Detect float literal: digits '.' digits ([eE][+-]?digits)? [suffix]
            // or digits [eE][+-]?digits [suffix]
            bool hasDot = Current == '.' && char.IsDigit(Peek(1));
            bool hasExp = !hasDot && (Current == 'e' || Current == 'E')
                && (char.IsDigit(Peek(1)) || ((Peek(1) == '+' || Peek(1) == '-') && char.IsDigit(Peek(2))));

            if (hasDot || hasExp)
            {
                if (hasDot)
                {
                    _position++; // consume '.'
                    while (char.IsDigit(Current))
                    {
                        _position++;
                    }
                }

                if ((Current == 'e' || Current == 'E')
                    && (char.IsDigit(Peek(1)) || ((Peek(1) == '+' || Peek(1) == '-') && char.IsDigit(Peek(2)))))
                {
                    _position++; // consume 'e'/'E'
                    if (Current == '+' || Current == '-')
                    {
                        _position++;
                    }

                    while (char.IsDigit(Current))
                    {
                        _position++;
                    }
                }

                int numericEnd = _position; // end of numeric digits (before any suffix)

                // Optional suffix: f → float32, f32 → float32, f64 → float64
                TypeSymbol floatType = TypeSymbol.Float64;
                if (char.ToLowerInvariant(Current) == 'f')
                {
                    _position++; // consume 'f'
                    if (Current == '3' && Peek(1) == '2')
                    {
                        _position += 2;
                        floatType = TypeSymbol.Float32;
                    }
                    else if (Current == '6' && Peek(1) == '4')
                    {
                        _position += 2;
                        floatType = TypeSymbol.Float64;
                    }
                    else
                    {
                        floatType = TypeSymbol.Float32; // bare 'f' = float32
                    }
                }

                int floatLength = _position - _start;
                string numericText = _text.ToString(_start, numericEnd - _start);

                if (floatType == TypeSymbol.Float32)
                {
                    if (!float.TryParse(numericText, System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out float fv))
                    {
                        _diagnostics.ReportInvalidNumber(CreateErrorLocation(floatLength), numericText, TypeSymbol.Float32);
                    }

                    _value = fv;
                }
                else
                {
                    if (!double.TryParse(numericText, System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out double dv))
                    {
                        _diagnostics.ReportInvalidNumber(CreateErrorLocation(floatLength), numericText, TypeSymbol.Float64);
                    }

                    _value = dv;
                }

                _kind = SyntaxKind.NumberToken;
                return;
            }

            // Decimal integer path
            int decLength = _position - _start;
            string decText = _text.ToString(_start, decLength);

            if (!int.TryParse(decText, out int decValue))
            {
                _diagnostics.ReportInvalidNumber(CreateErrorLocation(decLength), decText, TypeSymbol.Int);
            }

            _value = decValue;
            _kind = SyntaxKind.NumberToken;
        }

        /// <summary>
        /// Reads a raw string literal: text between a line ending in <c>"""</c> and a line starting
        /// with <c>"""</c>, taken exactly as written.
        /// </summary>
        /// <example>
        /// <code>
        /// let usage: string = """
        ///     usage: tool &lt;file&gt;
        ///       -o   "output" path, C:\out\ is fine
        ///     """
        /// </code>
        /// is the two lines <c>usage: tool &lt;file&gt;</c> and <c>  -o   "output" path, C:\out\ is fine</c>
        /// joined by one <c>\n</c>.
        /// </example>
        /// <remarks>
        /// <para>
        /// Nothing inside is an escape: a backslash is a backslash and a quote is a quote. The
        /// content starts on the line after the opening quotes and ends before the line break in
        /// front of the closing line, so there is no leading or trailing newline.
        /// </para>
        /// <para>
        /// The whitespace in front of the closing quotes is the literal's indentation and is removed
        /// from every content line, which is what lets the text sit indented with the code around
        /// it. A line holding only spaces and tabs becomes an empty line; any other line that does
        /// not start with that whitespace is an error. Line breaks become <c>\n</c> whatever the
        /// source file uses, so a program means the same on a CRLF and an LF checkout.
        /// </para>
        /// </remarks>
        private void ReadRawString()
        {
            int openStart = _position;
            int length = _text.Length;

            int cursor = _position + 3;
            while (cursor < length && _text[cursor] is ' ' or '\t')
            {
                cursor++;
            }

            int contentStart = SkipLineBreak(cursor);

            int closeLineStart = -1;
            int closeQuote = -1;
            int lineStart = contentStart;
            while (lineStart < length && closeQuote < 0)
            {
                cursor = lineStart;
                while (cursor < length && _text[cursor] is ' ' or '\t')
                {
                    cursor++;
                }

                if (cursor + 2 < length && _text[cursor] == '"' && _text[cursor + 1] == '"' && _text[cursor + 2] == '"')
                {
                    closeLineStart = lineStart;
                    closeQuote = cursor;
                }
                else
                {
                    while (cursor < length && _text[cursor] is not ('\r' or '\n'))
                    {
                        cursor++;
                    }

                    lineStart = cursor < length ? SkipLineBreak(cursor) : length;
                }
            }

            _kind = SyntaxKind.StringToken;

            if (closeQuote < 0)
            {
                _diagnostics.ReportUnterminatedRawString(new TextLocation(_text, new TextSpan(openStart, 3)));
                _position = length;
                _value = string.Empty;

                return;
            }

            ReadOnlySpan<char> indent = _text.AsSpan(closeLineStart, closeQuote - closeLineStart);
            _stringBuilder.Clear();
            lineStart = contentStart;
            while (lineStart < closeLineStart)
            {
                int lineEnd = lineStart;
                while (_text[lineEnd] is not ('\r' or '\n'))
                {
                    lineEnd++;
                }

                if (lineStart > contentStart)
                {
                    _stringBuilder.Append('\n');
                }

                ReadOnlySpan<char> line = _text.AsSpan(lineStart, lineEnd - lineStart);
                ReadOnlySpan<char> unindented = line.TrimStart(" \t");
                if (unindented.IsEmpty)
                {
                    // Blank: contributes an empty line however much whitespace it holds.
                }
                else if (line.StartsWith(indent, StringComparison.Ordinal))
                {
                    _stringBuilder.Append(line[indent.Length..]);
                }
                else
                {
                    _diagnostics.ReportRawStringIndentation(
                        new TextLocation(_text, new TextSpan(lineStart, line.Length - unindented.Length)));
                    _stringBuilder.Append(unindented);
                }

                lineStart = SkipLineBreak(lineEnd);
            }

            _position = closeQuote + 3;
            _value = _stringBuilder.ToString();
        }

        private void ReadString()
        {
            _position++;

            const int stackBufferSize = 256;
            Span<char> stackBuffer = stackalloc char[stackBufferSize];
            int bufferIndex = 0;
            bool overflowed = false;

            bool done = false;

            while (!done)
            {
                switch (Current)
                {
                    case '\0':
                    case '\r':
                    case '\n':
                        _diagnostics.ReportUnterminatedString(CreateErrorLocation(1));
                        done = true;
                        break;
                    case '"':
                        if (LookAhead == '"')
                        {
                            AppendStringChar(ref stackBuffer, ref bufferIndex, ref overflowed, '"');
                            _position += 2;
                        }
                        else
                        {
                            _position++;
                            done = true;
                        }
                        break;
                    case '\\':
                        AppendStringChar(ref stackBuffer, ref bufferIndex, ref overflowed, ReadEscape());
                        break;
                    default:
                        AppendStringChar(ref stackBuffer, ref bufferIndex, ref overflowed, Current);
                        _position++;
                        break;
                }
            }

            _kind = SyntaxKind.StringToken;
            _value = overflowed ? _stringBuilder.ToString() : new string(stackBuffer[..bufferIndex]);
        }

        private void ReadWhiteSpace()
        {
            while (char.IsWhiteSpace(Current))
            {
                _position++;
            }

            _kind = SyntaxKind.WhitespaceToken;
        }

        private char ReportInvalidEscape(int escapeStart, char c)
        {
            _diagnostics.ReportInvalidEscapeSequence(new TextLocation(_text, new TextSpan(escapeStart, 2)), c);

            return c;
        }

        /// <summary>
        /// The index just past one line break — <c>\r\n</c>, <c>\r</c> or <c>\n</c> — at
        /// <paramref name="index"/>, or <paramref name="index"/> itself when there is none there.
        /// </summary>
        /// <param name="index">An index into the source text, at most its length.</param>
        /// <returns>The index of the first character of the next line.</returns>
        private int SkipLineBreak(int index)
        {
            int length = _text.Length;
            if (index < length && _text[index] == '\r')
            {
                index++;
                if (index < length && _text[index] == '\n')
                {
                    index++;
                }
            }
            else if (index < length && _text[index] == '\n')
            {
                index++;
            }

            return index;
        }

        #endregion

    }
}
