namespace ProLang.Symbols
{
    public sealed class TypeParameterSymbol : TypeSymbol
    {

        #region Properties

        public int Index { get; }

        #endregion

        #region Constructors

        public TypeParameterSymbol(string name, int index)
            : base(name)
        {
            Index = index;
        }

        #endregion

        #region Public Methods

        public override string ToString() => Name;

        #endregion

    }
}
