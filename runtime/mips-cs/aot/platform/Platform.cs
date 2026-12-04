using ProLang.Portable;

namespace ProLang.Psp
{
    internal static class Platform
    {

        #region Fields

        internal static uint Log;
        internal static int TestFrames;

        private const uint GeometrySeed = 2166136261;

        // Allegrex newlib jmp_buf contains 23 words. Keep its address stable while
        // main is active. setjmp must be called directly in that same function.
        [PspStorage(92, 8)]
        private static uint failureState;
        private static int frames;
        private static uint geometry;
        private static int lastMillis;
        private static int lines;
        private static int rects;
        private static int texts;
        private static long workStart;

        #endregion

        #region Internal Methods

        [PspExport("Host_Buttons")]
        internal static int Buttons() => TestFrames > 0 ? (frames >= TestFrames ? 8 : 0) : Display.Buttons();

        internal static int CallbackThread(uint size, uint arg)
        {
            int callback = PspSdk.CreateCallback("Exit", Native.ExitCallback(), 0);
            PspSdk.RegisterExitCallback(callback);
            PspSdk.SleepWithCallbacks();

            return 0;
        }

        [PspExport("Host_Clear")]
        internal static void Clear(int colour) => Display.Clear(colour);

        [PspExport("Host_CollectStats")]
        internal static void CollectStats()
        {
            if (Log == 0 || TestFrames == 0)
            {
                return;
            }

            PspSdk.PrintHeap(Log, "HEAP bytes=%u blocks=%u collections=%u peak=%u\n",
                Arrays.Bytes, Arrays.Blocks, Arrays.Collections, Arrays.Peak);
            PspSdk.Flush(Log);
        }

        internal static int ExitCallback(int first, int second, uint arg)
        {
            PspSdk.ExitGame();

            return 0;
        }

        [PspExport("Host_Fail")]
        internal static void Fail(string message)
        {
            uint address = Native.Address(message);
            Write(address, PspSdk.Length(address));
            Write(Native.Address("\n"), 1);
            PspSdk.LongJump(Native.Address(ref failureState), 1);
        }

        [PspExport("Host_Init")]
        internal static void Init()
        {
            Display.Init();
            lastMillis = RealMillis();
            workStart = PspSdk.Time();
        }

        [PspExport("Host_Line")]
        internal static void Line(int x, int y, int xx, int yy, int colour)
        {
            lines++;
            geometry = (geometry ^ (uint)x) * 16777619;
            geometry = (geometry ^ (uint)y) * 16777619;
            geometry = (geometry ^ (uint)xx) * 16777619;
            geometry = (geometry ^ (uint)yy) * 16777619;
            Display.Line(x, y, xx, yy, colour);
        }

        [PspExport("main")]
        internal static int Main()
        {
            Log = PspSdk.Open("runtime.log", "w");
            uint test = PspSdk.Open("test-frames.txt", "r");
            if (test != 0)
            {
                PspSdk.Scan(test, "%d", ref TestFrames);
                PspSdk.Close(test);
            }

            int thread = PspSdk.CreateThread("callbacks", Native.CallbackThread(), 0x11, 0x1000, 0, 0);
            if (thread >= 0)
            {
                PspSdk.StartThread(thread, 0, 0);
            }

            geometry = GeometrySeed;

            int status = 1;
            if (PspSdk.SetJump(Native.Address(ref failureState)) == 0)
            {
                RunGuest();
                status = 0;
            }

            string result = status != 0 ? "\nPROLANG FAIL\n" : "\nPROLANG OK\n";
            if (frames != 0 && status == 0)
            {
                LogString(result);
            }
            else
            {
                Write(Native.Address(result), PspSdk.Length(Native.Address(result)));
            }

            if (Log != 0)
            {
                PspSdk.Close(Log);
                Log = 0;
            }

            PspSdk.SleepWithCallbacks();

            return status;
        }

        [PspExport("Host_Millis")]
        internal static int Millis() => TestFrames > 0 ? frames * 17 : RealMillis();

        [PspExport("Host_Present")]
        internal static void Present(int instructions, int calls)
        {
            int work = (int)(PspSdk.Time() - workStart);
            Display.Swap();
            frames++;
            if (TestFrames != 0 && Log != 0)
            {
                PspSdk.PrintFrame(Log, "FRAME %d lines=%d rects=%d texts=%d geometry=%08x time_ms=%d work_us=%d instructions=%d calls=%d\n",
                    frames, lines, rects, texts, geometry, RealMillis() - lastMillis, work, instructions, calls);
                PspSdk.Flush(Log);
                if (frames == 1)
                {
                    Snapshot.Save("first-frame.bmp");
                }

                if (frames == TestFrames)
                {
                    Snapshot.Save("last-frame.bmp");
                }
            }

            lines = 0;
            rects = 0;
            texts = 0;
            geometry = GeometrySeed;
            lastMillis = RealMillis();
            workStart = PspSdk.Time();
        }

        [PspExport("Host_Rect")]
        internal static void Rect(int x, int y, int w, int h, int colour)
        {
            rects++;
            Display.Rect(x, y, w, h, colour);
        }

        [PspExport("Host_Sleep")]
        internal static void Sleep(int ms) => PspSdk.Delay((uint)ms * 1000);

        [PspExport("Host_Text")]
        internal static void Text(int x, int y, uint chars, int length, int colour)
        {
            uint text = PspText.Encode(chars, length, out int bytes);
            texts++;
            Display.Text(x, y, text, bytes, colour);
            PspSdk.Free(text);
        }

        [PspExport("Host_Vsync")]
        internal static void Vsync() => Display.Vsync();

        internal static void Write(uint address, int length)
        {
            if (length != 0)
            {
                Display.ConsoleWrite(address, length);
            }

            LogBytes(address, length);
        }

        #endregion

        #region Private Methods

        private static void LogBytes(uint address, int length)
        {
            if (Log == 0)
            {
                return;
            }

            PspSdk.Write(address, 1, length, Log);
            PspSdk.Flush(Log);
        }

        private static void LogString(string text)
        {
            uint address = Native.Address(text);
            LogBytes(address, PspSdk.Length(address));
        }

        private static int RealMillis() => (int)PspSdk.DivideWide(PspSdk.Time(), 1000);

        private static void RunGuest()
        {
            const string path = "program.dll";
            uint file = PspSdk.Open(path, "rb");
            if (file == 0)
            {
                Fail("cannot read program.dll");
            }

            int size = PspSdk.Seek(file, 0, 2) != 0 ? -1 : PspSdk.Tell(file);
            PspSdk.Close(file);
            if (size < 1 || size > 8 * 1024 * 1024)
            {
                Fail("cannot read program.dll");
            }

            uint data = Arrays.Allocate(size, 1);
            Arrays.Input = data;
            file = PspSdk.Open(path, "rb");
            if (file == 0)
            {
                Fail("assembly read failed");
            }

            int read = PspSdk.Read(data, 1, size, file);
            PspSdk.Close(file);
            if (read != size)
            {
                Fail("assembly read failed");
            }

            int enabled = 1;
            file = PspSdk.Open("jit-off.txt", "r");
            if (file != 0)
            {
                PspSdk.Close(file);
                enabled = 0;
            }

            if (Log != 0)
            {
                PspSdk.PrintEngine(Log, "RUNTIME csharp-portable\nENGINE %s\n", enabled != 0 ? "jit" : "interpreter");
                PspSdk.Flush(Log);
            }

            Runtime.Run(Native.AsBytes(data), size, enabled);
            if (Log != 0)
            {
                PspSdk.PrintCodeTotal(Log, "JIT total_code_bytes=%d\n", Code.Bytes);
                PspSdk.Flush(Log);
            }
        }

        #endregion

    }
}

