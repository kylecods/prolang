using ProLang.Symbols;

namespace ProLang.Intermediate
{
    internal sealed class BoundLiteralExpression : BoundExpression
    {

        #region Properties

        public override BoundNodeKind Kind => BoundNodeKind.BoundLiteralExpression;

        public override TypeSymbol Type { get; }

        public object Value { get; }

        #endregion

        #region Constructors

        public BoundLiteralExpression(object value)
        {
            Value = value;

            Type = value switch
            {
                bool => TypeSymbol.Bool,
                int => TypeSymbol.Int,
                uint => TypeSymbol.UInt32,
                byte => TypeSymbol.UInt8,
                sbyte => TypeSymbol.Int8,
                short => TypeSymbol.Int16,
                ushort => TypeSymbol.UInt16,
                char => TypeSymbol.Char,
                long => TypeSymbol.Int64,
                ulong => TypeSymbol.UInt64,
                string => TypeSymbol.String,
                float => TypeSymbol.Float32,
                double => TypeSymbol.Float64,
                _ => throw new Exception($"Unexpected literal '{value}' of type {value.GetType()}"),
            };
        }

        #endregion

    }
}
