namespace ProLang.Text
{
    public sealed class TextLine
    {

        #region Properties

        public int End => Start + Length;

        public int Length { get; }

        public int LengthIncludingLineBreak { get; }

        public TextSpan Span => new TextSpan(Start, Length);

        public TextSpan SpanIncludingLineBreak => new TextSpan(Start, LengthIncludingLineBreak);

        public int Start { get; }

        public SourceText Text { get; }

        #endregion

        #region Constructors

        public TextLine(SourceText text, int start, int length, int lengthIncludingLineBreak)
        {
            Text = text;
            Start = start;
            Length = length;
            LengthIncludingLineBreak = lengthIncludingLineBreak;
        }

        #endregion

        #region Public Methods

        public override string ToString()
        {
            return Text.ToString(Span);
        }

        #endregion

    }
}
