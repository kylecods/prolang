using ProLang.Symbols;

namespace ProLang.Intermediate
{
    internal sealed class BoundGotoStatement : BoundStatement
    {

        #region Properties

        public BoundLabel BoundLabel { get; }

        public override BoundNodeKind Kind => BoundNodeKind.GotoStatement;

        #endregion

        #region Constructors

        public BoundGotoStatement(BoundLabel boundLabel)
        {
            BoundLabel = boundLabel;
        }

        #endregion

    }
}
