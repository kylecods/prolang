namespace ProLang.Runtime
{
    /// <summary>MSIL imports implemented by the PSP interpreter's native host.</summary>
    public static class PspOps
    {

        #region Public Methods

        /// <summary>Test whether the given button mask is held.</summary>
        /// <param name="button">The controller button bitmask to test.</param>
        public static bool ButtonPressed(int button)
        {
            RequirePsp();

            return false;
        }

        /// <summary>Read the controller button mask.</summary>
        public static int ButtonsHeld()
        {
            RequirePsp();

            return 0;
        }

        /// <summary>Clear the drawing buffer to an RGB color.</summary>
        /// <param name="color">The packed RGB color value.</param>
        public static void Clear(int color)
        {
            RequirePsp();
        }

        /// <summary>Draw a line between two points.</summary>
        /// <param name="x1">The starting X coordinate.</param>
        /// <param name="y1">The starting Y coordinate.</param>
        /// <param name="x2">The ending X coordinate.</param>
        /// <param name="y2">The ending Y coordinate.</param>
        /// <param name="color">The packed RGB color value.</param>
        public static void DrawLine(int x1, int y1, int x2, int y2, int color)
        {
            RequirePsp();
        }

        /// <summary>Draw text with the PSP bitmap font.</summary>
        /// <param name="x">The X coordinate.</param>
        /// <param name="y">The Y coordinate.</param>
        /// <param name="text">The text to render.</param>
        /// <param name="color">The packed RGB color value.</param>
        public static void DrawText(int x, int y, string text, int color)
        {
            RequirePsp();
        }

        /// <summary>Draw a filled rectangle.</summary>
        /// <param name="x">The left X coordinate.</param>
        /// <param name="y">The top Y coordinate.</param>
        /// <param name="w">The rectangle width.</param>
        /// <param name="h">The rectangle height.</param>
        /// <param name="color">The packed RGB color value.</param>
        public static void FillRect(int x, int y, int w, int h, int color)
        {
            RequirePsp();
        }

        /// <summary>Initialize the GU display and controller.</summary>
        public static void Init()
        {
            RequirePsp();
        }

        /// <summary>Present the completed drawing buffer.</summary>
        public static void SwapBuffers()
        {
            RequirePsp();
        }

        /// <summary>Wait for vertical blank.</summary>
        public static void Vsync()
        {
            RequirePsp();
        }

        #endregion

        #region Private Methods

        private static void RequirePsp()
        {
            throw new PlatformNotSupportedException("PSP builtins require the PSP runtime.");
        }

        #endregion

    }
}
