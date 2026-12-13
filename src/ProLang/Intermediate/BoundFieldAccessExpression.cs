using ProLang.Symbols;

namespace ProLang.Intermediate
{
    internal sealed class BoundFieldAccessExpression : BoundExpression
    {

        #region Properties

        public BoundExpression Expression { get; }

        public StructField Field { get; }

        public string FieldName { get; }

        public override BoundNodeKind Kind => BoundNodeKind.BoundFieldAccessExpression;

        public override TypeSymbol Type { get; }

        #endregion

        #region Constructors

        public BoundFieldAccessExpression(BoundExpression expression, string fieldName, StructField field)
        {
            Expression = expression;
            FieldName = fieldName;
            Field = field;
            Type = field.Type;
        }

        #endregion

    }
}
