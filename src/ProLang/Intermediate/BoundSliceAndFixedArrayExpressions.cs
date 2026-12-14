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
}
