using System.Collections.Immutable;

namespace ProLang.Symbols
{
    /// <summary>
    /// A Silk-style fixed-size inline array type, <c>[T; N]</c>, with a compile-time constant length.
    /// </summary>
    /// <remarks>
    /// Carries <see cref="ElementType"/> in <see cref="TypeSymbol.TypeArguments"/> and overrides
    /// <see cref="WithArgs"/> so generic type substitution preserves fixed-array lengths automatically.
    /// </remarks>
    public sealed class FixedArrayTypeSymbol : TypeSymbol
    {

        #region Properties

        public TypeSymbol ElementType { get; }

        public int Length { get; }

        #endregion

        #region Constructors

        public FixedArrayTypeSymbol(TypeSymbol elementType, int length)
            : base($"[{elementType}; {length}]", ImmutableArray.Create(elementType))
        {
            ArgumentNullException.ThrowIfNull(elementType);
            ArgumentOutOfRangeException.ThrowIfNegative(length);

            ElementType = elementType;
            Length = length;
        }

        #endregion

        #region Public Methods

        public override bool Equals(object? obj)
        {
            return obj is FixedArrayTypeSymbol other
                && Length == other.Length
                && ElementType == other.ElementType;
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(nameof(FixedArrayTypeSymbol), ElementType, Length);
        }

        public override string ToString()
        {
            return $"[{ElementType}; {Length}]";
        }

        public override TypeSymbol WithArgs(params TypeSymbol[] args)
        {
            ArgumentNullException.ThrowIfNull(args);
            if (args.Length != 1)
            {
                throw new ArgumentException("Fixed array type expects exactly 1 element type argument.", nameof(args));
            }

            return new FixedArrayTypeSymbol(args[0], Length);
        }

        #endregion

    }

    /// <summary>
    /// A Silk-style contiguous slice view type: read-only <c>[T]</c> or mutable <c>mut [T]</c>.
    /// </summary>
    /// <remarks>
    /// Carries <see cref="ElementType"/> in <see cref="TypeSymbol.TypeArguments"/> and overrides
    /// <see cref="WithArgs"/> so generic type substitution preserves slice mutability automatically.
    /// </remarks>
    public sealed class SliceTypeSymbol : TypeSymbol
    {

        #region Properties

        public TypeSymbol ElementType { get; }

        public bool IsMutable { get; }

        #endregion

        #region Constructors

        public SliceTypeSymbol(TypeSymbol elementType, bool isMutable)
            : base(isMutable ? $"mut [{elementType}]" : $"[{elementType}]", ImmutableArray.Create(elementType))
        {
            ArgumentNullException.ThrowIfNull(elementType);

            ElementType = elementType;
            IsMutable = isMutable;
        }

        #endregion

        #region Public Methods

        public override bool Equals(object? obj)
        {
            return obj is SliceTypeSymbol other
                && IsMutable == other.IsMutable
                && ElementType == other.ElementType;
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(nameof(SliceTypeSymbol), ElementType, IsMutable);
        }

        public override string ToString()
        {
            return IsMutable ? $"mut [{ElementType}]" : $"[{ElementType}]";
        }

        public override TypeSymbol WithArgs(params TypeSymbol[] args)
        {
            ArgumentNullException.ThrowIfNull(args);
            if (args.Length != 1)
            {
                throw new ArgumentException("Slice type expects exactly 1 element type argument.", nameof(args));
            }

            return new SliceTypeSymbol(args[0], IsMutable);
        }

        #endregion

    }

    /// <summary>
    /// A raw unmanaged pointer type: read-only <c>*T</c> or mutable <c>*mut T</c>.
    /// </summary>
    /// <remarks>
    /// Carries <see cref="ElementType"/> in <see cref="TypeSymbol.TypeArguments"/> and overrides
    /// <see cref="WithArgs"/> so generic substitution preserves pointer mutability automatically.
    /// </remarks>
    public sealed class PointerTypeSymbol : TypeSymbol
    {

        #region Properties

        public TypeSymbol ElementType { get; }

        public bool IsMutable { get; }

        #endregion

        #region Constructors

        public PointerTypeSymbol(TypeSymbol elementType, bool isMutable)
            : base(isMutable ? $"*mut {elementType}" : $"*{elementType}", ImmutableArray.Create(elementType))
        {
            ArgumentNullException.ThrowIfNull(elementType);

            ElementType = elementType;
            IsMutable = isMutable;
        }

        #endregion

        #region Public Methods

        public override bool Equals(object? obj)
        {
            return obj is PointerTypeSymbol other
                && IsMutable == other.IsMutable
                && ElementType == other.ElementType;
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(nameof(PointerTypeSymbol), ElementType, IsMutable);
        }

        public override string ToString()
        {
            return IsMutable ? $"*mut {ElementType}" : $"*{ElementType}";
        }

        public override TypeSymbol WithArgs(params TypeSymbol[] args)
        {
            ArgumentNullException.ThrowIfNull(args);
            if (args.Length != 1)
            {
                throw new ArgumentException("Pointer type expects exactly 1 element type argument.", nameof(args));
            }

            return new PointerTypeSymbol(args[0], IsMutable);
        }

        #endregion

    }
}
