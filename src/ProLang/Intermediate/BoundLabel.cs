namespace ProLang.Intermediate
{
    internal sealed class BoundLabel
    {

        #region Properties

        public string Name { get; }

        #endregion

        #region Constructors

        internal BoundLabel(string name)
        {
            Name = name;
        }

        #endregion

        #region Public Methods

        public override string ToString() => Name;

        #endregion

    }
}
