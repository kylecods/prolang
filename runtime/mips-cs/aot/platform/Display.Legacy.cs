#if LEGACY_RENDERER
namespace ProLang.Psp
{
    internal static class Display
    {

        #region Internal Methods

        [PspImport("Legacy_Buttons")]
        internal static int Buttons() => throw new PlatformNotSupportedException();

        [PspImport("Legacy_Clear")]
        internal static void Clear(int colour) => throw new PlatformNotSupportedException();

        [PspImport("Legacy_ConsoleWrite")]
        internal static void ConsoleWrite(uint data, int length) => throw new PlatformNotSupportedException();

        [PspImport("Legacy_Init")]
        internal static void Init() => throw new PlatformNotSupportedException();

        [PspImport("Legacy_Line")]
        internal static void Line(int x, int y, int xx, int yy, int colour) => throw new PlatformNotSupportedException();

        [PspImport("Legacy_List")]
        internal static uint List() => throw new PlatformNotSupportedException();

        [PspImport("Legacy_Rect")]
        internal static void Rect(int x, int y, int w, int h, int colour) => throw new PlatformNotSupportedException();

        [PspImport("Legacy_Swap")]
        internal static void Swap() => throw new PlatformNotSupportedException();

        [PspImport("Legacy_Text")]
        internal static void Text(int x, int y, uint text, int bytes, int colour) => throw new PlatformNotSupportedException();

        [PspImport("Legacy_Vsync")]
        internal static void Vsync() => throw new PlatformNotSupportedException();

        #endregion

    }
}
#endif

