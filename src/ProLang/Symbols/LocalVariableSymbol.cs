namespace ProLang.Symbols
{
    public class LocalVariableSymbol : VariableSymbol
    {

        #region Properties

        public override SymbolKind Kind => SymbolKind.LocalVariable;

        #endregion

        #region Constructors

        internal LocalVariableSymbol(string name, bool isReadOnly, TypeSymbol type) : base(name, isReadOnly, type)
        {
        }

        #endregion

    }
}
