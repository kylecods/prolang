namespace ProLang.Intermediate
{
    internal class BoundLabelStatement : BoundStatement
    {

        #region Properties

        public BoundLabel BoundLabel { get; }

        public override BoundNodeKind Kind => BoundNodeKind.LabelStatement;

        #endregion

        #region Constructors

        public BoundLabelStatement(BoundLabel boundLabel)
        {
            BoundLabel = boundLabel;
        }

        #endregion

    }
}
