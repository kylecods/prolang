using ProLang.Compiler;
using ProLang.Symbols;
using ProLang.Syntax;
using ProLang.Text;

namespace ProLang.Cli
{
    internal sealed class ProLangRepl : Repl
    {

        #region Fields

        private bool _loadingSubmission;

        private ProLangCompilation? _previous;

        private bool _showProgram;

        private bool _showTree;

        #endregion

        #region Constructors

        public ProLangRepl()
        {
            LoadSubmissions();
        }

        #endregion

        #region Protected Methods

        protected override void DumpFunction(string[] args)
        {
            string functionName = args[0];

            if (_previous is null)
            {
                return;
            }

            ProLangCompilation compilation = _previous;

            FunctionSymbol? symbol = compilation.GetSymbols().OfType<FunctionSymbol>().SingleOrDefault(f => f.Name == functionName);

            if (symbol is null)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"error: function '{functionName}' does not exist");
                Console.ResetColor();
                return;
            }

            compilation.EmitTree(symbol, Console.Out);
        }

        protected override void EvaluateSubmission(string text)
        {
            SyntaxTree syntaxTree = SyntaxTree.Parse(text);

            if (_showTree)
            {
                syntaxTree.Root.WriteTo(Console.Out);
            }

            if (syntaxTree.Diagnostics.Any())
            {
                Console.Out.WriteDiagnostics(syntaxTree.Diagnostics);
                return;
            }

            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine("REPL now supports syntax checking and diagnostic feedback only; compilation to assembly is required for execution.");
            Console.ResetColor();
        }

        protected override bool IsCompleteSubmission(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return true;
            }

            bool lastTwoLinesAreBlank = text.Split(Environment.NewLine)
                .Reverse().TakeWhile(s => string.IsNullOrEmpty(s))
                .Take(2).Count() == 2;

            if (lastTwoLinesAreBlank)
            {
                return true;
            }

            SyntaxTree syntaxTree = SyntaxTree.Parse(text);

            if (syntaxTree.Root.Declarations.Last().GetLastToken().IsMissing)
            {
                return false;
            }

            return true;
        }

        protected override void ListSymbols(string[] args)
        {
            if (_previous is null)
            {
                return;
            }
            ProLangCompilation compilation = _previous;

            IOrderedEnumerable<Symbol> symbols = compilation.GetSymbols().OrderBy(s => s.Kind).ThenBy(s => s.Name);

            foreach (Symbol symbol in symbols)
            {
                symbol.WriteTo(Console.Out);
                Console.WriteLine();
            }
        }

        protected override void LoadScriptFile(string[] args)
        {
            string path = Path.GetFullPath(args[0]);

            if (!File.Exists(path))
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"error: file does not exist '{path}'");
                Console.ResetColor();

                return;
            }

            string text = File.ReadAllText(path);

            EvaluateSubmission(text);
        }

        protected override void RenderLine(string line)
        {
            System.Collections.Immutable.ImmutableArray<SyntaxToken> tokens = SyntaxTree.ParseTokens(line);
            foreach (SyntaxToken token in tokens)
            {
                bool isKeyword = token.Kind.ToString().EndsWith("Keyword", StringComparison.Ordinal);
                bool isNumber = token.Kind == SyntaxKind.NumberToken;
                bool isIdentifier = token.Kind == SyntaxKind.IdentifierToken;
                bool isString = token.Kind is SyntaxKind.StringToken or SyntaxKind.CharToken;

                if (isKeyword)
                {
                    Console.ForegroundColor = ConsoleColor.Blue;
                }
                else if (isIdentifier)
                {
                    Console.ForegroundColor = ConsoleColor.DarkYellow;
                }
                else if (isNumber)
                {
                    Console.ForegroundColor = ConsoleColor.Cyan;
                }
                else if (isString)
                {
                    Console.ForegroundColor = ConsoleColor.Magenta;
                }
                else
                {
                    Console.ForegroundColor = ConsoleColor.DarkGray;
                }

                Console.Write(token.Text);

                Console.ResetColor();
            }
        }

        // The [MetaCommand] attributes document each command; the base class's command table calls
        // these overrides. Registration is explicit now — see Repl.InitializeMetaCommands.

        protected override void ResetSubmissions()
        {
            _previous = null;
            ClearSubmissions();
        }

        protected override void ShowBoundTree()
        {
            _showProgram = !_showProgram;

            Console.WriteLine(_showProgram ? "Showing bound tree" : "Not showing bound tree.");
        }

        protected override void ShowParseTree()
        {
            _showTree = !_showTree;

            Console.WriteLine(_showTree ? "Showing parse trees." : "Not showing parse trees.");
        }

        #endregion

        #region Private Methods

        private static void ClearSubmissions()
        {
            string dir = GetSubmissionsDirectory();

            if (Directory.Exists(dir))
            {
                Directory.Delete(GetSubmissionsDirectory(), true);
            }
        }

        private static string GetSubmissionsDirectory()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

            string submissionsDirectory = Path.Combine(localAppData, "ProLang", "Sumbmissions");

            return submissionsDirectory;
        }

        private void LoadSubmissions()
        {
            string submissionsDirectory = GetSubmissionsDirectory();

            if (!Directory.Exists(submissionsDirectory))
            {
                return;
            }

            string[] files = Directory.GetFiles(submissionsDirectory).OrderBy(f => f).ToArray();

            if (files.Length == 0)
            {
                return;
            }

            Console.ForegroundColor = ConsoleColor.DarkGray;

            Console.WriteLine($"Loaded {files.Length} submission(s)");
            Console.ResetColor();

            _loadingSubmission = true;

            foreach (string file in files)
            {
                string text = File.ReadAllText(file);

                EvaluateSubmission(text);
            }

            _loadingSubmission = false;
        }

        private void SaveSubmission(string text)
        {
            if (_loadingSubmission)
            {
                return;
            }

            string submissionsDirectory = GetSubmissionsDirectory();

            Directory.CreateDirectory(submissionsDirectory);

            int count = Directory.GetFiles(submissionsDirectory).Length;
            string name = $"submission{count:0000}";
            string fileName = Path.Combine(submissionsDirectory, name);
            File.WriteAllText(fileName, text);
        }

        #endregion

    }
}
