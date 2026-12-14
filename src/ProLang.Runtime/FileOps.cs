namespace ProLang.Runtime
{
    /// <summary>
    /// Binary file I/O helpers backing ProLang's <c>import "fs"</c> module.
    /// </summary>
    public static class FileOps
    {

        #region Public Methods

        /// <summary>
        /// Writes every byte in <paramref name="data"/> to <paramref name="path"/>, creating or
        /// overwriting the destination file without allocating an intermediate byte array.
        /// </summary>
        /// <param name="path">Destination file path.</param>
        /// <param name="data">Slice of bytes to write.</param>
        public static void WriteBytes(string path, Slice<byte> data)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);

            using FileStream stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            ReadOnlySpan<byte> span = data.AsReadOnlySpan();
            if (!span.IsEmpty)
            {
                stream.Write(span);
            }
        }

        #endregion

    }
}
