using ProLang.Symbols;

namespace ProLang.Intermediate
{
    internal sealed class BoundArrayNewExpression : BoundExpression
    {

        #region Properties

        public TypeSymbol ElementType { get; }

        public override BoundNodeKind Kind => BoundNodeKind.BoundArrayNewExpression;

        public BoundExpression SizeExpression { get; }

        public override TypeSymbol Type { get; }

        #endregion

        #region Constructors

        public BoundArrayNewExpression(TypeSymbol elementType, BoundExpression sizeExpression)
        {
            ElementType = elementType;
            SizeExpression = sizeExpression;
            Type = TypeSymbol.Array.WithArgs(elementType);
        }

        #endregion

    }
}
