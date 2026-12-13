
using ProLang.Symbols;

namespace ProLang.Intermediate
{
    internal sealed class BoundForStatement : BoundLoopStatement
    {

        #region Properties

        public BoundStatement Body { get; }

        public override BoundNodeKind Kind => BoundNodeKind.ForStatement;

        public BoundExpression LowerBound { get; }

        public BoundExpression UpperBound { get; }

        public VariableSymbol Variable { get; }

        #endregion

        #region Constructors

        public BoundForStatement(VariableSymbol variable, BoundExpression lowerBound, BoundExpression upperBound, BoundStatement body, BoundLabel breakLabel, BoundLabel continueLabel) : base(breakLabel, continueLabel)
        {
            Variable = variable;
            LowerBound = lowerBound;
            UpperBound = upperBound;
            Body = body;
        }

        #endregion

    }
}
