using System.Collections.Immutable;

using ProLang.Symbols;

namespace ProLang.Intermediate
{
    internal sealed class BoundArrayExpression : BoundExpression
    {

        #region Properties

        public ImmutableArray<BoundExpression> Elements { get; }

        public override BoundNodeKind Kind => BoundNodeKind.BoundArrayExpression;

        public override TypeSymbol Type { get; }

        #endregion

        #region Constructors

        public BoundArrayExpression(ImmutableArray<BoundExpression> elements, TypeSymbol type)
        {
            Elements = elements;
            Type = type;
        }

        #endregion

    }
}
