namespace ProLang.Psp
{
    internal static class Snapshot
    {

        #region Fields

        internal const int Height = 272;
        internal const int Pixel8888 = 3;
        internal const int Stride = 512;
        internal const int Width = 480;

        // The BMP header is packed and uses unaligned 32-bit fields.
        [PspStorage(54, 4, "424D36FA0500000000003600000028000000E00100001001000001001800000000000000000000000000000000000000000000000000")]
        private static uint bitmapHeader;
        [PspStorage(Width * 3, 16)]
        private static uint rowBuffer;

        #endregion

        #region Internal Methods

        internal static void Save(string path)
        {
            uint frame = 0;
            int stride = 0;
            int format = 0;
            if (PspSdk.GetFrameBuffer(ref frame, ref stride, ref format, 1) < 0 || frame == 0 || format != Pixel8888)
            {
                return;
            }

            // Force a GE readback because buffered emulators can have an older VRAM image.
            const int Bytes = Stride * Height * 4;
            uint copy = PspSdk.Memalign(16, Bytes);
            if (copy == 0)
            {
                return;
            }

            PspSdk.WriteBackInvalidate(copy, Bytes);
            PspSdk.GuStart(0, Display.List());
            PspSdk.GuCopyImage(Pixel8888, 0, 0, Width, Height, stride, frame, 0, 0, Stride, copy);
            PspSdk.GuFinish();
            PspSdk.GuSync(0, 0);
            PspSdk.InvalidateData(copy, Bytes);
            uint file = PspSdk.Open(path, "wb");
            if (file != 0)
            {
                PspSdk.Write(Native.Address(ref bitmapHeader), 1, 54, file);
                uint row = Native.Address(ref rowBuffer);
                for (int y = Height - 1; y >= 0; y--)
                {
                    uint pixels = copy + (uint)y * Stride * 4;
                    for (int x = 0; x < Width; x++)
                    {
                        uint colour = Native.Read32(pixels + (uint)x * 4);
                        uint bgr = row + (uint)x * 3;
                        Native.Write8(bgr, colour >> 16);
                        Native.Write8(bgr + 1, colour >> 8);
                        Native.Write8(bgr + 2, colour);
                    }

                    PspSdk.Write(row, 1, Width * 3, file);
                }

                PspSdk.Close(file);
            }

            PspSdk.Free(copy);
        }

        #endregion

    }
}

