namespace ProLang.Symbols.Modules
{
    public sealed class PspModule : BuiltInModule
    {

        #region Properties

        public override IReadOnlyList<FunctionSymbol> Functions { get; } =
        [
            BuiltInFunctions.PspInit,
            BuiltInFunctions.PspClear,
            BuiltInFunctions.PspFillRect,
            BuiltInFunctions.PspDrawText,
            BuiltInFunctions.PspSwapBuffers,
            BuiltInFunctions.PspVsync,
            BuiltInFunctions.PspButtonsHeld,
            BuiltInFunctions.PspButtonPressed,
            BuiltInFunctions.PspDrawLine,
        ];

        public override string Name => "psp";

        public override string Summary => "Graphics and input for the PlayStation Portable. Requires --emit-psp.";

        #endregion

    }
}
