using System.Collections.Immutable;

namespace ProLang.Text
{
    public sealed class SourceText
    {

        #region Fields

        private readonly string _text;

        #endregion

        #region Properties

        public string FileName { get; }

        public int Length => _text.Length;

        public ImmutableArray<TextLine> Lines { get; }

        public char this[int index] => _text[index];

        #endregion

        #region Constructors

        private SourceText(string text, string fileName)
        {
            _text = text;
            FileName = fileName;
            Lines = ParseLines(this, text);
        }

        #endregion

        #region Public Methods

        public ReadOnlySpan<char> AsSpan(int start, int length) => _text.AsSpan(start, length);

        public static SourceText From(string text, string fileName = "")
        {
            ArgumentNullException.ThrowIfNull(text);
            ArgumentNullException.ThrowIfNull(fileName);

            return new SourceText(text, fileName);
        }

        public int GetLineIndex(int position)
        {
            int lower = 0;
            int upper = Lines.Length - 1;

            while (lower <= upper)
            {
                int index = lower + (upper - lower) / 2;
                int start = Lines[index].Start;

                if (position == start)
                {
                    return index;
                }

                if (start > position)
                {
                    upper = index - 1;
                }
                else
                {
                    lower = index + 1;
                }
            }

            return lower - 1;
        }

        /// <summary>
        /// The inverse of <see cref="GetLineIndex"/>: the absolute offset of a line and character.
        /// </summary>
        /// <remarks>
        /// Clamps rather than throws. Every editor request arrives as a line and a character, and a
        /// client that is a keystroke ahead of the server will ask about a position that no longer
        /// exists. Answering with the nearest valid offset is right; taking the server down is not.
        /// </remarks>
        public int GetPosition(int line, int character)
        {
            if (Lines.Length == 0)
            {
                return 0;
            }

            int lineIndex = Math.Clamp(line, 0, Lines.Length - 1);
            TextLine textLine = Lines[lineIndex];

            return Math.Clamp(textLine.Start + character, textLine.Start, textLine.End);
        }

        public override string ToString() => _text;

        public string ToString(int start, int length) => _text.Substring(start, length);

        public string ToString(TextSpan span) => ToString(span.Start, span.Length);

        #endregion

        #region Private Methods

        private static void AddLine(ImmutableArray<TextLine>.Builder result, SourceText sourceText, int position, int lineStart, int lineBreakWidth)
        {
            int lineLength = position - lineStart;

            int lineLengthIncludingLineBreak = lineLength + lineBreakWidth;

            TextLine line = new TextLine(sourceText, lineStart, lineLength, lineLengthIncludingLineBreak);

            result.Add(line);
        }

        private static int GetLineBreakWidth(string text, int position)
        {
            char c = text[position];
            char l = position + 1 >= text.Length ? '\0' : text[position + 1];

            if (c == '\r' && l == '\n')
            {
                return 2;
            }

            if (c == '\r' || c == '\n')
            {
                return 1;
            }

            return 0;
        }

        private static ImmutableArray<TextLine> ParseLines(SourceText sourceText, string text)
        {
            ImmutableArray<TextLine>.Builder result = ImmutableArray.CreateBuilder<TextLine>();

            int position = 0;
            int lineStart = 0;

            while (position < text.Length)
            {
                int lineBreakWidth = GetLineBreakWidth(text, position);

                if (lineBreakWidth == 0)
                {
                    position++;
                }
                else
                {
                    AddLine(result, sourceText, position, lineStart, lineBreakWidth);

                    position += lineBreakWidth;

                    lineStart = position;
                }
            }

            // Unconditionally, not `if (position > lineStart)`. A file ending in a line break ends on
            // an empty final line, and that line is a real place a cursor can be — it is where every
            // editor puts you after pressing Enter at the end of a file. Emitting it only when it has
            // content meant `Lines` was short by one for almost every file in the repository, and a
            // position on that line indexed past the end of the array.
            AddLine(result, sourceText, position, lineStart, 0);

            return result.ToImmutable();
        }

        #endregion

    }
}
