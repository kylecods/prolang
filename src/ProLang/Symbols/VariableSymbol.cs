namespace ProLang.Symbols
{
    public abstract class VariableSymbol : Symbol
    {

        #region Properties

        public bool IsReadOnly { get; }

        public TypeSymbol Type { get; }

        #endregion

        #region Constructors

        public VariableSymbol(string name, bool isReadOnly, TypeSymbol type) : base(name)
        {
            IsReadOnly = isReadOnly;
            Type = type;
        }

        #endregion

    }
}
