#if !LEGACY_RENDERER
namespace ProLang.Psp
{
    internal static partial class Display
    {

        #region Fields

        private const int ColorBuffer = 1;
        private const int Direct = 0;
        private const int Height = Snapshot.Height;
        private const int PoolVertices = 8192;
        private const int Sprites = 6;
        private const int Stride = Snapshot.Stride;
        private const int SyncDone = 0;
        private const int SyncFinish = 0;
        private const int VertexBytes = 16;
        private const int VertexFormat = (7 << 2) | (3 << 7) | (1 << 23); // 8888 color, float XYZ, 2D.
        private const int Width = Snapshot.Width;

        private static bool active;
        [PspStorage(16, 4)]
        private static uint controller;
        [PspStorage(262144 * sizeof(uint), 16)]
        private static uint displayList;
        private static bool ready;
        private static int usedVertices;
        private static uint vertexPool;

        #endregion

        #region Internal Methods

        internal static int Buttons()
        {
            uint pad = Native.Address(ref controller);
            Gu.PeekButtons(pad, 1);

            return (int)Native.Read32(pad + 4);
        }

        internal static void Clear(int colour)
        {
            Start();
            Gu.ClearColor(Color(colour));
            Gu.Clear(ColorBuffer);
        }

        internal static void ConsoleWrite(uint data, int length) => ConsoleGrid.Write(data, length);

        internal static void DrawText(int x, int y, uint data, int length, uint colour)
        {
            if (length <= 0)
            {
                return;
            }

            Start();
            uint table = Native.Address(ref glyphRuns);
            int spans = 0;
            for (int i = 0; i < length; i++)
            {
                spans += (int)(Glyph(table, Native.Read8(data + (uint)i)) >> 16);
            }

            if (spans == 0)
            {
                return;
            }

            uint start = Allocate(spans * 2);
            uint v = start;
            for (int i = 0; i < length; i++)
            {
                uint glyph = Glyph(table, Native.Read8(data + (uint)i));
                uint run = table + (glyph & 0xffff);
                uint stop = run + (glyph >> 16) * 2;
                int origin = x + i * 8;
                while (run != stop)
                {
                    uint packed = Native.Read16(run);
                    int row = y + (int)(packed & 15);
                    Sprite(v, colour, origin + (int)((packed >> 4) & 15), row, origin + (int)(packed >> 8), row + 1);
                    v += VertexBytes * 2;
                    run += 2;
                }
            }

            Gu.DrawArray(Sprites, VertexFormat, spans * 2, 0, start);
        }

        internal static void Init()
        {
            if (ready)
            {
                return;
            }

            // The GU takes aligned offsets relative to the start of VRAM.
            const int BufferBytes = Stride * Height * 4;
            Gu.Init();
            PspSdk.GuStart(Direct, List());
            Gu.DrawBuffer(Snapshot.Pixel8888, 0, Stride);
            Gu.DisplayBuffer(Width, Height, BufferBytes, Stride);
            Gu.DepthBuffer(2 * BufferBytes, Stride);
            Gu.Offset(2048 - Width / 2, 2048 - Height / 2);
            Gu.Viewport(2048, 2048, Width, Height);
            Gu.DepthRange(65535, 0);
            Gu.Scissor(0, 0, Width, Height);
            Gu.Enable(2); // GU_SCISSOR_TEST
            Gu.ShadeModel(0); // GU_FLAT
            Gu.Disable(1); // GU_DEPTH_TEST
            Gu.Disable(5); // GU_CULL_FACE
            Gu.Disable(9); // GU_TEXTURE_2D
            Gu.Disable(4); // GU_BLEND
            Gu.Disable(10); // GU_LIGHTING
            PspSdk.GuFinish();
            PspSdk.GuSync(SyncFinish, SyncDone);
            Gu.Vblank();
            Gu.Display(1);
            Gu.SetSamplingMode(1); // PSP_CTRL_MODE_ANALOG
            ready = true;

            // Pre-clear both alternating framebuffers.
            for (int i = 0; i < 2; i++)
            {
                PspSdk.GuStart(Direct, List());
                Gu.ClearColor(0xff000000);
                Gu.Clear(ColorBuffer);
                PspSdk.GuFinish();
                PspSdk.GuSync(SyncFinish, SyncDone);
                Gu.Vblank();
                Gu.SwapBuffers();
            }
        }

        internal static void Line(int x, int y, int endX, int endY, int colour)
        {
            Start();
            uint c = Color(colour);
            int dx = endX - x;
            int dy = endY - y;
            int adx = dx < 0 ? -dx : dx;
            int ady = dy < 0 ? -dy : dy;
            int count = adx > ady ? adx : ady;
            if (count < 1)
            {
                count = 1;
            }

            if (count > PoolVertices / 2)
            {
                count = PoolVertices / 2;
            }

            uint start = Allocate(count * 2);
            uint v = start;
            int sx = dx > 0 ? 1 : -1;
            int sy = dy > 0 ? 1 : -1;
            int error = adx - ady;
            int drawn = 0;
            while (drawn < count)
            {
                Sprite(v, c, x, y, x + 1, y + 1);
                v += VertexBytes * 2;
                drawn++;
                if (x == endX && y == endY)
                {
                    break;
                }

                int twice = error * 2;
                if (twice > -ady)
                {
                    error -= ady;
                    x += sx;
                }

                if (twice < adx)
                {
                    error += adx;
                    y += sy;
                }
            }

            Gu.DrawArray(Sprites, VertexFormat, drawn * 2, 0, start);
        }

        [PspInline]
        internal static uint List() => Native.Address(ref displayList);

        internal static void Present(bool wait)
        {
            if (!active)
            {
                return;
            }

            PspSdk.GuFinish();
            PspSdk.GuSync(SyncFinish, SyncDone);
            if (wait)
            {
                Gu.Vblank();
            }

            Gu.SwapBuffers();
            active = false;
            vertexPool = 0;
            usedVertices = 0;
        }

        internal static void Rect(int x, int y, int w, int h, int colour)
        {
            if (w <= 0 || h <= 0)
            {
                return;
            }

            Start();
            uint v = Allocate(2);
            Sprite(v, Color(colour), x, y, x + w, y + h);
            Gu.DrawArray(Sprites, VertexFormat, 2, 0, v);
        }

        internal static void Swap() => Present(true);

        internal static void Text(int x, int y, uint data, int length, int colour) => DrawText(x, y, data, length, Color(colour));

        internal static void Vsync() => Gu.Vblank();

        #endregion

        #region Private Methods

        private static uint Allocate(int vertices)
        {
            if (vertexPool != 0 && usedVertices + vertices <= PoolVertices)
            {
                uint address = vertexPool + (uint)usedVertices * VertexBytes;
                usedVertices += vertices;

                return address;
            }

            return Gu.GetMemory(vertices * VertexBytes);
        }

        [PspInline]
        private static uint Color(int value)
        {
            uint c = (uint)value;

            return 0xff000000 | ((c & 0xff) << 16) | (c & 0xff00) | ((c >> 16) & 0xff);
        }

        [PspInline]
        private static uint Glyph(uint table, uint value)
        {
            if (value - 32 > 94)
            {
                value = (uint)'?';
            }

            return Native.Read32(table + (value - 32) * 4);
        }

        [PspInline]
        private static void Sprite(uint v, uint colour, int x, int y, int endX, int endY)
        {
            Native.Write32(v, colour);
            Native.WriteFloat(v + 4, x);
            Native.WriteFloat(v + 8, y);
            Native.Write32(v + 12, 0);
            Native.Write32(v + 16, colour);
            Native.WriteFloat(v + 20, endX);
            Native.WriteFloat(v + 24, endY);
            Native.Write32(v + 28, 0);
        }

        private static void Start()
        {
            if (!ready)
            {
                Init();
            }

            if (active)
            {
                return;
            }

            PspSdk.GuStart(Direct, List());
            vertexPool = Gu.GetMemory(PoolVertices * VertexBytes);
            usedVertices = 0;
            active = true;
        }

        #endregion

    }
}
#endif

