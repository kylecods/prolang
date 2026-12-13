namespace ProLang.Psp
{
    // PSP32 array header: length, payload bytes, previous and next header pointers.
    internal static class Arrays
    {

        #region Fields

        internal static uint Blocks;
        internal static uint Bytes;
        internal static uint Collections;
        internal const uint HeaderBytes = 16;
        internal static uint Input;
        internal static uint Peak;

        private static uint first;

        #endregion

        #region Internal Methods

        [PspExport("pvm_array")]
        internal static uint Allocate(int length, uint elementSize)
        {
            if (length < 0 || elementSize == 0 || (uint)length > (uint.MaxValue - HeaderBytes) / elementSize)
            {
                Platform.Fail("invalid array length");
            }

            uint bytes = (uint)length * elementSize;
            uint header = PspSdk.Calloc(1, HeaderBytes + bytes);
            if (header == 0)
            {
                Platform.Fail("array allocation failed");
            }

            Native.Write32(header, (uint)length);
            Native.Write32(header + 4, bytes);
            Native.Write32(header + 12, first);
            if (first != 0)
            {
                Native.Write32(first + 8, header);
            }

            first = header;
            Bytes += bytes;
            Blocks++;
            if (Bytes > Peak)
            {
                Peak = Bytes;
            }

            return header + HeaderBytes;
        }

        [PspExport("Host_Collected")]
        internal static void Collected(int count) => Collections++;

        [PspInline, PspExport("pvm_length")]
        internal static int Length(uint array)
        {
            if (array == 0)
            {
                Platform.Fail("null array");
            }

            return (int)Native.Read32(array - HeaderBytes);
        }

        internal static void Release(uint array)
        {
            if (array == 0)
            {
                return;
            }

            uint header = array - HeaderBytes;
            uint previous = Native.Read32(header + 8);
            uint next = Native.Read32(header + 12);
            if (previous != 0)
            {
                Native.Write32(previous + 12, next);
            }
            else
            {
                first = next;
            }

            if (next != 0)
            {
                Native.Write32(next + 8, previous);
            }

            Bytes -= Native.Read32(header + 4);
            Blocks--;
            PspSdk.Free(header);
        }

        [PspExport("Host_ReleaseChars")]
        internal static void ReleaseChars(uint array) => Release(array);

        [PspExport("Host_ReleaseInts")]
        internal static void ReleaseInts(uint array) => Release(array);

        [PspExport("Host_ReleaseOps")]
        internal static void ReleaseOps(uint array) => Release(array);

        [PspExport("Host_ReleaseVals")]
        internal static void ReleaseValues(uint array) => Release(array);

        [PspExport("Host_ReleaseWords")]
        internal static void ReleaseWords(uint array) => Release(array);

        internal static void Reset()
        {
            uint node = first;
            while (node != 0)
            {
                uint next = Native.Read32(node + 12);
                if (node + HeaderBytes != Input)
                {
                    Release(node + HeaderBytes);
                }

                node = next;
            }

            Collections = 0;
            Peak = Bytes;
        }

        #endregion

    }
}

