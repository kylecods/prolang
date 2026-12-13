using ProLang.Symbols;

namespace ProLang.Intermediate
{
    internal abstract class BoundExpression : BoundNode
    {

        #region Properties

        public abstract TypeSymbol Type { get; }

        #endregion

    }
}
