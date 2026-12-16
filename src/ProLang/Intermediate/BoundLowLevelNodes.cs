using System.Collections.Immutable;

using ProLang.Symbols;

namespace ProLang.Intermediate
{
    /// <summary>
    /// Bound form of <c>&amp;expr</c> or <c>&amp;mut expr</c>, taking a raw unmanaged pointer to storage.
    /// </summary>
    internal sealed class BoundAddressOfExpression : BoundExpression
    {

        #region Properties

        public override BoundNodeKind Kind => BoundNodeKind.BoundAddressOfExpression;

        public BoundExpression Operand { get; }

        public PointerTypeSymbol PointerType { get; }

        public override TypeSymbol Type => PointerType;

        #endregion

        #region Constructors

        public BoundAddressOfExpression(BoundExpression operand, PointerTypeSymbol pointerType)
        {
            ArgumentNullException.ThrowIfNull(operand);
            ArgumentNullException.ThrowIfNull(pointerType);

            Operand = operand;
            PointerType = pointerType;
        }

        #endregion

    }

    /// <summary>
    /// Bound form of an <c>allegrex_*</c> hardware intrinsic call.
    /// </summary>
    internal sealed class BoundAllegrexIntrinsicExpression : BoundExpression
    {

        #region Properties

        public ImmutableArray<BoundExpression> Arguments { get; }

        public string IntrinsicName { get; }

        public override BoundNodeKind Kind => BoundNodeKind.BoundAllegrexIntrinsicExpression;

        public override TypeSymbol Type { get; }

        #endregion

        #region Constructors

        public BoundAllegrexIntrinsicExpression(
            string intrinsicName,
            ImmutableArray<BoundExpression> arguments,
            TypeSymbol returnType)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(intrinsicName);
            ArgumentNullException.ThrowIfNull(returnType);

            IntrinsicName = intrinsicName;
            Arguments = arguments;
            Type = returnType;
        }

        #endregion

    }

    /// <summary>
    /// Bound form of an inline <c>asm { "..." }</c> statement.
    /// </summary>
    internal sealed class BoundAsmStatement : BoundStatement
    {

        #region Properties

        public ImmutableArray<string> Instructions { get; }

        public override BoundNodeKind Kind => BoundNodeKind.AsmStatement;

        #endregion

        #region Constructors

        public BoundAsmStatement(ImmutableArray<string> instructions)
        {
            Instructions = instructions.IsDefault ? ImmutableArray<string>.Empty : instructions;
        }

        #endregion

    }

    /// <summary>
    /// Bound form of a raw pointer dereference (<c>p.*</c> or <c>*p</c>) reading the pointee value.
    /// </summary>
    internal sealed class BoundDereferenceExpression : BoundExpression
    {

        #region Properties

        public override BoundNodeKind Kind => BoundNodeKind.BoundDereferenceExpression;

        public BoundExpression Operand { get; }

        public PointerTypeSymbol PointerType { get; }

        public override TypeSymbol Type => PointerType.ElementType;

        #endregion

        #region Constructors

        public BoundDereferenceExpression(BoundExpression operand, PointerTypeSymbol pointerType)
        {
            ArgumentNullException.ThrowIfNull(operand);
            ArgumentNullException.ThrowIfNull(pointerType);

            Operand = operand;
            PointerType = pointerType;
        }

        #endregion

    }

    /// <summary>
    /// Bound form of writing through a mutable raw pointer (<c>p.* = val</c> or <c>*p = val</c>).
    /// </summary>
    internal sealed class BoundDereferenceAssignmentExpression : BoundExpression
    {

        #region Properties

        public override BoundNodeKind Kind => BoundNodeKind.BoundDereferenceAssignmentExpression;

        public BoundExpression Pointer { get; }

        public PointerTypeSymbol PointerType { get; }

        public override TypeSymbol Type => PointerType.ElementType;

        public BoundExpression Value { get; }

        #endregion

        #region Constructors

        public BoundDereferenceAssignmentExpression(
            BoundExpression pointer,
            PointerTypeSymbol pointerType,
            BoundExpression value)
        {
            ArgumentNullException.ThrowIfNull(pointer);
            ArgumentNullException.ThrowIfNull(pointerType);
            ArgumentNullException.ThrowIfNull(value);

            Pointer = pointer;
            PointerType = pointerType;
            Value = value;
        }

        #endregion

    }

    /// <summary>
    /// Bound form of pointer offset arithmetic (<c>ptr + n</c> or <c>ptr - n</c>), scaled by element stride.
    /// </summary>
    internal sealed class BoundPointerArithmeticExpression : BoundExpression
    {

        #region Properties

        public bool IsSubtract { get; }

        public override BoundNodeKind Kind => BoundNodeKind.BoundPointerArithmeticExpression;

        public BoundExpression Offset { get; }

        public BoundExpression Pointer { get; }

        public PointerTypeSymbol PointerType { get; }

        public override TypeSymbol Type => PointerType;

        #endregion

        #region Constructors

        public BoundPointerArithmeticExpression(
            BoundExpression pointer,
            BoundExpression offset,
            bool isSubtract,
            PointerTypeSymbol pointerType)
        {
            ArgumentNullException.ThrowIfNull(pointer);
            ArgumentNullException.ThrowIfNull(offset);
            ArgumentNullException.ThrowIfNull(pointerType);

            Pointer = pointer;
            Offset = offset;
            IsSubtract = isSubtract;
            PointerType = pointerType;
        }

        #endregion

    }
}
