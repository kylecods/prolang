using System.Collections.Immutable;
using System.Text;

using ProLang.Lsp.Protocol;
using ProLang.Lsp.Workspace;
using ProLang.Syntax;
using ProLang.Text;

namespace ProLang.Lsp.Handlers
{
    /// <summary>
    /// Formats ProLang source documents by re-indenting lines from the token stream while preserving
    /// multi-line block comments, raw string literals, line endings, and trailing newlines.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Deliberately indentation and trailing-whitespace only. A formatter that also rewrites tokens
    /// inside a line has to reproduce every construct in the language exactly, and getting one wrong
    /// silently rewrites working code. Indentation is mechanical, is driven by real lexer tokens so
    /// delimiters inside strings and comments are ignored, and preserves raw strings and multi-line
    /// block comments verbatim.
    /// </para>
    /// </remarks>
    internal static class FormattingHandler
    {

        #region Public Methods

        /// <summary>
        /// Produces LSP <see cref="TextEdit"/> entries to format <paramref name="analysis"/> using
        /// <paramref name="options"/>, or an empty list when the document is already formatted.
        /// </summary>
        /// <param name="analysis">Analyzed document containing the source text to format.</param>
        /// <param name="options">Indentation options requested by the client.</param>
        /// <returns>Zero or one whole-document replacement edit.</returns>
        public static List<TextEdit> Format(Analysis analysis, FormattingOptions options)
        {
            ArgumentNullException.ThrowIfNull(analysis);
            ArgumentNullException.ThrowIfNull(options);

            SourceText text = analysis.Text;
            string formatted = Reindent(text, options);

            if (string.Equals(formatted, text.ToString(), StringComparison.Ordinal))
            {
                return [];
            }

            TextLine lastLine = text.Lines[^1];

            return
            [
                new TextEdit
                {
                    Range = new Protocol.Range
                    {
                        Start = new Protocol.Position { Line = 0, Character = 0 },
                        End = new Protocol.Position
                        {
                            Line = text.Lines.Length - 1,
                            Character = lastLine.End - lastLine.Start,
                        },
                    },
                    NewText = formatted,
                },
            ];
        }

        /// <summary>
        /// Re-indents <paramref name="text"/> from its token stream, trimming trailing horizontal
        /// whitespace on code lines while leaving multi-line block comments and raw string literals
        /// untouched.
        /// </summary>
        /// <param name="text">Source text to format.</param>
        /// <param name="options">Indentation width and space/tab preference.</param>
        /// <returns>The formatted ProLang source text.</returns>
        /// <remarks>
        /// Indentation depth counts distinct opening lines on the active delimiter stack
        /// (<c>{</c>, <c>(</c>, <c>[</c>), so a struct literal opened inside a call on the same line
        /// indents by one level rather than two, and continuation lines starting with <c>&amp;&amp;</c>,
        /// <c>||</c>, or <c>+</c> outside parentheses indent by one level.
        /// </remarks>
        public static string Reindent(SourceText text, FormattingOptions options)
        {
            ArgumentNullException.ThrowIfNull(text);
            ArgumentNullException.ThrowIfNull(options);

            string unit = options.InsertSpaces ? new string(' ', Math.Max(1, options.TabSize)) : "\t";
            string newline = DominantLineEnding(text);
            int lineCount = text.Lines.Length;
            int[] depthAt = new int[lineCount];
            bool[] verbatimLines = new bool[lineCount];

            ComputeLineLayout(text, depthAt, verbatimLines);

            StringBuilder builder = new StringBuilder(text.Length);

            for (int i = 0; i < lineCount; i++)
            {
                TextLine line = text.Lines[i];

                if (verbatimLines[i])
                {
                    builder.Append(text.AsSpan(line.Start, line.Length));
                }
                else
                {
                    ReadOnlySpan<char> content = text.AsSpan(line.Start, line.Length).Trim(" \t");

                    // A blank line stays blank rather than becoming a line of spaces.
                    if (content.Length > 0)
                    {
                        for (int d = 0; d < depthAt[i]; d++)
                        {
                            builder.Append(unit);
                        }

                        builder.Append(content);
                    }
                }

                if (i < lineCount - 1)
                {
                    builder.Append(newline);
                }
            }

            return builder.ToString();
        }

        #endregion

        #region Private Methods

        private static void ComputeLineLayout(SourceText text, int[] depths, bool[] verbatimLines)
        {
            ImmutableArray<SyntaxToken> tokens = SyntaxTree.ParseTokens(text);
            List<(SyntaxKind Opener, int Line)> stack = new List<(SyntaxKind Opener, int Line)>();
            int lineCount = text.Lines.Length;
            int tokenIndex = 0;

            for (int line = 0; line < lineCount; line++)
            {
                bool depthRecorded = false;

                while (tokenIndex < tokens.Length)
                {
                    SyntaxToken token = tokens[tokenIndex];

                    if (token.Kind == SyntaxKind.EofToken)
                    {
                        break;
                    }

                    int startLine = text.GetLineIndex(token.Position);

                    if (startLine > line)
                    {
                        break;
                    }

                    tokenIndex++;

                    int endLine = token.Span.Length > 0 ? text.GetLineIndex(token.Span.End - 1) : startLine;

                    if (endLine > startLine && IsVerbatimMultilineToken(token))
                    {
                        int clampedEnd = Math.Min(endLine, lineCount - 1);

                        for (int ln = startLine + 1; ln <= clampedEnd; ln++)
                        {
                            verbatimLines[ln] = true;
                        }
                    }

                    if (token.Kind == SyntaxKind.WhitespaceToken)
                    {
                        continue;
                    }

                    if (!verbatimLines[line] && !depthRecorded && IsClosingDelimiter(token.Kind))
                    {
                        PopMatching(stack, MatchingOpener(token.Kind));
                        continue;
                    }

                    if (!verbatimLines[line] && !depthRecorded)
                    {
                        int lineDepth = CountDistinctLines(stack);

                        if (IsContinuationOperator(token.Kind) && IsBlockOrTopLevel(stack))
                        {
                            lineDepth++;
                        }

                        depths[line] = lineDepth;
                        depthRecorded = true;
                    }

                    if (IsOpeningDelimiter(token.Kind))
                    {
                        stack.Add((token.Kind, line));
                    }
                    else if (IsClosingDelimiter(token.Kind))
                    {
                        PopMatching(stack, MatchingOpener(token.Kind));
                    }
                }

                if (!verbatimLines[line] && !depthRecorded)
                {
                    depths[line] = CountDistinctLines(stack);
                }
            }
        }

        private static int CountDistinctLines(List<(SyntaxKind Opener, int Line)> stack)
        {
            int count = 0;
            int lastLine = -1;

            for (int i = 0; i < stack.Count; i++)
            {
                int openerLine = stack[i].Line;

                if (openerLine != lastLine)
                {
                    count++;
                    lastLine = openerLine;
                }
            }

            return count;
        }

        /// <summary>
        /// The line ending the document already uses.
        /// </summary>
        /// <remarks>
        /// Formatting re-emits every line, so writing <c>\n</c> unconditionally would silently rewrite
        /// the line endings of every file on Windows — turning a one-line indentation fix into a diff
        /// touching the whole file.
        /// </remarks>
        private static string DominantLineEnding(SourceText text)
        {
            foreach (TextLine line in text.Lines)
            {
                int width = line.LengthIncludingLineBreak - line.Length;

                if (width > 0)
                {
                    return width == 2 ? "\r\n" : text.ToString(line.Start + line.Length, width);
                }
            }

            return Environment.NewLine;
        }

        private static bool IsBlockOrTopLevel(List<(SyntaxKind Opener, int Line)> stack)
        {
            return stack.Count == 0 || stack[^1].Opener == SyntaxKind.LeftCurlyToken;
        }

        private static bool IsClosingDelimiter(SyntaxKind kind)
        {
            return kind is SyntaxKind.RightCurlyToken
                or SyntaxKind.RightParenthesisToken
                or SyntaxKind.RightBracketToken;
        }

        private static bool IsContinuationOperator(SyntaxKind kind)
        {
            return kind is SyntaxKind.AmpersandAmpersandToken
                or SyntaxKind.PipePipeToken
                or SyntaxKind.PlusToken;
        }

        private static bool IsOpeningDelimiter(SyntaxKind kind)
        {
            return kind is SyntaxKind.LeftCurlyToken
                or SyntaxKind.LeftParenthesisToken
                or SyntaxKind.LeftBracketToken;
        }

        private static bool IsVerbatimMultilineToken(SyntaxToken token)
        {
            if (token.Kind == SyntaxKind.StringToken)
            {
                return true;
            }

            return token.Kind == SyntaxKind.WhitespaceToken
                && token.Text.StartsWith("/*", StringComparison.Ordinal);
        }

        private static SyntaxKind MatchingOpener(SyntaxKind closer)
        {
            return closer switch
            {
                SyntaxKind.RightCurlyToken => SyntaxKind.LeftCurlyToken,
                SyntaxKind.RightParenthesisToken => SyntaxKind.LeftParenthesisToken,
                SyntaxKind.RightBracketToken => SyntaxKind.LeftBracketToken,
                _ => SyntaxKind.BadToken,
            };
        }

        private static void PopMatching(List<(SyntaxKind Opener, int Line)> stack, SyntaxKind expectedOpener)
        {
            for (int i = stack.Count - 1; i >= 0; i--)
            {
                if (stack[i].Opener == expectedOpener)
                {
                    stack.RemoveRange(i, stack.Count - i);

                    return;
                }

                // A stray ')' or ']' must not pop an enclosing '{' block.
                if (expectedOpener != SyntaxKind.LeftCurlyToken && stack[i].Opener == SyntaxKind.LeftCurlyToken)
                {
                    return;
                }
            }
        }

        #endregion

    }
}
