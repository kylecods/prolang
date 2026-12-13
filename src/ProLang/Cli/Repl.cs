using System.Collections.Frozen;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Reflection;
using System.Text;

using ProLang.Text;

namespace ProLang.Cli
{
    internal abstract class Repl
    {

        #region Fields

        /// <summary>
        /// The argument names each command shows in <c>#help</c>, keyed by command name.
        /// </summary>
        private static readonly FrozenDictionary<string, string[]> CommandArgumentNames =
            new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["load"] = ["path"],
                ["dump"] = ["function"],
            }.ToFrozenDictionary(StringComparer.Ordinal);

        private bool _done;

        private readonly List<MetaCommand> _metaCommands = new();

        private readonly List<string> _submissionHistory = new();

        private int _submissionHistoryIndex;

        #endregion

        #region Constructors

        protected Repl()
        {
            InitializeMetaCommands();
        }

        #endregion

        #region Public Methods

        public void Run()
        {
            while (true)
            {
                string text = EditSubmission();
                if (string.IsNullOrEmpty(text))
                {
                    return;
                }

                if (!text.Contains(Environment.NewLine, StringComparison.Ordinal) && text.StartsWith("#", StringComparison.Ordinal))
                {
                    EvaluateMetaCommand(text);
                }
                else
                {
                    EvaluateSubmission(text);
                }

                _submissionHistory.Add(text);
                _submissionHistoryIndex = 0;
            }
        }

        #endregion

        #region Protected Methods

        protected void ClearHistory()
        {
            _submissionHistory.Clear();
        }

        /// <summary>Hook for subclasses that can dump a function's bound tree.</summary>
        protected virtual void DumpFunction(string[] args)
        {
        }

        [MetaCommand("help", "Shows help")]
        protected void EvaluateHelp()
        {
            int maxNameLength = _metaCommands.Max(mc => mc.Name.Length);

            foreach (MetaCommand metaCommand in _metaCommands.OrderBy(mc => mc.Name))
            {
                // Commands that take arguments are the ones whose handlers read them; the base class
                // cannot see that, so it is declared per command in the registration table.
                string[] argNames = CommandArgumentNames.TryGetValue(metaCommand.Name, out string[]? names)
                    ? names
                    : Array.Empty<string>();

                if (argNames.Length == 0)
                {

                    string paddedName = metaCommand.Name.PadRight(maxNameLength);

                    Console.Out.WritePunctuation("#");
                    Console.Out.WriteIdentifier(paddedName);

                }
                else
                {
                    Console.Out.WritePunctuation("#");
                    Console.Out.WriteIdentifier(metaCommand.Name);

                    foreach (string argName in argNames)
                    {
                        Console.Out.Write(" ");
                        Console.Out.WritePunctuation("<");
                        Console.Out.WriteIdentifier(argName);
                        Console.Out.WritePunctuation(">");
                    }

                    Console.Out.WriteLine();
                    Console.Out.Write(" ");

                    for (int _ = 0; _ < maxNameLength; _++)
                    {
                        Console.Out.Write(" ");
                    }
                }
                Console.Out.Write(" ");
                Console.Out.Write(" ");
                Console.Out.Write(" ");
            }
        }

        protected abstract void EvaluateSubmission(string text);

        protected abstract bool IsCompleteSubmission(string text);

        /// <summary>Hook for subclasses that can list session symbols.</summary>
        protected virtual void ListSymbols(string[] args)
        {
        }

        /// <summary>Hook for subclasses that can load a script file into the session.</summary>
        protected virtual void LoadScriptFile(string[] args)
        {
        }

        protected virtual void RenderLine(string line)
        {
            Console.Write(line);
        }

        /// <summary>Hook for subclasses that keep state the reset command clears.</summary>
        protected virtual void ResetSubmissions()
        {
            _submissionHistory.Clear();
            _submissionHistoryIndex = 0;
        }

        /// <summary>Hook for subclasses that can render the bound tree.</summary>
        protected virtual void ShowBoundTree()
        {
        }

        /// <summary>Hook for subclasses that can render the parse tree.</summary>
        protected virtual void ShowParseTree()
        {
        }

        #endregion

        #region Private Methods

        private string EditSubmission()
        {
            _done = false;

            ObservableCollection<string> document = new ObservableCollection<string>() { "" };
            SubmissionView view = new SubmissionView(RenderLine, document);

            while (!_done)
            {
                ConsoleKeyInfo key = Console.ReadKey(true);
                HandleKey(key, document, view);
            }

            view.CurrentLine = document.Count - 1;
            view.CurrentCharacter = document[view.CurrentLine].Length;

            Console.WriteLine();

            return string.Join(Environment.NewLine, document);
        }

        private void EvaluateMetaCommand(string input)
        {
            List<string> args = new List<string>();

            bool inQuotes = false;

            int position = 1;

            StringBuilder sb = new StringBuilder();

            while (position < input.Length)
            {
                char c = input[position];

                char l = position + 1 >= input.Length ? '\0' : input[position + 1];

                if (char.IsWhiteSpace(c))
                {
                    if (!inQuotes)
                    {
                        CommitPendingArgument();
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                else if (c == '\"')
                {
                    if (!inQuotes)
                    {
                        inQuotes = true;
                    }
                    else if (l == '\"')
                    {
                        sb.Append(c);
                        position++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    sb.Append(c);
                }
                position++;
            }
            CommitPendingArgument();

            void CommitPendingArgument()
            {
                string arg = sb.ToString();

                if (!string.IsNullOrWhiteSpace(arg))
                {
                    args.Add(arg);
                }
                sb.Clear();
            }

            string commandName = args[0];

            if (args.Count > 0)
            {
                args.RemoveAt(0);
            }

            MetaCommand? command = _metaCommands.SingleOrDefault(mc => mc.Name == commandName);

            if (command is null)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"Invalid command {input}.");
                Console.ResetColor();

                return;
            }

            // Handlers take a string[]; arity is enforced by the concrete REPL, which knows each
            // command's expected argument count. Zero-argument commands ignore what was passed.
            command.Handler(args.ToArray());
        }

        private void HandleBackSpace(ObservableCollection<string> document, SubmissionView view)
        {
            int start = view.CurrentCharacter;

            if (start == 0)
            {
                if (view.CurrentLine == 0)
                {
                    return;
                }

                string currentLine = document[view.CurrentLine];
                string previousLine = document[view.CurrentLine - 1];
                document.RemoveAt(view.CurrentLine);
                view.CurrentLine--;
                document[view.CurrentLine] = previousLine + currentLine;
                view.CurrentCharacter = previousLine.Length;
            }
            else
            {
                int lineIndex = view.CurrentLine;
                string line = document[lineIndex];
                string before = line.Substring(0, start - 1);
                string after = line.Substring(start);
                document[lineIndex] = before + after;
                view.CurrentCharacter--;
            }
        }

        private void HandleControlEnter(ObservableCollection<string> document, SubmissionView view)
        {
            InsertLine(document, view);
        }

        private void HandleDelete(ObservableCollection<string> document, SubmissionView view)
        {
            int lineIndex = view.CurrentLine;
            string line = document[lineIndex];
            int start = view.CurrentCharacter;
            if (start >= line.Length)
            {
                if (view.CurrentLine == document.Count - 1)
                {
                    return;
                }

                string nextLine = document[view.CurrentLine + 1];
                document[view.CurrentLine] += nextLine;
                document.RemoveAt(view.CurrentLine + 1);
                return;
            }

            string before = line.Substring(0, start);
            string after = line.Substring(start + 1);
            document[lineIndex] = before + after;
        }

        private void HandleDownArrow(ObservableCollection<string> document, SubmissionView view)
        {
            if (view.CurrentLine < document.Count - 1)
            {
                view.CurrentLine++;
            }
        }

        private void HandleEnd(ObservableCollection<string> document, SubmissionView view)
        {
            view.CurrentCharacter = document[view.CurrentLine].Length;
        }

        private void HandleEnter(ObservableCollection<string> document, SubmissionView view)
        {
            string submissionText = string.Join(Environment.NewLine, document);

            if (submissionText.StartsWith("#", StringComparison.Ordinal) || IsCompleteSubmission(submissionText))
            {
                _done = true;
                return;
            }

            InsertLine(document, view);
        }

        private void HandleEscape(ObservableCollection<string> document, SubmissionView view)
        {
            document.Clear();
            document.Add(string.Empty);
            view.CurrentLine = 0;
            view.CurrentCharacter = 0;
        }

        private void HandleHome(ObservableCollection<string> document, SubmissionView view)
        {
            view.CurrentCharacter = 0;
        }

        private void HandleKey(ConsoleKeyInfo key, ObservableCollection<string> document, SubmissionView view)
        {
            if (key.Modifiers == default)
            {
                switch (key.Key)
                {
                    case ConsoleKey.Escape:
                        HandleEscape(document, view);
                        break;
                    case ConsoleKey.Enter:
                        HandleEnter(document, view);
                        break;
                    case ConsoleKey.LeftArrow:
                        HandleLeftArrow(document, view);
                        break;
                    case ConsoleKey.RightArrow:
                        HandleRightArrow(document, view);
                        break;
                    case ConsoleKey.UpArrow:
                        HandleUpArrow(document, view);
                        break;
                    case ConsoleKey.DownArrow:
                        HandleDownArrow(document, view);
                        break;
                    case ConsoleKey.Backspace:
                        HandleBackSpace(document, view);
                        break;
                    case ConsoleKey.Delete:
                        HandleDelete(document, view);
                        break;
                    case ConsoleKey.Home:
                        HandleHome(document, view);
                        break;
                    case ConsoleKey.End:
                        HandleEnd(document, view);
                        break;
                    case ConsoleKey.Tab:
                        HandleTab(document, view);
                        break;
                    case ConsoleKey.PageUp:
                        HandlePageUp(document, view);
                        break;
                    case ConsoleKey.PageDown:
                        HandlePageDown(document, view);
                        break;
                }
            }
            else if (key.Modifiers == ConsoleModifiers.Control)
            {
                switch (key.Key)
                {
                    case ConsoleKey.Enter:
                        HandleControlEnter(document, view);
                        break;
                }
            }

            if (key.KeyChar >= ' ')
            {
                HandleTyping(document, view, key.KeyChar.ToString());
            }
        }

        private void HandleLeftArrow(ObservableCollection<string> document, SubmissionView view)
        {
            if (view.CurrentCharacter > 0)
            {
                view.CurrentCharacter--;
            }
        }

        private void HandlePageDown(ObservableCollection<string> document, SubmissionView view)
        {
            _submissionHistoryIndex++;
            if (_submissionHistoryIndex > _submissionHistory.Count - 1)
            {
                _submissionHistoryIndex = 0;
            }

            UpdateDocumentFromHistory(document, view);
        }

        private void HandlePageUp(ObservableCollection<string> document, SubmissionView view)
        {
            _submissionHistoryIndex--;
            if (_submissionHistoryIndex < 0)
            {
                _submissionHistoryIndex = _submissionHistory.Count - 1;
            }
            UpdateDocumentFromHistory(document, view);
        }

        private void HandleRightArrow(ObservableCollection<string> document, SubmissionView view)
        {
            string line = document[view.CurrentLine];
            if (view.CurrentCharacter <= line.Length - 1)
            {
                view.CurrentCharacter++;
            }
        }

        private void HandleTab(ObservableCollection<string> document, SubmissionView view)
        {
            const int TabWidth = 4;
            int start = view.CurrentCharacter;
            int remainingSpaces = TabWidth - start % TabWidth;
            string line = document[view.CurrentLine];

            document[view.CurrentLine] = line.Insert(start, new string(' ', remainingSpaces));

            view.CurrentCharacter += remainingSpaces;
        }

        private void HandleTyping(ObservableCollection<string> document, SubmissionView view, string text)
        {
            int lineIndex = view.CurrentLine;
            int start = view.CurrentCharacter;

            document[lineIndex] = document[lineIndex].Insert(start, text);

            view.CurrentCharacter += text.Length;
        }

        private void HandleUpArrow(ObservableCollection<string> document, SubmissionView view)
        {
            if (view.CurrentLine > 0)
            {
                view.CurrentLine--;
            }
        }

        private void InitializeMetaCommands()
        {
            // Explicit registration rather than reflection over this type's methods: an AOT build
            // trims reflection metadata, and a table the compiler can see is also easier to reason
            // about than an attribute scan. The [MetaCommand] attributes stay on the handlers as
            // documentation of what each one is.
            (string Name, string Description, Action<string[]> Handler)[] commands = new (string Name, string Description, Action<string[]> Handler)[]
            {
                ("help", "Shows help", _ => EvaluateHelp()),
                ("cls", "Clears the screen", _ => Console.Clear()),
                ("reset", "Clears all previous submissions", _ => ResetSubmissions()),
                ("showTree", "Shows the parse tree", _ => ShowParseTree()),
                ("showProgram", "Shows the bound tree", _ => ShowBoundTree()),
                ("load", "Loads a script file", LoadScriptFile),
                ("ls", "Lists all symbols", ListSymbols),
                ("dump", "Shows bound tree of a given function", DumpFunction),
            };

            foreach (var (name, description, handler) in commands)
            {
                _metaCommands.Add(new MetaCommand(name, description, handler));
            }
        }

        private static void InsertLine(ObservableCollection<string> document, SubmissionView view)
        {
            string remainder = document[view.CurrentLine].Substring(view.CurrentCharacter);
            document[view.CurrentLine] = document[view.CurrentLine].Substring(0, view.CurrentCharacter);

            int lineIndex = view.CurrentLine + 1;
            document.Insert(lineIndex, remainder);
            view.CurrentCharacter = 0;
            view.CurrentLine = lineIndex;
        }

        private void UpdateDocumentFromHistory(ObservableCollection<string> document, SubmissionView view)
        {
            if (_submissionHistory.Count == 0)
            {
                return;
            }

            document.Clear();

            string historyItem = _submissionHistory[_submissionHistoryIndex];

            string[] lines = historyItem.Split(Environment.NewLine);
            foreach (string line in lines)
            {
                document.Add(line);
            }

            view.CurrentLine = document.Count - 1;
            view.CurrentCharacter = document[view.CurrentLine].Length;
        }

        #endregion

        #region Nested Types

        private sealed class SubmissionView
        {

            #region Fields

            private int _currentCharacter;

            private int _currentLine;

            private int _cursorTop;

            private readonly Action<string> _lineRenderer;

            private int _renderedLineCount;

            private readonly ObservableCollection<string> _submissionDocument;

            #endregion

            #region Properties

            public int CurrentCharacter
            {
                get => _currentCharacter;

                set
                {
                    if (_currentCharacter != value)
                    {
                        _currentCharacter = value;
                        UpdateCursorPosition();
                    }
                }
            }

            public int CurrentLine
            {
                get => _currentLine;

                set
                {
                    if (_currentLine != value)
                    {
                        _currentLine = value;
                        _currentCharacter = Math.Min(_submissionDocument[_currentLine].Length, _currentCharacter);

                        UpdateCursorPosition();
                    }
                }
            }

            #endregion

            #region Constructors

            public SubmissionView(Action<string> lineRenderer, ObservableCollection<string> submissionDocument)
            {
                _lineRenderer = lineRenderer;
                _submissionDocument = submissionDocument;
                _submissionDocument.CollectionChanged += SubmissionDocumentChanged;
                _cursorTop = Console.CursorTop;
                Render();
            }

            #endregion

            #region Private Methods

            private void Render()
            {
                Console.CursorVisible = false;

                int lineCount = 0;

                foreach (string line in _submissionDocument)
                {
                    if (_cursorTop + lineCount >= Console.WindowHeight)
                    {
                        Console.SetCursorPosition(0, Console.WindowHeight - 1);
                        Console.WriteLine();

                        if (_cursorTop > 0)
                        {
                            _cursorTop--;
                        }
                    }


                    Console.SetCursorPosition(0, _cursorTop + lineCount);

                    Console.ForegroundColor = ConsoleColor.Green;

                    if (lineCount == 0)
                    {
                        Console.Write(">> ");
                    }
                    else
                    {
                        Console.Write(". ");
                    }

                    Console.ResetColor();
                    _lineRenderer(line);

                    Console.Write(new string(' ', Console.WindowWidth - line.Length - 2));

                    lineCount++;
                }

                int numberOfBlankLines = _renderedLineCount - lineCount;

                if (numberOfBlankLines > 0)
                {
                    string blankLine = new string(' ', Console.WindowWidth);

                    for (int i = 0; i < numberOfBlankLines; i++)
                    {
                        Console.SetCursorPosition(0, _cursorTop + lineCount + i);

                        Console.WriteLine(blankLine);
                    }
                }

                _renderedLineCount = lineCount;

                Console.CursorVisible = true;

                UpdateCursorPosition();
            }

            private void SubmissionDocumentChanged(object? sender, NotifyCollectionChangedEventArgs e)
            {
                Render();
            }

            private void UpdateCursorPosition()
            {
                Console.CursorTop = _cursorTop + _currentLine;
                Console.CursorLeft = 2 + _currentCharacter;
            }

            #endregion

        }

        #endregion

    }
}
