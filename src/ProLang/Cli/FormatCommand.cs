using System.Collections.Frozen;
using System.Globalization;
using System.Text;

using ProLang.Lsp.Handlers;
using ProLang.Lsp.Protocol;
using ProLang.Text;

namespace ProLang.Cli
{
    /// <summary>
    /// <c>prolang format</c> — formats ProLang source files in place, checks formatting, or writes
    /// formatted source to standard output.
    /// </summary>
    /// <example>
    /// <code>
    /// prolang format main.prl
    /// prolang format --check src/
    /// prolang format --stdout main.prl
    /// prolang format --stdin &lt; main.prl
    /// </code>
    /// </example>
    /// <remarks>
    /// Shares the token-driven formatter in <see cref="FormattingHandler"/> so the CLI and the
    /// language server produce identical output for every ProLang file.
    /// </remarks>
    internal static class FormatCommand
    {

        #region Fields

        private static readonly FrozenSet<string> SkippedDirectories = FrozenSet.ToFrozenSet(
            [".git", ".prolang", ".vs", "artifacts", "bin", "node_modules", "obj", "out"],
            StringComparer.OrdinalIgnoreCase);

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        private static readonly UTF8Encoding Utf8WithBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

        #endregion

        #region Public Methods

        /// <summary>
        /// Executes the <c>prolang format</c> command with the supplied arguments and I/O streams.
        /// </summary>
        /// <param name="args">Command-line arguments following the <c>format</c> verb.</param>
        /// <param name="stdin">Optional standard input reader; defaults to <see cref="Console.In"/>.</param>
        /// <param name="stdout">Optional standard output writer; defaults to <see cref="Console.Out"/>.</param>
        /// <param name="stderr">Optional standard error writer; defaults to <see cref="Console.Error"/>.</param>
        /// <returns><c>0</c> on success; <c>1</c> on invalid arguments, missing paths, or unformatted files under <c>--check</c>.</returns>
        public static int Run(string[] args, TextReader? stdin = null, TextWriter? stdout = null, TextWriter? stderr = null)
        {
            ArgumentNullException.ThrowIfNull(args);

            TextReader input = stdin ?? Console.In;
            TextWriter output = stdout ?? Console.Out;
            TextWriter error = stderr ?? Console.Error;

            bool checkOnly = false;
            bool writeToStdout = false;
            bool readFromStdin = false;
            bool useTabs = false;
            int indentSize = 4;
            List<string> rawTargets = new List<string>();

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];

                if (arg is "-h" or "--help")
                {
                    PrintHelp(output);

                    return 0;
                }
                else if (string.Equals(arg, "--check", StringComparison.Ordinal))
                {
                    checkOnly = true;
                }
                else if (string.Equals(arg, "--stdout", StringComparison.Ordinal))
                {
                    writeToStdout = true;
                }
                else if (string.Equals(arg, "--stdin", StringComparison.Ordinal) || string.Equals(arg, "-", StringComparison.Ordinal))
                {
                    readFromStdin = true;
                }
                else if (string.Equals(arg, "--tabs", StringComparison.Ordinal))
                {
                    useTabs = true;
                }
                else if (arg.StartsWith("--indent=", StringComparison.Ordinal))
                {
                    if (!TryParseIndentSize(arg["--indent=".Length..], out indentSize))
                    {
                        error.WriteLine($"prolang format: invalid indent size '{arg["--indent=".Length..]}' (expected a positive integer)");

                        return 1;
                    }
                }
                else if (arg.StartsWith("--indent-size=", StringComparison.Ordinal))
                {
                    if (!TryParseIndentSize(arg["--indent-size=".Length..], out indentSize))
                    {
                        error.WriteLine($"prolang format: invalid indent size '{arg["--indent-size=".Length..]}' (expected a positive integer)");

                        return 1;
                    }
                }
                else if (string.Equals(arg, "--indent", StringComparison.Ordinal) || string.Equals(arg, "--indent-size", StringComparison.Ordinal))
                {
                    if (i + 1 >= args.Length)
                    {
                        error.WriteLine($"prolang format: missing value for '{arg}'");

                        return 1;
                    }

                    i++;

                    if (!TryParseIndentSize(args[i], out indentSize))
                    {
                        error.WriteLine($"prolang format: invalid indent size '{args[i]}' (expected a positive integer)");

                        return 1;
                    }
                }
                else if (arg.StartsWith("-", StringComparison.Ordinal))
                {
                    error.WriteLine($"prolang format: unrecognised option '{arg}'");
                    PrintHelp(error);

                    return 1;
                }
                else
                {
                    rawTargets.Add(arg);
                }
            }

            FormattingOptions options = new FormattingOptions
            {
                TabSize = indentSize,
                InsertSpaces = !useTabs,
            };

            if (readFromStdin)
            {
                if (rawTargets.Count > 0)
                {
                    error.WriteLine("prolang format: cannot combine --stdin with file or directory paths");

                    return 1;
                }

                string source = input.ReadToEnd();
                string formatted = FormattingHandler.Reindent(SourceText.From(source, "<stdin>"), options);

                if (checkOnly)
                {
                    if (!string.Equals(source, formatted, StringComparison.Ordinal))
                    {
                        output.WriteLine("needs formatting: <stdin>");

                        return 1;
                    }

                    return 0;
                }

                output.Write(formatted);

                return 0;
            }

            if (rawTargets.Count == 0)
            {
                error.WriteLine("prolang format: need at least one file or directory path (or --stdin)");
                PrintHelp(error);

                return 1;
            }

            List<string> files = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string target in rawTargets)
            {
                if (File.Exists(target))
                {
                    AddUniqueFile(files, seen, target);
                }
                else if (Directory.Exists(target))
                {
                    CollectDirectoryFiles(target, files, seen);
                }
                else
                {
                    error.WriteLine($"prolang format: path '{target}' does not exist");

                    return 1;
                }
            }

            if (writeToStdout)
            {
                if (files.Count != 1)
                {
                    error.WriteLine($"prolang format: --stdout requires exactly one file (found {files.Count})");

                    return 1;
                }

                string filePath = files[0];
                string source = ReadTextPreservingBom(filePath, out _);
                string formatted = FormattingHandler.Reindent(SourceText.From(source, filePath), options);

                if (checkOnly)
                {
                    if (!string.Equals(source, formatted, StringComparison.Ordinal))
                    {
                        output.WriteLine($"needs formatting: {filePath}");

                        return 1;
                    }

                    return 0;
                }

                output.Write(formatted);

                return 0;
            }

            int unformattedCount = 0;

            foreach (string filePath in files)
            {
                string source = ReadTextPreservingBom(filePath, out bool hasBom);
                string formatted = FormattingHandler.Reindent(SourceText.From(source, filePath), options);

                if (string.Equals(source, formatted, StringComparison.Ordinal))
                {
                    continue;
                }

                unformattedCount++;

                if (checkOnly)
                {
                    output.WriteLine($"needs formatting: {filePath}");
                }
                else
                {
                    File.WriteAllText(filePath, formatted, hasBom ? Utf8WithBom : Utf8NoBom);
                    output.WriteLine($"formatted {filePath}");
                }
            }

            if (checkOnly && unformattedCount > 0)
            {
                return 1;
            }

            return 0;
        }

        #endregion

        #region Private Methods

        private static void AddUniqueFile(List<string> files, HashSet<string> seen, string path)
        {
            string fullPath = Path.GetFullPath(path);

            if (seen.Add(fullPath))
            {
                files.Add(path);
            }
        }

        private static void CollectDirectoryFiles(string directoryPath, List<string> files, HashSet<string> seen)
        {
            string[] entries;

            try
            {
                entries = Directory.GetFileSystemEntries(directoryPath);
            }
            catch (IOException)
            {
                return;
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }

            Array.Sort(entries, static (a, b) =>
            {
                int cmp = StringComparer.OrdinalIgnoreCase.Compare(a, b);

                return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a, b);
            });

            foreach (string entry in entries)
            {
                if (Directory.Exists(entry))
                {
                    string name = Path.GetFileName(entry);

                    if (!SkippedDirectories.Contains(name))
                    {
                        CollectDirectoryFiles(entry, files, seen);
                    }
                }
                else if (entry.EndsWith(".prl", StringComparison.OrdinalIgnoreCase))
                {
                    AddUniqueFile(files, seen, entry);
                }
            }
        }

        private static void PrintHelp(TextWriter writer)
        {
            writer.WriteLine("usage: prolang format [options] <file-or-dir...>");
            writer.WriteLine("       prolang format [options] --stdin");
            writer.WriteLine();
            writer.WriteLine("  Formats ProLang (.prl) source files in place using the lexer-driven formatter.");
            writer.WriteLine("  Directories are walked recursively for *.prl files.");
            writer.WriteLine();
            writer.WriteLine("  --check              Report unformatted files without modifying them (exit 1 if any change).");
            writer.WriteLine("  --stdout             Print formatted output to stdout instead of writing in place.");
            writer.WriteLine("  --stdin, -           Read ProLang source from stdin and write formatted output to stdout.");
            writer.WriteLine("  --indent=N           Spaces per indentation level (default: 4).");
            writer.WriteLine("  --tabs               Indent with tabs instead of spaces.");
            writer.WriteLine("  -h, --help           Show this help message.");
        }

        private static string ReadTextPreservingBom(string path, out bool hasBom)
        {
            byte[] bytes = File.ReadAllBytes(path);
            hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            int offset = hasBom ? 3 : 0;

            return Utf8NoBom.GetString(bytes, offset, bytes.Length - offset);
        }

        private static bool TryParseIndentSize(string text, out int indentSize)
        {
            if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) && parsed >= 1)
            {
                indentSize = parsed;

                return true;
            }

            indentSize = 0;

            return false;
        }

        #endregion

    }
}
