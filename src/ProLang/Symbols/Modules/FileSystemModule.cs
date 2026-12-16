namespace ProLang.Symbols.Modules
{
    public sealed class FileSystemModule : BuiltInModule
    {

        #region Properties

        public override IReadOnlyList<FunctionSymbol> Functions { get; } =
        [
            BuiltInFunctions.FileExists,
            BuiltInFunctions.ReadFile,
            BuiltInFunctions.ReadFileBytes,
            BuiltInFunctions.WriteFile,
            BuiltInFunctions.WriteFileBytes
        ];

        public override string Name => "fs";

        public override string Summary => "Reading and writing whole files.";

        #endregion

    }
}
