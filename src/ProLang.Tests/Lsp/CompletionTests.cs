using ProLang.Lsp.Handlers;
using ProLang.Tests.Lsp.Infrastructure;

namespace ProLang.Tests.Lsp
{
    /// <summary>
    /// Completion, which the old server had in name only: it returned every keyword, every built-in
    /// and every symbol in the file at every position, including inside strings and comments, and
    /// handled none of the trigger characters it declared.
    /// </summary>
    public class CompletionTests
    {

        #region Public Methods

        [Fact]
        public void AfterADot_OffersArrayLengthAndNothingElse()
        {
            List<string> labels = Complete("""
            func main() {
                let a: array<int> = array_new(4)
                let n: int = a.|
            }
            """);

            Assert.Equal(["length"], labels);
        }

        [Fact]
        public void AfterADot_OffersEnumMembers()
        {
            List<string> labels = Complete("""
            enum Colour { Red, Green = 5 }

            func main() {
                let c: Colour = Colour.|
            }
            """);

            Assert.Equal(["Red", "Green"], labels);
        }

        [Fact]
        public void AfterADot_OffersOnlyTheStructsFields()
        {
            List<string> labels = Complete("""
            struct Point { x: int; y: int }

            func main() {
                let p: Point = Point { x: 1, y: 2 }
                let v: int = p.|
            }
            """);

            Assert.Equal(["x", "y"], labels);
        }

        [Fact]
        public void AfterADot_OffersStringMethods()
        {
            List<string> labels = Complete("""
            func main() {
                let s: string = "hello"
                let n: int = s.|
            }
            """);

            Assert.Equal(["length", "charAt", "charCode", "substring", "indexOf"], labels);
        }

        /// <summary>
        /// The receiver is not always a plain name, which is why expression types are recorded.
        /// </summary>
        [Fact]
        public void AfterADot_TypesACallResult()
        {
            List<string> labels = Complete("""
            struct Point { x: int; y: int }

            func origin() : Point { return Point { x: 0, y: 0 } }

            func main() {
                let v: int = origin().|
            }
            """);

            Assert.Equal(["x", "y"], labels);
        }

        [Fact]
        public void AnImportedBuiltIn_IsOfferedWithoutAnEdit()
        {
            LspTestHost host = new LspTestHost();
            host.Open("""
            import "io"

            func main() {
                |
            }
            """);

            ProLang.Lsp.Protocol.CompletionItem print = CompletionHandler.Complete(host.Analysis, host.Cursor)
                .First(i => i.Label == "print");

            Assert.Null(print.AdditionalTextEdits);
        }

        /// <summary>
        /// A builtin of a module this file has not imported comes with the import that would fix it.
        /// </summary>
        [Fact]
        public void AnUnimportedBuiltIn_IsOfferedWithTheImportItNeeds()
        {
            LspTestHost host = new LspTestHost();
            host.Open("""
            func main() {
                |
            }
            """);

            ProLang.Lsp.Protocol.CompletionItem print = CompletionHandler.Complete(host.Analysis, host.Cursor)
                .First(i => i.Label == "print");

            Assert.Contains("requires import \"io\"", print.Detail);

            ProLang.Lsp.Protocol.TextEdit edit = Assert.Single(print.AdditionalTextEdits!);
            Assert.Equal("import \"io\"\n", edit.NewText);
        }

        [Fact]
        public void InAComment_OffersNothing()
        {
            Assert.Empty(Complete("""
            func main() {
                // a note about | things
            }
            """));
        }

        [Fact]
        public void InAString_OffersNothing()
        {
            Assert.Empty(Complete("""
            import "io"

            func main() {
                print("hello | there")
            }
            """));
        }

        /// <summary>
        /// The gap the old list had: <c>uint32</c> was a type symbol the binder could not resolve.
        /// </summary>
        [Fact]
        public void InATypeClause_OffersEveryIntegerWidth()
        {
            List<string> labels = Complete("""
            func main() {
                let x: |
            }
            """);

            foreach (string name in new[] { "int", "int8", "int16", "int64", "uint8", "uint16", "uint32", "uint64" })
            {
                Assert.Contains(name, labels);
            }
        }

        [Fact]
        public void InATypeClause_OffersTypesAndNotVariables()
        {
            List<string> labels = Complete("""
            struct Point { x: int; y: int }

            func main() {
                let count: int = 1
                let p: |
            }
            """);

            Assert.Contains("int", labels);
            Assert.Contains("Point", labels);
            Assert.DoesNotContain("count", labels);
            Assert.DoesNotContain("let", labels);
        }

        [Fact]
        public void InAnExpression_OffersLocalsFunctionsAndKeywords()
        {
            List<string> labels = Complete("""
            func helper() : int { return 1 }

            func main() {
                let total: int = 0
                |
            }
            """);

            Assert.Contains("total", labels);
            Assert.Contains("helper", labels);
            Assert.Contains("while", labels);
            Assert.Contains("struct", labels);
            Assert.Contains("enum", labels);
            Assert.Contains("as", labels);
            Assert.Contains("null", labels);
        }

        [Fact]
        public void InAnImport_DescribesEachModule()
        {
            LspTestHost host = new LspTestHost();
            host.Open("""
            import "|"

            func main() { }
            """);

            List<ProLang.Lsp.Protocol.CompletionItem> items = CompletionHandler.Complete(host.Analysis, host.Cursor);

            ProLang.Lsp.Protocol.CompletionItem io = items.Single(i => i.Label == "io");
            Assert.Contains("Printing", io.Documentation?.Value);

            ProLang.Lsp.Protocol.CompletionItem shape = items.Single(i => i.Label == "ui/shape");
            Assert.False(string.IsNullOrWhiteSpace(shape.Documentation?.Value));
        }

        /// <summary>
        /// The standard library, discoverable at the moment someone is choosing what to import.
        /// </summary>
        [Fact]
        public void InAnImport_OffersBuiltInModulesAndTheStandardLibrary()
        {
            List<string> labels = Complete("""
            import "|"

            func main() { }
            """);

            Assert.Contains("io", labels);
            Assert.Contains("math", labels);
            Assert.Contains("util", labels);
            Assert.Contains("ui/shape", labels);
            Assert.Contains("dotnet:", labels);
        }

        /// <summary>Named arguments, since ProLang has them and they are hard to remember.</summary>
        [Fact]
        public void InsideACall_OffersTheParameterNames()
        {
            List<string> labels = Complete("""
            func box(label: string, width: int = 10, pad: int = 0) : string { return label }

            func main() {
                let s: string = box("a", |)
            }
            """);

            Assert.Contains("width:", labels);
            Assert.Contains("pad:", labels);
        }

        #endregion

        #region Private Methods

        private static List<string> Complete(string markedText)
        {
            LspTestHost host = new LspTestHost();
            host.Open(markedText);

            return CompletionHandler.Complete(host.Analysis, host.Cursor)
                .Select(i => i.Label)
                .ToList();
        }

        #endregion

    }
}
