using ProLang.Symbols;

namespace ProLang.Intermediate
{
    /// <summary>
    /// Bound form of a fixed-array repeat initializer <c>[value; count]</c>.
    /// </summary>
    internal sealed class BoundArrayRepeatExpression : BoundExpression
    {

        #region Properties

        public int Count { get; }

        public FixedArrayTypeSymbol FixedType { get; }

        public override BoundNodeKind Kind => BoundNodeKind.BoundArrayRepeatExpression;

        public override TypeSymbol Type => FixedType;

        public BoundExpression Value { get; }

        #endregion

        #region Constructors

        public BoundArrayRepeatExpression(BoundExpression value, int count, FixedArrayTypeSymbol fixedType)
        {
            ArgumentNullException.ThrowIfNull(value);
            ArgumentNullException.ThrowIfNull(fixedType);
            ArgumentOutOfRangeException.ThrowIfNegative(count);

            Value = value;
            Count = count;
            FixedType = fixedType;
        }

        #endregion

    }

    /// <summary>
    /// Bound form of <c>.len</c> or <c>.length()</c> on a fixed array, slice, or legacy array.
    /// </summary>
    internal sealed class BoundLengthExpression : BoundExpression
    {

        #region Properties

        public override BoundNodeKind Kind => BoundNodeKind.BoundLengthExpression;

        public BoundExpression Target { get; }

        public override TypeSymbol Type => TypeSymbol.Int;

        #endregion

        #region Constructors

        public BoundLengthExpression(BoundExpression target)
        {
            ArgumentNullException.ThrowIfNull(target);

            Target = target;
        }

        #endregion

    }

    /// <summary>
    /// Bound form of a sub-slice expression <c>target[start..end]</c>.
    /// </summary>
    internal sealed class BoundSliceExpression : BoundExpression
    {

        #region Properties

        public BoundExpression? End { get; }

        public override BoundNodeKind Kind => BoundNodeKind.BoundSliceExpression;

        public SliceTypeSymbol SliceType { get; }

        public BoundExpression? Start { get; }

        public BoundExpression Target { get; }

        public override TypeSymbol Type => SliceType;

        #endregion

        #region Constructors

        public BoundSliceExpression(
            BoundExpression target,
            BoundExpression? start,
            BoundExpression? end,
            SliceTypeSymbol sliceType)
        {
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(sliceType);

            Target = target;
            Start = start;
            End = end;
            SliceType = sliceType;
        }

        #endregion

    }

    /// <summary>
    /// Bound form of <c>slice_alloc&lt;T&gt;(count)</c>, allocating a zero-initialized mutable slice <c>mut [T]</c>.
    /// </summary>
    internal sealed class BoundSliceAllocExpression : BoundExpression
    {

        #region Properties

        public TypeSymbol ElementType { get; }

        public override BoundNodeKind Kind => BoundNodeKind.BoundSliceAllocExpression;

        public BoundExpression SizeExpression { get; }

        public SliceTypeSymbol SliceType { get; }

        public override TypeSymbol Type => SliceType;

        #endregion

        #region Constructors

        public BoundSliceAllocExpression(TypeSymbol elementType, BoundExpression sizeExpression)
        {
            ArgumentNullException.ThrowIfNull(elementType);
            ArgumentNullException.ThrowIfNull(sizeExpression);

            ElementType = elementType;
            SizeExpression = sizeExpression;
            SliceType = new SliceTypeSymbol(elementType, isMutable: true);
        }

        #endregion

    }
}
