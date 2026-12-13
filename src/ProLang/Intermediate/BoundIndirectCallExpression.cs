using System.Collections.Immutable;

using ProLang.Symbols;

namespace ProLang.Intermediate
{
    /// <summary>
    /// A call through a function value rather than to a named function: <c>paint(surface, 0)</c> where
    /// <c>paint</c> is a parameter of function type.
    /// </summary>
    internal sealed class BoundIndirectCallExpression : BoundExpression
    {

        #region Properties

        public ImmutableArray<BoundExpression> Arguments { get; }

        public FunctionTypeSymbol FunctionType { get; }

        public override BoundNodeKind Kind => BoundNodeKind.BoundIndirectCallExpression;

        /// <summary>The expression producing the function value — in practice a variable or parameter.</summary>
        public BoundExpression Target { get; }

        public override TypeSymbol Type => FunctionType.ReturnType;

        #endregion

        #region Constructors

        public BoundIndirectCallExpression(BoundExpression target, FunctionTypeSymbol functionType,
            ImmutableArray<BoundExpression> arguments)
        {
            Target = target;
            FunctionType = functionType;
            Arguments = arguments;
        }

        #endregion

    }
}
