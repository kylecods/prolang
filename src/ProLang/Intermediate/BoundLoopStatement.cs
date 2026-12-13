namespace ProLang.Intermediate
{
    internal abstract class BoundLoopStatement : BoundStatement
    {

        #region Properties

        public BoundLabel BreakLabel { get; }

        public BoundLabel ContinueLabel { get; }

        #endregion

        #region Constructors

        protected BoundLoopStatement(BoundLabel breakLabel, BoundLabel continueLabel)
        {
            BreakLabel = breakLabel;
            ContinueLabel = continueLabel;
        }

        #endregion

    }
}
