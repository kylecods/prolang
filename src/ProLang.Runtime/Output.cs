using System.Text;

namespace ProLang.Runtime
{
    /// <summary>
    /// Collects everything a ProLang program prints and flushes it when the program ends.
    /// </summary>
    /// <remarks>
    /// <para>
    /// ProLang buffers <c>print()</c> rather than writing straight through, so that a program's
    /// output appears as one block and can be captured whole for testing. The compiler emits a call
    /// to <see cref="Initialize"/> before the user's <c>main</c> and to <see cref="Flush"/> after it.
    /// </para>
    /// <para>
    /// This used to be three methods of hand-written IL synthesised into every compiled assembly
    /// (<c>__InitializeOutput</c>, <c>__AppendToOutput</c>, <c>__FlushOutput</c>). Expressing it as
    /// ordinary C# means it can be read, changed, and tested directly.
    /// </para>
    /// </remarks>
    public static class Output
    {

        #region Fields

        private static readonly StringBuilder _buffer = new();

        #endregion

        #region Public Methods

        /// <summary>Writes everything buffered so far to stdout and empties the buffer.</summary>
        /// <remarks>
        /// Emptying matters: <see cref="ConsoleOps"/> flushes through here before writing directly,
        /// so that buffered and direct output interleave in the order the program produced them.
        /// Leaving the buffer intact would reprint it on the next flush.
        /// </remarks>
        public static void Flush()
        {
            if (_buffer.Length == 0)
            {
                return;
            }

            // The buffer already ends with a newline from the last AppendLine, so Write rather than
            // WriteLine keeps a program's output free of a spurious trailing blank line.
            Console.Write(_buffer.ToString());
            _buffer.Clear();
        }

        /// <summary>Starts a fresh output buffer. Called once before the program's entry point.</summary>
        public static void Initialize()
        {
            _buffer.Clear();
        }

        /// <summary>
        /// Appends one <c>print()</c> call's value, followed by a newline.
        /// </summary>
        /// <param name="value">
        /// A value whose type is only known at runtime. <c>any</c> is <see cref="object"/> at the IL
        /// level, so this accepts everything.
        /// </param>
        /// <remarks>
        /// The typed overloads below exist so the emitter can avoid boxing when the argument's type
        /// is statically known. <c>print</c> declares its parameter as <c>any</c>, so before they
        /// existed every <c>print(someInt)</c> allocated.
        /// </remarks>
        public static void Write(object? value)
        {
            _buffer.AppendLine(Convert.ToString(value));
        }

        /// <summary>Appends a string directly, with no conversion.</summary>
        /// <param name="value">The string to append.</param>
        public static void Write(string? value)
        {
            _buffer.AppendLine(value);
        }

        /// <inheritdoc cref="Write(object?)"/>
        public static void Write(int value)
        {
            _buffer.AppendLine(value.ToString());
        }

        /// <inheritdoc cref="Write(object?)"/>
        public static void Write(uint value)
        {
            _buffer.AppendLine(value.ToString());
        }

        /// <inheritdoc cref="Write(object?)"/>
        public static void Write(long value)
        {
            _buffer.AppendLine(value.ToString());
        }

        /// <inheritdoc cref="Write(object?)"/>
        public static void Write(ulong value)
        {
            _buffer.AppendLine(value.ToString());
        }

        /// <inheritdoc cref="Write(object?)"/>
        public static void Write(bool value)
        {
            _buffer.AppendLine(value.ToString());
        }

        /// <inheritdoc cref="Write(object?)"/>
        public static void Write(float value)
        {
            _buffer.AppendLine(value.ToString());
        }

        /// <inheritdoc cref="Write(object?)"/>
        public static void Write(double value)
        {
            _buffer.AppendLine(value.ToString());
        }

        /// <summary>
        /// Appends the character itself, not its code point.
        /// </summary>
        /// <param name="value">The character to append.</param>
        /// <remarks>
        /// A char rides the IL stack in int32 form, so it could take the int overload — but then
        /// <c>print('a')</c> would output 97, which is never what anyone meant by printing a character.
        /// </remarks>
        public static void Write(char value)
        {
            _buffer.AppendLine(value.ToString());
        }

        #endregion

    }
}
