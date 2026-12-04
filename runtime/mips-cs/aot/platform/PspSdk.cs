namespace ProLang.Psp
{
    // The Allegrex EABI represents both libc pointers and PSP addresses as one word.
    // All variadic arguments used here are integer words, with C's default promotions.
    internal static class PspSdk
    {

        #region Internal Methods

        [PspImport("calloc")]
        internal static uint Calloc(uint count, uint bytes) => throw new PlatformNotSupportedException();

        [PspImport("fclose")]
        internal static int Close(uint file) => throw new PlatformNotSupportedException();

        [PspImport("memcpy")]
        internal static uint Copy(uint dest, uint source, uint bytes) => throw new PlatformNotSupportedException();

        [PspImport("sceKernelCreateCallback")]
        internal static int CreateCallback(string name, uint entry, uint arg) => throw new PlatformNotSupportedException();

        [PspImport("sceKernelCreateThread")]
        internal static int CreateThread(string name, uint entry, int priority, int stack, uint attr, uint options) => throw new PlatformNotSupportedException();

        [PspImport("sceKernelDelayThread")]
        internal static int Delay(uint us) => throw new PlatformNotSupportedException();

        [PspImport("__divdi3")]
        internal static long DivideWide(long dividend, long divisor) => throw new PlatformNotSupportedException();

        [PspImport("sceKernelExitGame")]
        internal static void ExitGame() => throw new PlatformNotSupportedException();

        [PspImport("memset")]
        internal static uint Fill(uint dest, int value, uint bytes) => throw new PlatformNotSupportedException();

        [PspImport("memchr")]
        internal static uint Find(uint source, int value, uint bytes) => throw new PlatformNotSupportedException();

        [PspImport("fflush")]
        internal static int Flush(uint file) => throw new PlatformNotSupportedException();

        [PspImport("snprintf")]
        internal static int Format(uint buffer, int size, string format, int value) => throw new PlatformNotSupportedException();

        [PspImport("free")]
        internal static void Free(uint address) => throw new PlatformNotSupportedException();

        [PspImport("sceDisplayGetFrameBuf")]
        internal static int GetFrameBuffer(ref uint address, ref int stride, ref int format, int sync) => throw new PlatformNotSupportedException();

        [PspImport("sceGuCopyImage")]
        internal static void GuCopyImage(int format, int sx, int sy, int width, int height,
            int srcStride, uint src, int dx, int dy, int dstStride, uint dst) => throw new PlatformNotSupportedException();

        [PspImport("sceGuFinish")]
        internal static int GuFinish() => throw new PlatformNotSupportedException();

        [PspImport("sceGuStart")]
        internal static void GuStart(int mode, uint list) => throw new PlatformNotSupportedException();

        [PspImport("sceGuSync")]
        internal static int GuSync(int mode, int target) => throw new PlatformNotSupportedException();

        [PspImport("sceKernelDcacheInvalidateRange")]
        internal static void InvalidateData(uint data, int bytes) => throw new PlatformNotSupportedException();

        [PspImport("sceKernelIcacheInvalidateRange")]
        internal static void InvalidateInstructions(uint data, int bytes) => throw new PlatformNotSupportedException();

        [PspImport("strlen")]
        internal static int Length(uint text) => throw new PlatformNotSupportedException();

        [PspImport("longjmp")]
        internal static void LongJump(uint state, int value) => throw new PlatformNotSupportedException();

        [PspImport("malloc")]
        internal static uint Malloc(uint bytes) => throw new PlatformNotSupportedException();

        [PspImport("memalign")]
        internal static uint Memalign(uint alignment, uint bytes) => throw new PlatformNotSupportedException();

        [PspImport("fopen")]
        internal static uint Open(string path, string mode) => throw new PlatformNotSupportedException();

        [PspImport("fprintf")]
        internal static int PrintCodeTotal(uint file, string format, int bytes) => throw new PlatformNotSupportedException();

        [PspImport("fprintf")]
        internal static int PrintEngine(uint file, string format, string engine) => throw new PlatformNotSupportedException();

        [PspImport("fprintf")]
        internal static int PrintFrame(uint file, string format, int frame, int lines, int rects, int texts,
            uint geometry, int elapsed, int work, int instructions, int calls) => throw new PlatformNotSupportedException();

        [PspImport("fprintf")]
        internal static int PrintHeap(uint file, string format, uint bytes, uint blocks, uint collections, uint peak) => throw new PlatformNotSupportedException();

        [PspImport("fprintf")]
        internal static int PrintMethod(uint file, string format, int mid, uint name, int bytes) => throw new PlatformNotSupportedException();

        [PspImport("fread")]
        internal static int Read(uint dest, int size, int count, uint file) => throw new PlatformNotSupportedException();

        [PspImport("sceKernelRegisterExitCallback")]
        internal static int RegisterExitCallback(int callback) => throw new PlatformNotSupportedException();

        [PspImport("fscanf")]
        internal static int Scan(uint file, string format, ref int value) => throw new PlatformNotSupportedException();

        [PspImport("fseek")]
        internal static int Seek(uint file, int offset, int origin) => throw new PlatformNotSupportedException();

        [PspImport("setjmp")]
        internal static int SetJump(uint state) => throw new PlatformNotSupportedException();

        [PspImport("sceKernelSleepThreadCB")]
        internal static int SleepWithCallbacks() => throw new PlatformNotSupportedException();

        [PspImport("sceKernelStartThread")]
        internal static int StartThread(int thread, uint bytes, uint arg) => throw new PlatformNotSupportedException();

        [PspImport("ftell")]
        internal static int Tell(uint file) => throw new PlatformNotSupportedException();

        [PspImport("sceKernelGetSystemTimeWide")]
        internal static long Time() => throw new PlatformNotSupportedException();

        [PspImport("fwrite")]
        internal static int Write(uint data, int size, int count, uint file) => throw new PlatformNotSupportedException();

        [PspImport("sceKernelDcacheWritebackRange")]
        internal static void WriteBack(uint data, int bytes) => throw new PlatformNotSupportedException();

        [PspImport("sceKernelDcacheWritebackInvalidateRange")]
        internal static void WriteBackInvalidate(uint data, int bytes) => throw new PlatformNotSupportedException();

        #endregion

    }
}

