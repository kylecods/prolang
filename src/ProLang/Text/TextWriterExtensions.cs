using System.CodeDom.Compiler;

using ProLang.Parse;

namespace ProLang.Text
{
    internal static class TextWriterExtensions
    {

        #region Public Methods

        public static bool IsConsoleOut(this TextWriter writer)
        {
            if (writer == Console.Out)
            {
                return true;
            }

            if (writer is IndentedTextWriter iw && iw.InnerWriter.IsConsoleOut())
            {
                return true;
            }

            return false;
        }

        public static void ResetColor(this TextWriter writer)
        {
            if (writer.IsConsoleOut())
            {
                Console.ResetColor();
            }
        }

        public static void SetForeground(this TextWriter writer, ConsoleColor color)
        {
            if (writer.IsConsoleOut())
            {
                Console.ForegroundColor = color;
            }
        }

        public static void WriteDiagnostics(this TextWriter writer, IEnumerable<Diagnostic> diagnostics)
        {
            foreach (Diagnostic diagnostic in diagnostics.Where(d => d.Location.Text is null))
            {
                writer.SetForeground(ConsoleColor.DarkRed);
                writer.WriteLine(diagnostic.Message);
                writer.ResetColor();
            }

            foreach (Diagnostic diagnostic in diagnostics.OrderBy(d => d.Location.Text is not null)
                         .ThenBy(d => d.Location.Span.Start)
                         .ThenBy(d => d.Location.Span.Length))
            {
                SourceText text = diagnostic.Location.Text;
                if (text is null)
                {
                    writer.SetForeground(ConsoleColor.DarkRed);
                    writer.WriteLine(diagnostic.Message);
                    writer.ResetColor();
                    continue;
                }

                string fileName = diagnostic.Location.FileName;
                int startLine = diagnostic.Location.StartLine + 1;
                int startCharacter = diagnostic.Location.StartCharacter + 1;
                int endLine = diagnostic.Location.EndLine + 1;
                int endCharacter = diagnostic.Location.EndCharacter + 1;

                TextSpan span = diagnostic.Location.Span;

                writer.WriteLine();

                writer.SetForeground(ConsoleColor.DarkRed);

                writer.Write($"{fileName}({startLine},{startCharacter},{endLine},{endCharacter}): ");
                writer.WriteLine(diagnostic);
                writer.ResetColor();

                try
                {
                    int lineIndex = text.GetLineIndex(span.Start);
                    TextLine line = text.Lines[lineIndex];

                    TextSpan prefixSpan = TextSpan.FromBounds(line.Start, span.Start);
                    TextSpan suffixSpan = TextSpan.FromBounds(span.End, line.End);

                    string prefix = text.ToString(prefixSpan);
                    string error = text.ToString(span);
                    string suffix = text.ToString(suffixSpan);

                    writer.Write("    ");
                    writer.Write(prefix);

                    writer.SetForeground(ConsoleColor.DarkRed);
                    writer.Write(error);
                    writer.ResetColor();

                    writer.Write(suffix);
                }
                catch
                {
                    // If we can't properly show the error context, just show the message
                }

                writer.WriteLine();
            }

            writer.WriteLine();
        }

        public static void WriteIdentifier(this TextWriter writer, string text)
        {
            writer.SetForeground(ConsoleColor.DarkYellow);
            writer.Write(text);
            writer.ResetColor();
        }

        public static void WriteKeyword(this TextWriter writer, string text)
        {
            writer.SetForeground(ConsoleColor.Blue);
            writer.Write(text);
            writer.ResetColor();
        }

        public static void WriteNumber(this TextWriter writer, string text)
        {
            writer.SetForeground(ConsoleColor.Cyan);
            writer.Write(text);
            writer.ResetColor();
        }

        public static void WritePunctuation(this TextWriter writer, string text)
        {
            writer.SetForeground(ConsoleColor.DarkGray);
            writer.Write(text);
            writer.ResetColor();
        }

        public static void WriteString(this TextWriter writer, string text)
        {
            writer.SetForeground(ConsoleColor.Magenta);
            writer.Write(text);
            writer.ResetColor();
        }

        #endregion

    }
}
