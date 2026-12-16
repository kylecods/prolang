using System.Buffers.Binary;
using System.Numerics;

namespace ProLang.Runtime
{
    /// <summary>
    /// Exact software implementations of PSP Allegrex MIPS32r2/Allegrex instructions for .NET execution
    /// and oracle testing.
    /// </summary>
    /// <remarks>
    /// On the self-hosted MIPS/Allegrex backend, calls to <c>allegrex_*</c> lower directly to single
    /// Allegrex hardware instructions (<c>ext</c>, <c>ins</c>, <c>rotr</c>, <c>bitrev</c>, <c>seb</c>,
    /// <c>seh</c>, <c>wsbh</c>, <c>wsbw</c>, <c>min</c>, <c>max</c>, <c>clz</c>, <c>clo</c>,
    /// <c>madd</c>, <c>msub</c>).
    /// </remarks>
    public static class AllegrexOps
    {

        #region Public Methods

        /// <summary>Reverses all 32 bits of <paramref name="value"/> (Allegrex <c>bitrev</c>).</summary>
        /// <param name="value">Input 32-bit word.</param>
        public static uint BitRev(uint value)
        {
            uint x = value;
            x = ((x & 0x55555555U) << 1) | ((x >> 1) & 0x55555555U);
            x = ((x & 0x33333333U) << 2) | ((x >> 2) & 0x33333333U);
            x = ((x & 0x0F0F0F0FU) << 4) | ((x >> 4) & 0x0F0F0F0FU);
            x = ((x & 0x00FF00FFU) << 8) | ((x >> 8) & 0x00FF00FFU);

            return (x << 16) | (x >> 16);
        }

        /// <summary>Counts leading one bits of <paramref name="value"/> (Allegrex <c>clo</c>).</summary>
        /// <param name="value">Input 32-bit word.</param>
        public static uint Clo(uint value)
        {
            return (uint)BitOperations.LeadingZeroCount(~value);
        }

        /// <summary>Counts leading zero bits of <paramref name="value"/> (Allegrex <c>clz</c>).</summary>
        /// <param name="value">Input 32-bit word.</param>
        public static uint Clz(uint value)
        {
            return (uint)BitOperations.LeadingZeroCount(value);
        }

        /// <summary>
        /// Extracts a bitfield of width <paramref name="size"/> starting at bit <paramref name="pos"/>
        /// (Allegrex/MIPS32r2 <c>ext</c>).
        /// </summary>
        /// <param name="value">Source 32-bit word.</param>
        /// <param name="pos">Least-significant bit position (0..31).</param>
        /// <param name="size">Bitfield width (1..32 - pos).</param>
        public static uint Ext(uint value, int pos, int size)
        {
            int p = pos & 31;
            int s = size;
            if (s <= 0)
            {
                return 0U;
            }

            if (s >= 32)
            {
                return value >> p;
            }

            uint mask = (1U << s) - 1U;

            return (value >> p) & mask;
        }

        /// <summary>
        /// Inserts the low <paramref name="size"/> bits of <paramref name="source"/> into
        /// <paramref name="destination"/> at bit <paramref name="pos"/> (Allegrex/MIPS32r2 <c>ins</c>).
        /// </summary>
        /// <param name="destination">Original destination 32-bit word.</param>
        /// <param name="source">Source word supplying the low <paramref name="size"/> bits.</param>
        /// <param name="pos">Least-significant bit position (0..31).</param>
        /// <param name="size">Bitfield width (1..32 - pos).</param>
        public static uint Ins(uint destination, uint source, int pos, int size)
        {
            int p = pos & 31;
            int s = size;
            if (s <= 0)
            {
                return destination;
            }

            uint mask = s >= 32 ? 0xFFFFFFFFU : ((1U << s) - 1U);
            uint shiftedMask = mask << p;

            return (destination & ~shiftedMask) | ((source & mask) << p);
        }

        /// <summary>Signed 32x32 multiply-accumulate into a 64-bit accumulator (Allegrex <c>madd</c>).</summary>
        /// <param name="accumulator">Initial 64-bit HI:LO value.</param>
        /// <param name="a">First signed 32-bit multiplicand.</param>
        /// <param name="b">Second signed 32-bit multiplicand.</param>
        public static long Madd(long accumulator, int a, int b)
        {
            return unchecked(accumulator + ((long)a * b));
        }

        /// <summary>Returns the signed maximum of <paramref name="a"/> and <paramref name="b"/> (Allegrex <c>max</c>).</summary>
        /// <param name="a">First signed integer.</param>
        /// <param name="b">Second signed integer.</param>
        public static int Max(int a, int b)
        {
            return a > b ? a : b;
        }

        /// <summary>Returns the signed minimum of <paramref name="a"/> and <paramref name="b"/> (Allegrex <c>min</c>).</summary>
        /// <param name="a">First signed integer.</param>
        /// <param name="b">Second signed integer.</param>
        public static int Min(int a, int b)
        {
            return a < b ? a : b;
        }

        /// <summary>Signed 32x32 multiply-subtract from a 64-bit accumulator (Allegrex <c>msub</c>).</summary>
        /// <param name="accumulator">Initial 64-bit HI:LO value.</param>
        /// <param name="a">First signed 32-bit multiplicand.</param>
        /// <param name="b">Second signed 32-bit multiplicand.</param>
        public static long Msub(long accumulator, int a, int b)
        {
            return unchecked(accumulator - ((long)a * b));
        }

        /// <summary>Rotates <paramref name="value"/> right by <paramref name="amount"/> bits (Allegrex <c>rotr</c>/<c>rotrv</c>).</summary>
        /// <param name="value">Input 32-bit word.</param>
        /// <param name="amount">Rotation amount (masked to 0..31).</param>
        public static uint Rotr(uint value, int amount)
        {
            return BitOperations.RotateRight(value, amount & 31);
        }

        /// <summary>Sign-extends the low 8 bits of <paramref name="value"/> to 32 bits (Allegrex <c>seb</c>).</summary>
        /// <param name="value">Input integer.</param>
        public static int Seb(int value)
        {
            return unchecked((sbyte)value);
        }

        /// <summary>Sign-extends the low 16 bits of <paramref name="value"/> to 32 bits (Allegrex <c>seh</c>).</summary>
        /// <param name="value">Input integer.</param>
        public static int Seh(int value)
        {
            return unchecked((short)value);
        }

        /// <summary>Swaps bytes within each 16-bit halfword of <paramref name="value"/> (Allegrex <c>wsbh</c>).</summary>
        /// <param name="value">Input 32-bit word.</param>
        public static uint Wsbh(uint value)
        {
            return ((value & 0x00FF00FFU) << 8) | ((value & 0xFF00FF00U) >> 8);
        }

        /// <summary>Reverses the 4 bytes of <paramref name="value"/> (Allegrex <c>wsbw</c>).</summary>
        /// <param name="value">Input 32-bit word.</param>
        public static uint Wsbw(uint value)
        {
            return BinaryPrimitives.ReverseEndianness(value);
        }

        #endregion

    }
}
