using System.Collections.Immutable;

using ProLang.Symbols;

namespace ProLang.Intermediate
{
    internal sealed class BoundStructCreationExpression : BoundExpression
    {

        #region Properties

        public ImmutableArray<BoundExpression> FieldValues { get; }

        public override BoundNodeKind Kind => BoundNodeKind.BoundStructCreationExpression;

        public StructSymbol StructType { get; }

        public override TypeSymbol Type => StructType;

        #endregion

        #region Constructors

        public BoundStructCreationExpression(StructSymbol structType, ImmutableArray<BoundExpression> fieldValues)
        {
            StructType = structType;
            FieldValues = fieldValues;
        }

        #endregion

    }
}
