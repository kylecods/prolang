#if !LEGACY_RENDERER
namespace ProLang.Psp
{
    internal static class Gu
    {

        #region Internal Methods

        [PspImport("sceGuClear")]
        internal static void Clear(int flags) => throw new PlatformNotSupportedException();

        [PspImport("sceGuClearColor")]
        internal static void ClearColor(uint colour) => throw new PlatformNotSupportedException();

        [PspImport("sceGuDepthBuffer")]
        internal static void DepthBuffer(uint address, int stride) => throw new PlatformNotSupportedException();

        [PspImport("sceGuDepthRange")]
        internal static void DepthRange(int near, int far) => throw new PlatformNotSupportedException();

        [PspImport("sceGuDisable")]
        internal static void Disable(int state) => throw new PlatformNotSupportedException();

        [PspImport("sceGuDisplay")]
        internal static int Display(int enable) => throw new PlatformNotSupportedException();

        [PspImport("sceGuDispBuffer")]
        internal static void DisplayBuffer(int width, int height, uint address, int stride) => throw new PlatformNotSupportedException();

        [PspImport("sceGuDrawArray")]
        internal static void DrawArray(int primitive, int format, int count, uint indices, uint vertices) => throw new PlatformNotSupportedException();

        [PspImport("sceGuDrawBuffer")]
        internal static void DrawBuffer(int format, uint address, int stride) => throw new PlatformNotSupportedException();

        [PspImport("sceGuEnable")]
        internal static void Enable(int state) => throw new PlatformNotSupportedException();

        [PspImport("sceGuGetMemory")]
        internal static uint GetMemory(int bytes) => throw new PlatformNotSupportedException();

        [PspImport("sceGuInit")]
        internal static void Init() => throw new PlatformNotSupportedException();

        [PspImport("sceGuOffset")]
        internal static void Offset(int x, int y) => throw new PlatformNotSupportedException();

        [PspImport("sceCtrlPeekBufferPositive")]
        internal static int PeekButtons(uint pad, int count) => throw new PlatformNotSupportedException();

        [PspImport("sceGuScissor")]
        internal static void Scissor(int x0, int y0, int x1, int y1) => throw new PlatformNotSupportedException();

        [PspImport("sceCtrlSetSamplingMode")]
        internal static int SetSamplingMode(int mode) => throw new PlatformNotSupportedException();

        [PspImport("sceGuShadeModel")]
        internal static void ShadeModel(int mode) => throw new PlatformNotSupportedException();

        [PspImport("sceGuSwapBuffers")]
        internal static uint SwapBuffers() => throw new PlatformNotSupportedException();

        [PspImport("sceDisplayWaitVblankStart")]
        internal static int Vblank() => throw new PlatformNotSupportedException();

        [PspImport("sceGuViewport")]
        internal static void Viewport(int x, int y, int w, int h) => throw new PlatformNotSupportedException();

        #endregion

    }
}
#endif

