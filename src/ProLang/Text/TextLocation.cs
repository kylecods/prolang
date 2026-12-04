namespace ProLang.Text
{
    public struct TextLocation
    {

        #region Properties

        public int EndCharacter => Span.End - Text.Lines[EndLine].Start;

        public int EndLine => Text.GetLineIndex(Span.End);

        public string FileName => Text.FileName;

        public TextSpan Span { get; }

        public int StartCharacter => Span.Start - Text.Lines[StartLine].Start;

        public int StartLine => Text.GetLineIndex(Span.Start);

        public SourceText Text { get; }

        #endregion

        #region Constructors

        public TextLocation(SourceText text, TextSpan span)
        {
            Text = text;
            Span = span;
        }

        #endregion

    }
}
