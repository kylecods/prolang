using System.Collections.Immutable;

using ProLang.Symbols;

namespace ProLang.Intermediate
{
    internal sealed class BoundFieldAssignmentExpression : BoundExpression
    {

        #region Properties

        public BoundExpression Expression { get; }

        public StructField Field { get; }

        public string FieldName { get; }

        public override BoundNodeKind Kind => BoundNodeKind.BoundFieldAssignmentExpression;

        public override TypeSymbol Type { get; }

        public BoundExpression Value { get; }

        #endregion

        #region Constructors

        public BoundFieldAssignmentExpression(BoundExpression expression, string fieldName, StructField field, BoundExpression value)
        {
            Expression = expression;
            FieldName = fieldName;
            Field = field;
            Value = value;
            Type = value.Type;
        }

        #endregion

    }
}
