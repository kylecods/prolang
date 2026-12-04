using ProLang.Symbols;

namespace ProLang.Intermediate
{
    internal sealed class BoundVariableDeclaration : BoundStatement
    {

        #region Properties

        public BoundExpression Initializer { get; }

        public override BoundNodeKind Kind => BoundNodeKind.VariableDeclaration;

        public VariableSymbol Variable { get; }

        #endregion

        #region Constructors

        public BoundVariableDeclaration(VariableSymbol variable, BoundExpression initializer)
        {
            Variable = variable;

            Initializer = initializer;
        }

        #endregion

    }
}
