using System.CodeDom.Compiler;

using ProLang.Intermediate;
using ProLang.Symbols;
using ProLang.Text;

namespace ProLang.Compiler
{
    internal static class Disassembler
    {

        #region Public Methods

        public static void Disassemble(BoundProgram program, TextWriter output)
        {
            IndentedTextWriter writer = output is IndentedTextWriter iw ? iw : new IndentedTextWriter(output);

            writer.WriteLine("=== ProLang IR Disassembly ===");
            writer.WriteLine();

            // Collect all structs and functions walking the Previous chain
            List<StructSymbol> allStructs = new List<StructSymbol>();
            List<(FunctionSymbol Symbol, BoundBlockStatement Body)> allFunctions = new List<(FunctionSymbol Symbol, BoundBlockStatement Body)>();
            HashSet<string> seenStructs = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> seenFunctions = new HashSet<string>(StringComparer.Ordinal);

            BoundProgram? current = program;
            while (current is not null)
            {
                foreach (StructSymbol s in current.StructTypes)
                {
                    if (seenStructs.Add(s.Name))
                    {
                        allStructs.Add(s);
                    }
                }

                foreach (var (fn, body) in current.Functions)
                {
                    if (seenFunctions.Add(fn.Name))
                    {
                        allFunctions.Add((fn, body));
                    }
                }

                current = current.Previous;
            }

            allStructs.Reverse();
            allFunctions.Reverse();

            // Structs
            if (allStructs.Count > 0)
            {
                writer.WriteKeyword("// Structs");
                writer.WriteLine();
                foreach (StructSymbol s in allStructs)
                {
                    WriteStruct(s, writer);
                }

                writer.WriteLine();
            }

            // Functions
            if (allFunctions.Count > 0)
            {
                writer.WriteKeyword("// Functions");
                writer.WriteLine();
                foreach (var (fn, body) in allFunctions)
                {
                    WriteFunction(fn, body, program.MainFunction, writer);
                    writer.WriteLine();
                }
            }
        }

        #endregion

        #region Private Methods

        private static void WriteFunction(FunctionSymbol fn, BoundBlockStatement body, FunctionSymbol? mainFn, IndentedTextWriter writer)
        {
            bool isMain = mainFn is not null && fn.Name == mainFn.Name;
            if (isMain)
            {
                writer.WriteKeyword("// [entry point]");
                writer.WriteLine();
            }

            // signature
            writer.WriteKeyword("func ");
            writer.WriteIdentifier(fn.Name);
            writer.WritePunctuation("(");

            for (int i = 0; i < fn.Parameters.Length; i++)
            {
                if (i > 0)
                {
                    writer.WritePunctuation(", ");
                }

                ParameterSymbol p = fn.Parameters[i];
                writer.WriteIdentifier(p.Name);
                writer.WritePunctuation(": ");
                writer.WriteIdentifier(p.Type.ToString());
            }

            writer.WritePunctuation(")");

            if (fn.Type != TypeSymbol.Void)
            {
                writer.WritePunctuation(" : ");
                writer.WriteIdentifier(fn.Type.ToString());
            }

            writer.WriteLine();

            body.WriteTo(writer);
        }

        private static void WriteStruct(StructSymbol s, IndentedTextWriter writer)
        {
            writer.WriteKeyword(s.IsReferenceType ? "class " : "struct ");
            writer.WriteIdentifier(s.Name);

            if (s.TypeParameters.Length > 0)
            {
                writer.WritePunctuation("<");
                for (int i = 0; i < s.TypeParameters.Length; i++)
                {
                    if (i > 0)
                    {
                        writer.WritePunctuation(", ");
                    }

                    writer.WriteIdentifier(s.TypeParameters[i].Name);
                }
                writer.WritePunctuation(">");
            }

            writer.WriteLine(" {");
            writer.Indent++;

            foreach (StructField field in s.Fields)
            {
                writer.WriteIdentifier(field.Name);
                writer.WritePunctuation(": ");
                writer.WriteIdentifier(field.Type.ToString());
                writer.WriteLine();
            }

            writer.Indent--;
            writer.WriteLine("}");
        }

        #endregion

    }
}
