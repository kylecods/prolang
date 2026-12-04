namespace ProLang.Lsp.Protocol
{
    /// <summary>The <c>initialize</c> result, per the LSP specification.</summary>
    internal sealed class InitializeResult
    {

        #region Properties

        public ServerCapabilities Capabilities { get; set; } = new();

        public ServerInfo? ServerInfo { get; set; }

        #endregion

    }

    /// <summary>The capabilities a server advertises during <c>initialize</c>.</summary>
    internal sealed class ServerCapabilities
    {

        #region Properties

        public CompletionOptions? CompletionProvider { get; set; }

        public bool? DefinitionProvider { get; set; }

        public bool? DocumentFormattingProvider { get; set; }

        public bool? DocumentHighlightProvider { get; set; }

        public DocumentLinkOptions? DocumentLinkProvider { get; set; }

        public bool? DocumentSymbolProvider { get; set; }

        public bool? FoldingRangeProvider { get; set; }

        public bool? HoverProvider { get; set; }

        public bool? InlayHintProvider { get; set; }

        public bool? ReferencesProvider { get; set; }

        public RenameOptions? RenameProvider { get; set; }

        public SemanticTokensOptions? SemanticTokensProvider { get; set; }

        public SignatureHelpOptions? SignatureHelpProvider { get; set; }

        public TextDocumentSyncOptions? TextDocumentSync { get; set; }

        public bool? WorkspaceSymbolProvider { get; set; }

        #endregion

    }

    internal sealed class TextDocumentSyncOptions
    {

        #region Properties

        public int Change { get; set; }

        public bool OpenClose { get; set; }

        public bool Save { get; set; }

        #endregion

    }

    internal sealed class CompletionOptions
    {

        #region Properties

        public bool ResolveProvider { get; set; }

        public string[]? TriggerCharacters { get; set; }

        #endregion

    }

    internal sealed class SignatureHelpOptions
    {

        #region Properties

        public string[]? TriggerCharacters { get; set; }

        #endregion

    }

    internal sealed class DocumentLinkOptions
    {

        #region Properties

        public bool ResolveProvider { get; set; }

        #endregion

    }

    internal sealed class RenameOptions
    {

        #region Properties

        public bool PrepareProvider { get; set; }

        #endregion

    }

    internal sealed class SemanticTokensOptions
    {

        #region Properties

        public bool Full { get; set; }

        public SemanticTokensLegend Legend { get; set; } = new();

        #endregion

    }

    internal sealed class SemanticTokensLegend
    {

        #region Properties

        public string[] TokenModifiers { get; set; } = [];

        public string[] TokenTypes { get; set; } = [];

        #endregion

    }

    internal sealed class ServerInfo
    {

        #region Properties

        public string Name { get; set; } = string.Empty;

        public string Version { get; set; } = string.Empty;

        #endregion

    }
}
