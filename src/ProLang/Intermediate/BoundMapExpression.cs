using System.Collections.Immutable;

using ProLang.Symbols;

namespace ProLang.Intermediate
{
    internal sealed class BoundMapExpression : BoundExpression
    {

        #region Properties

        public ImmutableArray<(BoundExpression Key, BoundExpression Value)> Entries { get; }

        public override BoundNodeKind Kind => BoundNodeKind.BoundMapExpression;

        public override TypeSymbol Type { get; }

        #endregion

        #region Constructors

        public BoundMapExpression(ImmutableArray<(BoundExpression Key, BoundExpression Value)> entries, TypeSymbol type)
        {
            Entries = entries;
            Type = type;
        }

        #endregion

    }
}
