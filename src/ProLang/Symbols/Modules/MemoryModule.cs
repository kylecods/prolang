namespace ProLang.Symbols.Modules
{
    /// <summary>
    /// <c>import "memory"</c> — explicit garbage collection and opt-in scoped bump regions.
    /// </summary>
    /// <remarks>
    /// On the native x86-64 backend, <c>region_begin()</c> and <c>region_end(mark)</c> route
    /// temporary allocations into a linear scratch slab that rewinds in O(1) without GC pressure.
    /// On .NET, allocations remain safely managed by the CLR garbage collector.
    /// </remarks>
    public sealed class MemoryModule : BuiltInModule
    {

        #region Properties

        public override IReadOnlyList<FunctionSymbol> Functions { get; } =
        [
            BuiltInFunctions.GcCollect,
            BuiltInFunctions.RegionBegin,
            BuiltInFunctions.RegionEnd,
        ];

        public override string Name => "memory";

        public override string Summary => "Explicit garbage collection and opt-in scoped bump regions for temporary allocations.";

        #endregion

    }
}
