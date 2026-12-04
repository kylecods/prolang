using System.Collections.Immutable;

using ProLang.Symbols;

namespace ProLang.Intermediate
{
    internal sealed class BoundCallExpression : BoundExpression
    {

        #region Properties

        public ImmutableArray<BoundExpression> Arguments { get; }

        public FunctionSymbol Function { get; }

        public override BoundNodeKind Kind => BoundNodeKind.BoundCallExpression;

        public override TypeSymbol Type => Function.Type;

        #endregion

        #region Constructors

        public BoundCallExpression(FunctionSymbol function, ImmutableArray<BoundExpression> arguments)
        {
            Function = function;

            Arguments = arguments;
        }

        #endregion

    }
}
