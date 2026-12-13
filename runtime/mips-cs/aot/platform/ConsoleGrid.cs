#if !LEGACY_RENDERER
namespace ProLang.Psp
{
    internal static class ConsoleGrid
    {

        #region Fields

        private const int Columns = Snapshot.Width / 8;
        private const int Rows = Snapshot.Height / 10;

        [PspStorage(Columns * Rows, 4)]
        private static uint cells;
        private static int column;
        private static bool initialized;
        private static int row;

        #endregion

        #region Internal Methods

        internal static void Write(uint data, int length)
        {
            uint grid = Native.Address(ref cells);
            if (!initialized)
            {
                PspSdk.Fill(grid, ' ', Columns * Rows);
                initialized = true;
            }

            for (int i = 0; i < length; i++)
            {
                uint c = Native.Read8(data + (uint)i);
                if (c == '\r')
                {
                    column = 0;
                    continue;
                }

                if (c == '\n')
                {
                    NewLine(grid);
                    continue;
                }

                if (column >= Columns)
                {
                    NewLine(grid);
                }

                Native.Write8(grid + (uint)(row * Columns + column), c);
                column++;
            }

            Display.Clear(0);
            for (int r = 0; r < Rows; r++)
            {
                Display.DrawText(0, r * 10, grid + (uint)(r * Columns), Columns, 0xffffffff);
            }

            Display.Present(false);
        }

        #endregion

        #region Private Methods

        [PspImport("memmove")]
        private static uint Move(uint dest, uint source, uint bytes) => throw new PlatformNotSupportedException();

        private static void NewLine(uint grid)
        {
            column = 0;
            row++;
            if (row < Rows)
            {
                return;
            }

            const int Kept = (Rows - 1) * Columns;
            Move(grid, grid + Columns, Kept);
            PspSdk.Fill(grid + Kept, ' ', Columns);
            row = Rows - 1;
        }

        #endregion

    }
}
#endif

