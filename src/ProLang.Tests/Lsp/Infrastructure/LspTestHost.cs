using ProLang.Lsp.Protocol;
using ProLang.Lsp.Workspace;

using LspPosition = ProLang.Lsp.Protocol.Position;
using LspRange = ProLang.Lsp.Protocol.Range;

namespace ProLang.Tests.Lsp.Infrastructure
{
    /// <summary>
    /// Drives the language server's handlers directly, with no process and no pipe.
    /// </summary>
    /// <remarks>
    /// The handlers are written as functions of an <see cref="Analysis"/> and a request, returning a
    /// response, precisely so they can be tested like this. Everything that knows about streams lives
    /// in the server loop, which has its own small test.
    /// </remarks>
    internal sealed class LspTestHost
    {

        #region Fields

        private readonly AnalysisService _analysis;

        private readonly DocumentStore _documents = new();

        private int _version;

        #endregion

        #region Properties

        public Analysis Analysis => _analysis.Analyse(Document);

        /// <summary>The single marked position, as a protocol position.</summary>
        public LspPosition Cursor => PositionAt(Markers.Single());

        public OpenDocument Document { get; private set; } = null!;

        public IReadOnlyList<int> Markers { get; private set; } = [];

        #endregion

        #region Constructors

        public LspTestHost(string? stdRoot = null)
        {
            _analysis = new AnalysisService(_documents, stdRoot);
        }

        #endregion

        #region Public Methods

        /// <summary>Applies an edit the way an editor would, as a ranged change.</summary>
        public void Change(LspRange range, string newText)
        {
            _documents.Change(new DidChangeTextDocumentParams
            {
                TextDocument = new VersionedTextDocumentIdentifier { Uri = Document.Uri, Version = ++_version },
                ContentChanges = [new TextDocumentContentChangeEvent { Range = range, Text = newText }],
            });

            _analysis.InvalidateDependents(Document.Path);
        }

        /// <summary>Opens a document whose text may carry <c>|</c> cursor markers.</summary>
        public OpenDocument Open(string markedText, string fileName = "test.prl")
        {
            string path = Path.Combine(Path.GetTempPath(), "prolang-lsp-tests", fileName);
            (string Text, List<int> Positions) marked = MarkedText.Parse(markedText);

            Markers = marked.Positions;

            OpenDocument document = _documents.Open(new TextDocumentItem
            {
                Uri = DocumentUri.FromPath(path),
                LanguageId = "prolang",
                Version = ++_version,
                Text = marked.Text,
            });

            Document = document;

            return document;
        }

        public LspPosition PositionAt(int offset)
        {
            Text.SourceText text = Analysis.Text;
            int line = text.GetLineIndex(offset);

            return new LspPosition
            {
                Line = line,
                Character = offset - text.Lines[line].Start,
            };
        }

        public string TextOf(LspRange range)
        {
            Text.SourceText text = Analysis.Text;
            int start = text.GetPosition(range.Start.Line, range.Start.Character);
            int end = text.GetPosition(range.End.Line, range.End.Character);

            return text.ToString(ProLang.Text.TextSpan.FromBounds(start, end));
        }

        #endregion

    }

    /// <summary>Splits <c>|</c> markers out of a fixture.</summary>
    internal static class MarkedText
    {

        #region Public Methods

        public static (string Text, List<int> Positions) Parse(string markedText)
        {
            System.Text.StringBuilder builder = new System.Text.StringBuilder(markedText.Length);
            List<int> positions = new List<int>();

            foreach (char c in markedText)
            {
                if (c == '|')
                {
                    positions.Add(builder.Length);
                }
                else
                {
                    builder.Append(c);
                }
            }

            return (builder.ToString(), positions);
        }

        #endregion

    }
}
