using System;

namespace ProLang.Runtime
{
    /// <summary>
    /// Deterministic, zero-allocation, AOT-safe hash helpers backing ProLang's <c>prolang_hash&lt;T&gt;</c>
    /// intrinsic for primitives and strings.
    /// </summary>
    /// <remarks>
    /// Uses FNV-1a for strings and Murmur3/SplitMix32 mixing for integers so hashes are deterministic
    /// across runs and architectures (matching C99, ZeroPsp, and the upcoming MIPS backend).
    /// </remarks>
    public static class HashOps
    {

        #region Public Methods

        /// <summary>Combines two 32-bit hash codes.</summary>
        /// <param name="h1">First hash code.</param>
        /// <param name="h2">Second hash code.</param>
        public static int Combine(int h1, int h2)
        {
            uint mixed = unchecked(((uint)h1 * 16777619U) ^ (uint)h2);

            return unchecked((int)mixed);
        }

        /// <summary>Hashes a boolean value.</summary>
        /// <param name="value">Boolean to hash.</param>
        public static int HashBool(bool value)
        {
            return value ? 1231 : 1237;
        }

        /// <summary>Hashes a UTF-16 character.</summary>
        /// <param name="value">Character to hash.</param>
        public static int HashChar(char value)
        {
            return HashInt(value);
        }

        /// <summary>Hashes a 32-bit IEEE-754 float, normalizing negative zero to positive zero.</summary>
        /// <param name="value">Float to hash.</param>
        public static int HashFloat32(float value)
        {
            float normalized = value == 0.0f ? 0.0f : value;

            return HashInt(BitConverter.SingleToInt32Bits(normalized));
        }

        /// <summary>Hashes a 64-bit IEEE-754 double, normalizing negative zero to positive zero.</summary>
        /// <param name="value">Double to hash.</param>
        public static int HashFloat64(double value)
        {
            double normalized = value == 0.0 ? 0.0 : value;

            return HashLong(BitConverter.DoubleToInt64Bits(normalized));
        }

        /// <summary>Hashes a 32-bit signed integer with Murmur3 finalizer mixing.</summary>
        /// <param name="value">Integer to hash.</param>
        public static int HashInt(int value)
        {
            uint x = unchecked((uint)value);
            x ^= x >> 16;
            x = unchecked(x * 0x85EBCA6BU);
            x ^= x >> 13;
            x = unchecked(x * 0xC2B2AE35U);
            x ^= x >> 16;

            return unchecked((int)x);
        }

        /// <summary>Hashes a 64-bit signed integer.</summary>
        /// <param name="value">Integer to hash.</param>
        public static int HashLong(long value)
        {
            ulong u = unchecked((ulong)value);
            int lo = HashInt(unchecked((int)u));
            int hi = HashInt(unchecked((int)(u >> 32)));

            return Combine(lo, hi);
        }

        /// <summary>Hashes a string using deterministic ordinal 32-bit FNV-1a.</summary>
        /// <param name="value">String to hash, or <see langword="null"/>.</param>
        public static int HashString(string? value)
        {
            if (value is null)
            {
                return 0;
            }

            uint hash = 2166136261U;
            ReadOnlySpan<char> span = value.AsSpan();
            for (int i = 0; i < span.Length; i++)
            {
                hash ^= span[i];
                hash = unchecked(hash * 16777619U);
            }

            return unchecked((int)hash);
        }

        /// <summary>Hashes a 32-bit unsigned integer.</summary>
        /// <param name="value">Unsigned integer to hash.</param>
        public static int HashUInt(uint value)
        {
            return HashInt(unchecked((int)value));
        }

        /// <summary>Hashes a 64-bit unsigned integer.</summary>
        /// <param name="value">Unsigned integer to hash.</param>
        public static int HashULong(ulong value)
        {
            return HashLong(unchecked((long)value));
        }

        #endregion

    }
}
