using ProLang.Symbols;

namespace ProLang.Intermediate
{
    internal sealed class BoundVariableExpression : BoundExpression
    {

        #region Properties

        public override BoundNodeKind Kind => BoundNodeKind.BoundVariableExpression;

        public override TypeSymbol Type => Variable.Type;

        public VariableSymbol Variable { get; }

        #endregion

        #region Constructors

        public BoundVariableExpression(VariableSymbol variable)
        {
            Variable = variable;
        }

        #endregion

    }
}
