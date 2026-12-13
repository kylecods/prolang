using ProLang.Symbols;

namespace ProLang.Intermediate
{
    internal sealed class BoundAssignmentExpression : BoundExpression
    {

        #region Properties

        public BoundExpression Expression { get; }

        public override BoundNodeKind Kind => BoundNodeKind.BoundAssignmentExpression;

        public override TypeSymbol Type => Expression.Type;

        public VariableSymbol Variable { get; }

        #endregion

        #region Constructors

        public BoundAssignmentExpression(VariableSymbol variable, BoundExpression expression)
        {
            Variable = variable;
            Expression = expression;
        }

        #endregion

    }
}
