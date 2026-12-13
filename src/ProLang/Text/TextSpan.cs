namespace ProLang.Text
{
    public struct TextSpan
    {

        #region Properties

        public int End => Start + Length;

        public int Length { get; }

        public int Start { get; }

        #endregion

        #region Constructors

        public TextSpan(int start, int length)
        {
            Start = start;
            Length = length;
        }

        #endregion

        #region Public Methods

        public static TextSpan FromBounds(int start, int end)
        {
            int length = end - start;

            return new TextSpan(start, length);
        }

        #endregion

    }
}
