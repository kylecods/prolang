namespace ProLang.Psp
{
    internal static class PspText
    {

        #region Fields

        // Scratch for one main-thread formatting call. The callback thread never
        // enters the guest or uses the text bridge.
        [PspStorage(32, 8)]
        private static uint numberBuffer;

        #endregion

        #region Internal Methods

        [PspExport("Host_Ascii")]
        internal static void Ascii(uint text, uint output, int length)
        {
            if (length < 0 || length > Arrays.Length(output) || length > PspSdk.Length(text))
            {
                Platform.Fail("invalid ASCII buffer");
            }

            for (int i = 0; i < length; i++)
            {
                Native.Write16(output + (uint)i * 2, Native.Read8(text + (uint)i));
            }
        }

        [PspExport("pvm_string_at")]
        internal static ushort Character(uint text, int index)
        {
            if (index < 0 || index >= Length(text))
            {
                Platform.Fail("string index out of bounds");
            }

            return (ushort)Native.Read8(text + (uint)index);
        }

        internal static uint Encode(uint chars, int length, out int bytes)
        {
            if (length < 0 || length > Arrays.Length(chars))
            {
                Platform.Fail("invalid text buffer");
            }

            uint output = PspSdk.Malloc((uint)length * 3 + 1);
            if (output == 0)
            {
                Platform.Fail("UTF-8 allocation failed");
            }

            uint at = output;
            for (int i = 0; i < length; i++)
            {
                uint c = Native.Read16(chars + (uint)i * 2);
                if (c >= 0xd800 && c <= 0xdbff && i + 1 < length)
                {
                    uint next = Native.Read16(chars + (uint)(i + 1) * 2);
                    if (next >= 0xdc00 && next <= 0xdfff)
                    {
                        c = 0x10000 + ((c - 0xd800) << 10) + next - 0xdc00;
                        i++;
                    }
                }

                if (c >= 0xd800 && c <= 0xdfff)
                {
                    c = 0xfffd;
                }

                if (c < 128)
                {
                    Native.Write8(at++, c);
                    continue;
                }

                if (c < 2048)
                {
                    Native.Write8(at++, 0xc0 | (c >> 6));
                }
                else if (c < 65536)
                {
                    Native.Write8(at++, 0xe0 | (c >> 12));
                }
                else
                {
                    Native.Write8(at++, 0xf0 | (c >> 18));
                    Native.Write8(at++, 0x80 | ((c >> 12) & 63));
                }

                if (c >= 2048)
                {
                    Native.Write8(at++, 0x80 | ((c >> 6) & 63));
                }

                Native.Write8(at++, 0x80 | (c & 63));
            }

            Native.Write8(at, 0);
            bytes = (int)(at - output);

            return output;
        }

        [PspExport("Host_Length")]
        internal static int Length(uint text)
        {
            if (text == 0)
            {
                Platform.Fail("null string");
            }

            return PspSdk.Length(text);
        }

        [PspExport("Host_Number")]
        internal static int Number(int value, bool unsigned, uint output)
        {
            uint buffer = Native.Address(ref numberBuffer);
            int length = PspSdk.Format(buffer, 32, unsigned ? "%u" : "%d", value);
            if (length > Arrays.Length(output))
            {
                Platform.Fail("invalid number buffer");
            }

            for (int i = 0; i < length; i++)
            {
                Native.Write16(output + (uint)i * 2, Native.Read8(buffer + (uint)i));
            }

            return length;
        }

        [PspExport("Host_Write")]
        internal static void Write(uint chars, int length)
        {
            uint output = Encode(chars, length, out int bytes);
            Platform.Write(output, bytes);
            PspSdk.Free(output);
        }

        #endregion

    }
}

