using ProLang.Symbols;

namespace ProLang.Intermediate
{
    /// <summary>
    /// Bound form of <c>prolang_hash&lt;T&gt;(x)</c> for primitive, enum, and string types.
    /// </summary>
    /// <remarks>
    /// User <c>struct</c> and <c>class</c> types resolve directly to a <see cref="BoundCallExpression"/>
    /// targeting their <c>imp</c> <c>hash(self)</c> method during binding.
    /// </remarks>
    internal sealed class BoundHashExpression : BoundExpression
    {

        #region Properties

        public override BoundNodeKind Kind => BoundNodeKind.BoundHashExpression;

        public BoundExpression Operand { get; }

        public override TypeSymbol Type => TypeSymbol.Int;

        public TypeSymbol ValueType { get; }

        #endregion

        #region Constructors

        public BoundHashExpression(BoundExpression operand, TypeSymbol valueType)
        {
            ArgumentNullException.ThrowIfNull(operand);
            ArgumentNullException.ThrowIfNull(valueType);

            Operand = operand;
            ValueType = valueType;
        }

        #endregion

    }
}
