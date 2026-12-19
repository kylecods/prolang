namespace ProLang.Symbols.Modules
{
    /// <summary>
    /// <c>import "string"</c> — building strings from characters.
    /// </summary>
    /// <remarks>
    /// The per-string operations (<c>length</c>, <c>charAt</c>, <c>substring</c> and the rest) are
    /// methods on a string value and need no import. This module holds the free functions that
    /// produce a string from something that is not one yet, which is what <c>std/text/builder</c>
    /// is built on.
    /// </remarks>
    public sealed class StringModule : BuiltInModule
    {

        #region Properties

        public override IReadOnlyList<FunctionSymbol> Functions { get; } =
        [
            BuiltInFunctions.StringFromChars,
        ];

        public override string Name => "string";

        public override string Summary => "Building strings from characters: string_from_chars turns a [char] buffer into a string in one copy.";

        #endregion

    }
}
