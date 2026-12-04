using ProLang.Symbols;

namespace ProLang.Intermediate
{
    internal class BoundErrorExpression : BoundExpression
    {

        #region Properties

        public override BoundNodeKind Kind => BoundNodeKind.BoundErrorExpression;

        public override TypeSymbol Type => TypeSymbol.Error;

        #endregion

    }
}
