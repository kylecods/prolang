using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ProLang.Lsp.Protocol
{
    /// <summary>
    /// The Language Server Protocol types this server exchanges.
    /// </summary>
    /// <remarks>
    /// Only the ones actually sent or received. Transcribing the whole specification would be a large
    /// amount of code that nothing constructs, and every field present here is one the server fills in
    /// or reads.
    /// </remarks>
    internal sealed class Position
    {

        #region Properties

        public int Character { get; set; }

        public int Line { get; set; }

        #endregion

    }

    internal sealed class Range
    {

        #region Properties

        public Position End { get; set; } = new();

        public Position Start { get; set; } = new();

        #endregion

    }

    internal sealed class Location
    {

        #region Properties

        public Range Range { get; set; } = new();

        public string Uri { get; set; } = string.Empty;

        #endregion

    }

    internal sealed class TextDocumentIdentifier
    {

        #region Properties

        public string Uri { get; set; } = string.Empty;

        #endregion

    }

    internal sealed class TextDocumentItem
    {

        #region Properties

        public string LanguageId { get; set; } = string.Empty;

        public string Text { get; set; } = string.Empty;

        public string Uri { get; set; } = string.Empty;

        public int Version { get; set; }

        #endregion

    }

    internal sealed class VersionedTextDocumentIdentifier
    {

        #region Properties

        public string Uri { get; set; } = string.Empty;

        public int Version { get; set; }

        #endregion

    }

    internal sealed class TextDocumentContentChangeEvent
    {

        #region Properties

        /// <summary>Null for a whole-document replacement.</summary>
        public Range? Range { get; set; }

        public string Text { get; set; } = string.Empty;

        #endregion

    }

    internal sealed class DidOpenTextDocumentParams
    {

        #region Properties

        public TextDocumentItem TextDocument { get; set; } = new();

        #endregion

    }

    internal sealed class DidChangeTextDocumentParams
    {

        #region Properties

        public List<TextDocumentContentChangeEvent> ContentChanges { get; set; } = new();

        public VersionedTextDocumentIdentifier TextDocument { get; set; } = new();

        #endregion

    }

    internal sealed class DidCloseTextDocumentParams
    {

        #region Properties

        public TextDocumentIdentifier TextDocument { get; set; } = new();

        #endregion

    }

    internal sealed class DidSaveTextDocumentParams
    {

        #region Properties

        public TextDocumentIdentifier TextDocument { get; set; } = new();

        #endregion

    }

    internal class TextDocumentPositionParams
    {

        #region Properties

        public Position Position { get; set; } = new();

        public TextDocumentIdentifier TextDocument { get; set; } = new();

        #endregion

    }

    internal sealed class ReferenceParams : TextDocumentPositionParams
    {

        #region Properties

        public ReferenceContext Context { get; set; } = new();

        #endregion

    }

    internal sealed class ReferenceContext
    {

        #region Properties

        public bool IncludeDeclaration { get; set; } = true;

        #endregion

    }

    internal sealed class RenameParams : TextDocumentPositionParams
    {

        #region Properties

        public string NewName { get; set; } = string.Empty;

        #endregion

    }

    internal sealed class CompletionParams : TextDocumentPositionParams
    {

        #region Properties

        public CompletionContext? Context { get; set; }

        #endregion

    }

    internal sealed class CompletionContext
    {

        #region Properties

        public string? TriggerCharacter { get; set; }

        public int TriggerKind { get; set; }

        #endregion

    }

    internal sealed class DocumentSymbolParams
    {

        #region Properties

        public TextDocumentIdentifier TextDocument { get; set; } = new();

        #endregion

    }

    internal sealed class DocumentFormattingParams
    {

        #region Properties

        public FormattingOptions Options { get; set; } = new();

        public TextDocumentIdentifier TextDocument { get; set; } = new();

        #endregion

    }

    internal sealed class FormattingOptions
    {

        #region Properties

        public bool InsertSpaces { get; set; } = true;

        public int TabSize { get; set; } = 4;

        #endregion

    }

    internal sealed class WorkspaceSymbolParams
    {

        #region Properties

        public string Query { get; set; } = string.Empty;

        #endregion

    }

    internal sealed class SemanticTokensParams
    {

        #region Properties

        public TextDocumentIdentifier TextDocument { get; set; } = new();

        #endregion

    }

    internal sealed class SemanticTokens
    {

        #region Properties

        public List<int> Data { get; set; } = new();

        #endregion

    }

    internal sealed class FoldingRangeParams
    {

        #region Properties

        public TextDocumentIdentifier TextDocument { get; set; } = new();

        #endregion

    }

    internal sealed class FoldingRange
    {

        #region Properties

        public int EndLine { get; set; }

        public string? Kind { get; set; }

        public int StartLine { get; set; }

        #endregion

    }

    internal sealed class InlayHintParams
    {

        #region Properties

        public Range Range { get; set; } = new();

        public TextDocumentIdentifier TextDocument { get; set; } = new();

        #endregion

    }

    internal sealed class InlayHint
    {

        #region Properties

        /// <summary>1 is a type hint, 2 a parameter hint.</summary>
        public int Kind { get; set; }

        public string Label { get; set; } = string.Empty;

        public bool PaddingLeft { get; set; }

        public bool PaddingRight { get; set; }

        public Position Position { get; set; } = new();

        #endregion

    }

    internal sealed class TextEdit
    {

        #region Properties

        public string NewText { get; set; } = string.Empty;

        public Range Range { get; set; } = new();

        #endregion

    }

    internal sealed class WorkspaceEdit
    {

        #region Properties

        public Dictionary<string, List<TextEdit>> Changes { get; set; } = new();

        #endregion

    }

    internal sealed class MarkupContent
    {

        #region Properties

        public string Kind { get; set; } = "markdown";

        public string Value { get; set; } = string.Empty;

        #endregion

    }

    internal sealed class Hover
    {

        #region Properties

        public MarkupContent Contents { get; set; } = new();

        public Range? Range { get; set; }

        #endregion

    }

    internal sealed class CompletionItem
    {

        #region Properties

        public List<TextEdit>? AdditionalTextEdits { get; set; }

        public string? Detail { get; set; }

        public MarkupContent? Documentation { get; set; }

        public string? FilterText { get; set; }

        public string? InsertText { get; set; }

        public int Kind { get; set; }

        public string Label { get; set; } = string.Empty;

        public string? SortText { get; set; }

        #endregion

    }

    /// <summary>The subset of <c>CompletionItemKind</c> this server produces.</summary>
    internal static class CompletionItemKind
    {

        #region Fields

        public const int Enum = 13;

        public const int EnumMember = 20;

        public const int Field = 5;

        public const int File = 17;

        public const int Function = 3;

        public const int Keyword = 14;

        public const int Method = 2;

        public const int Module = 9;

        public const int Property = 10;

        public const int Struct = 22;

        public const int TypeParameter = 25;

        public const int Variable = 6;

        #endregion

    }

    internal static class SymbolKinds
    {

        #region Fields

        public const int Constant = 14;

        public const int Enum = 10;

        public const int EnumMember = 22;

        public const int Field = 8;

        public const int File = 1;

        public const int Function = 12;

        public const int Method = 6;

        public const int Module = 2;

        public const int Struct = 23;

        public const int Variable = 13;

        #endregion

    }

    internal sealed class DocumentSymbol
    {

        #region Properties

        public List<DocumentSymbol>? Children { get; set; }

        public string? Detail { get; set; }

        public int Kind { get; set; }

        public string Name { get; set; } = string.Empty;

        public Range Range { get; set; } = new();

        public Range SelectionRange { get; set; } = new();

        #endregion

    }

    internal sealed class SymbolInformation
    {

        #region Properties

        public string? ContainerName { get; set; }

        public int Kind { get; set; }

        public Location Location { get; set; } = new();

        public string Name { get; set; } = string.Empty;

        #endregion

    }

    internal sealed class SignatureHelp
    {

        #region Properties

        public int ActiveParameter { get; set; }

        public int ActiveSignature { get; set; }

        public List<SignatureInformation> Signatures { get; set; } = new();

        #endregion

    }

    internal sealed class SignatureInformation
    {

        #region Properties

        public MarkupContent? Documentation { get; set; }

        public string Label { get; set; } = string.Empty;

        public List<ParameterInformation> Parameters { get; set; } = new();

        #endregion

    }

    internal sealed class ParameterInformation
    {

        #region Properties

        public MarkupContent? Documentation { get; set; }

        public string Label { get; set; } = string.Empty;

        #endregion

    }

    internal sealed class Diagnostic
    {

        #region Properties

        public string Message { get; set; } = string.Empty;

        public Range Range { get; set; } = new();

        /// <summary>1 error, 2 warning, 3 information, 4 hint.</summary>
        public int Severity { get; set; } = 1;

        public string Source { get; set; } = "prolang";

        #endregion

    }

    internal sealed class PublishDiagnosticsParams
    {

        #region Properties

        public List<Diagnostic> Diagnostics { get; set; } = new();

        public string Uri { get; set; } = string.Empty;

        public int? Version { get; set; }

        #endregion

    }

    internal sealed class LogMessageParams
    {

        #region Properties

        public string Message { get; set; } = string.Empty;

        /// <summary>1 error, 2 warning, 3 info, 4 log.</summary>
        public int Type { get; set; } = 3;

        #endregion

    }

    internal sealed class DocumentLink
    {

        #region Properties

        public Range Range { get; set; } = new();

        public string? Target { get; set; }

        public string? Tooltip { get; set; }

        #endregion

    }

    internal sealed class DocumentLinkParams
    {

        #region Properties

        public TextDocumentIdentifier TextDocument { get; set; } = new();

        #endregion

    }

    internal sealed class DocumentHighlight
    {

        #region Properties

        /// <summary>1 text, 2 read, 3 write.</summary>
        public int Kind { get; set; } = 1;

        public Range Range { get; set; } = new();

        #endregion

    }

    internal sealed class InitializeParams
    {

        #region Properties

        public JsonNode? Capabilities { get; set; }

        public string? RootUri { get; set; }

        public List<WorkspaceFolder>? WorkspaceFolders { get; set; }

        #endregion

    }

    internal sealed class WorkspaceFolder
    {

        #region Properties

        public string Name { get; set; } = string.Empty;

        public string Uri { get; set; } = string.Empty;

        #endregion

    }
}
