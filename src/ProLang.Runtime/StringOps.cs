namespace ProLang.Runtime
{
    /// <summary>
    /// String operations whose ProLang semantics differ from the closest .NET equivalent.
    /// </summary>
    /// <remarks>
    /// Only the ones that need adapting live here. <c>length()</c> and <c>indexOf()</c> map straight
    /// onto <see cref="string"/> members and are still emitted as direct calls, since routing them
    /// through a wrapper would add a call frame for nothing.
    /// </remarks>
    public static class StringOps
    {

        #region Public Methods

        /// <summary>
        /// Returns the character at <paramref name="index"/>.
        /// </summary>
        /// <param name="str">The source string.</param>
        /// <param name="index">The zero-based UTF-16 code unit index.</param>
        /// <exception cref="ArgumentNullException"><paramref name="str"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside the string.</exception>
        /// <remarks>
        /// A UTF-16 code unit, not a rune: a character outside the basic multilingual plane is two
        /// units and reports each half separately. That matches <c>length()</c> and <c>charCode()</c>,
        /// which are also unit-based, so the three agree with one another.
        /// </remarks>
        public static char CharAt(string str, int index)
        {
            ArgumentNullException.ThrowIfNull(str);

            return str[index];
        }

        /// <summary>
        /// Returns the code unit at <paramref name="index"/> as an integer.
        /// </summary>
        /// <param name="str">The source string.</param>
        /// <param name="index">The zero-based UTF-16 code unit index.</param>
        /// <exception cref="ArgumentNullException"><paramref name="str"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside the string.</exception>
        /// <remarks>
        /// <para>
        /// The arithmetic counterpart to <see cref="CharAt"/>, which a char now is directly —
        /// <c>c - '0'</c> works without it. It remains for code written before the char type, and
        /// because an <c>int</c> is what the C backends' byte-based strings actually yield.
        /// </para>
        /// <para>
        /// A UTF-16 code unit, not a rune: a character outside the basic multilingual plane is two
        /// units and reports each half separately. That matches <c>length()</c> and <c>charAt()</c>,
        /// which are also unit-based, so the three agree with one another.
        /// </para>
        /// </remarks>
        public static int CharCode(string str, int index)
        {
            ArgumentNullException.ThrowIfNull(str);

            return str[index];
        }

        // ── string(x) conversions ────────────────────────────────────────────────────────────
        //
        // ProLang's string(x) used to compile to `box` followed by a virtual Object::ToString()
        // call, which allocated once per conversion — 72% of all boxing in the compiled corpus,
        // and a per-iteration allocation in any loop that formats a number. These overloads let
        // the emitter pick by the operand's static type and call directly, with no boxing.
        //
        // Each one calls the same ToString() the virtual dispatch would have reached, so results
        // are byte-for-byte identical to the previous behaviour, culture included.

        /// <summary>Formats a signed 32-bit integer. Covers <c>int</c>, <c>int8</c>, <c>int16</c>, and enums.</summary>
        /// <param name="value">The signed 32-bit integer to format.</param>
        public static string From(int value)
        {
            return value.ToString();
        }

        /// <summary>Formats an unsigned 32-bit integer. Covers <c>uint32</c>, <c>uint8</c>, and <c>uint16</c>.</summary>
        /// <param name="value">The unsigned 32-bit integer to format.</param>
        public static string From(uint value)
        {
            return value.ToString();
        }

        /// <summary>Formats a signed 64-bit integer.</summary>
        /// <param name="value">The signed 64-bit integer to format.</param>
        public static string From(long value)
        {
            return value.ToString();
        }

        /// <summary>Formats an unsigned 64-bit integer.</summary>
        /// <param name="value">The unsigned 64-bit integer to format.</param>
        public static string From(ulong value)
        {
            return value.ToString();
        }

        /// <summary>Formats a boolean as <c>True</c> or <c>False</c>.</summary>
        /// <param name="value">The boolean value to format.</param>
        public static string From(bool value)
        {
            return value.ToString();
        }

        /// <summary>
        /// Returns the character as a one-character string.
        /// </summary>
        /// <param name="value">The character to format.</param>
        /// <remarks>
        /// What <c>string(c)</c> and <c>"text" + c</c> compile to. The obvious
        /// <c>value.ToString()</c> does the same thing; spelled out here so the overload set has
        /// every primitive and the emitter's table has no gaps.
        /// </remarks>
        public static string From(char value)
        {
            return value.ToString();
        }

        /// <summary>Formats a single-precision float.</summary>
        /// <param name="value">The single-precision float to format.</param>
        public static string From(float value)
        {
            return value.ToString();
        }

        /// <summary>Formats a double-precision float.</summary>
        /// <param name="value">The double-precision float to format.</param>
        public static string From(double value)
        {
            return value.ToString();
        }

        /// <summary>Returns the string unchanged. Present so the emitter has a uniform target.</summary>
        /// <param name="value">The string to return.</param>
        public static string From(string value)
        {
            return value;
        }

        /// <summary>
        /// Formats a value whose type is only known at runtime.
        /// </summary>
        /// <param name="value">The runtime value to format.</param>
        /// <remarks>
        /// The fallback for a genuine <c>any</c>, and the only overload that can involve boxing —
        /// which by then the caller has already paid for, because the value reached here as an
        /// <see cref="object"/>.
        /// </remarks>
        public static string From(object? value)
        {
            return value?.ToString() ?? string.Empty;
        }

        /// <summary>
        /// Returns a new string holding a copy of the characters in <paramref name="chars"/>.
        /// </summary>
        /// <param name="chars">The characters to copy, in order. An empty slice yields <see cref="string.Empty"/>.</param>
        /// <returns>A string whose code unit at every index <c>i</c> is <c>chars[i]</c>.</returns>
        /// <example>
        /// <code>
        /// import "string"
        ///
        /// let buf: mut [char] = slice_alloc&lt;char&gt;(3)
        /// buf[0] = 'a'
        /// buf[1] = 'b'
        /// buf[2] = 'c'
        /// print(string_from_chars(buf))   // abc
        /// </code>
        /// </example>
        /// <remarks>
        /// Backs <c>string_from_chars</c>, the one primitive <c>std/text/builder</c> needs to turn
        /// its buffer into text: a single allocation and copy, where assembling the same text with
        /// repeated <c>+</c> recopies everything appended so far on every step. The span is read
        /// in place, so no intermediate array is made. Characters are UTF-16 code units, the same
        /// units <c>charAt()</c> returns, so the two are inverses.
        /// </remarks>
        public static string FromChars(Slice<char> chars)
        {
            return new string(chars.AsReadOnlySpan());
        }

        /// <summary>
        /// Returns the substring from <paramref name="start"/> up to but not including
        /// <paramref name="end"/>.
        /// </summary>
        /// <param name="str">The source string.</param>
        /// <param name="start">The inclusive start index.</param>
        /// <param name="end">The exclusive end index.</param>
        /// <exception cref="ArgumentNullException"><paramref name="str"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The range is outside the string, or end precedes start.</exception>
        /// <remarks>
        /// ProLang's end index is exclusive; <see cref="string.Substring(int, int)"/> takes a length.
        /// The conversion needed two scratch locals per call site when emitted as IL.
        /// </remarks>
        public static string Substring(string str, int start, int end)
        {
            ArgumentNullException.ThrowIfNull(str);

            return str.Substring(start, end - start);
        }

        #endregion

    }
}
