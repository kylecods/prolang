namespace ProLang.Runtime
{
    /// <summary>
    /// Backs the <c>import "memory"</c> builtins (<c>gc_collect</c>, <c>region_begin</c>,
    /// and <c>region_end</c>) on the .NET backend.
    /// </summary>
    /// <remarks>
    /// On the .NET backend all heap objects remain managed by the CLR garbage collector so that
    /// programs using opt-in scoped regions compile and behave safely across both .NET and native
    /// x86-64 targets. The region helpers track logical nesting depth per thread without releasing
    /// live references early.
    /// </remarks>
    public static class MemoryOps
    {

        #region Fields

        [ThreadStatic]
        private static int _regionDepth;

        #endregion

        #region Public Methods

        /// <summary>
        /// Requests a full garbage collection cycle.
        /// </summary>
        public static void GcCollect()
        {
            GC.Collect();
        }

        /// <summary>
        /// Opens a logical scratch allocation region and returns its 1-based nesting handle.
        /// </summary>
        /// <returns>A 1-based nesting handle to pass to <see cref="RegionEnd(int)"/>.</returns>
        public static int RegionBegin()
        {
            _regionDepth++;

            return _regionDepth;
        }

        /// <summary>
        /// Closes the logical scratch allocation region opened by <see cref="RegionBegin"/>.
        /// </summary>
        /// <param name="mark">The nesting handle previously returned by <see cref="RegionBegin"/>.</param>
        /// <remarks>
        /// Invalid or out-of-order marks are ignored safely rather than corrupting the nesting depth.
        /// </remarks>
        public static void RegionEnd(int mark)
        {
            if (mark <= 0 || mark > _regionDepth)
            {
                return;
            }

            _regionDepth = mark - 1;
        }

        #endregion

    }
}
