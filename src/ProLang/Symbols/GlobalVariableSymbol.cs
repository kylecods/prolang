namespace ProLang.Symbols
{
    internal sealed class GlobalVariableSymbol : VariableSymbol
    {

        #region Properties

        public override SymbolKind Kind => SymbolKind.GlobalVariable;

        #endregion

        #region Constructors

        public GlobalVariableSymbol(string name, bool isReadOnly, TypeSymbol type) : base(name, isReadOnly, type)
        {
        }

        #endregion

    }
}
