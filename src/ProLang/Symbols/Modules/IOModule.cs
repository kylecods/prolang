namespace ProLang.Symbols.Modules
{
    public sealed class IOModule : BuiltInModule
    {

        #region Properties

        public override IReadOnlyList<FunctionSymbol> Functions { get; } =
        [
            BuiltInFunctions.Print,
            BuiltInFunctions.ReadInput
        ];

        public override string Name => "io";

        public override string Summary => "Printing to the console and reading a line back.";

        #endregion

    }
}
