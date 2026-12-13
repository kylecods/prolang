using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ProLang.Compiler
{
    internal static class MsilDisassembler
    {

        #region Public Methods

        public static void Disassemble(string dllPath, TextWriter output)
        {
            AssemblyDefinition assembly;
            try
            {
                assembly = AssemblyDefinition.ReadAssembly(dllPath, new ReaderParameters { ReadSymbols = false });
            }
            catch (Exception ex)
            {
                output.WriteLine($"error: could not read assembly '{dllPath}': {ex.Message}");
                return;
            }

            // Cecil keeps the file open for the lifetime of the AssemblyDefinition. The CLI exits
            // immediately so it never noticed, but any caller that goes on to delete or rewrite the
            // assembly — the snapshot tests, for one — is blocked until the handle is released.
            using (assembly)
            {
                WriteListing(assembly, dllPath, output);
            }
        }

        #endregion

        #region Private Methods

        private static string FormatOperand(Instruction instr)
        {
            if (instr.Operand is null)
            {
                return string.Empty;
            }

            return instr.Operand switch
            {
                string s => $"\"{s}\"",
                int i => i.ToString(),
                long l => l.ToString(),
                float f => f.ToString("G"),
                double d => d.ToString("G"),
                MethodReference mr => $"{MapTypeName(mr.ReturnType.FullName)} {mr.DeclaringType.Name}::{mr.Name}({string.Join(", ", mr.Parameters.Select(p => MapTypeName(p.ParameterType.FullName)))})",
                FieldReference fr => $"{MapTypeName(fr.FieldType.FullName)} {fr.DeclaringType.Name}::{fr.Name}",
                TypeReference tr => MapTypeName(tr.FullName),
                Instruction target => $"IL_{target.Offset:X4}",
                VariableDefinition v => $"V_{v.Index}",
                ParameterDefinition p => p.Name,
                _ => instr.Operand.ToString() ?? string.Empty
            };
        }

        private static string MapTypeName(string fullName)
        {
            // Strip generic arity suffixes like `1, `2 before matching
            string bare = fullName;
            int tickIdx = bare.IndexOf('`');
            if (tickIdx >= 0)
            {
                bare = bare[..tickIdx];
            }

            return bare switch
            {
                "System.Int32" => "int",
                "System.Boolean" => "bool",
                "System.String" => "string",
                "System.Object" => "any",
                "System.Void" => "void",
                "System.Collections.Generic.List" => "array",
                "System.Collections.Generic.Dictionary" => "map",
                "System.Text.StringBuilder" => "StringBuilder",
                _ => ShortenSystemName(fullName)
            };
        }

        private static string ShortenSystemName(string fullName)
        {
            // Keep generic annotations readable: List`1<System.Int32> → array<int>
            if (fullName.StartsWith("System.Collections.Generic.List`1<", StringComparison.Ordinal))
            {
                string inner = fullName["System.Collections.Generic.List`1<".Length..^1];
                return $"array<{MapTypeName(inner)}>";
            }
            if (fullName.StartsWith("System.Collections.Generic.Dictionary`2<", StringComparison.Ordinal))
            {
                string inner = fullName["System.Collections.Generic.Dictionary`2<".Length..^1];
                int comma = inner.IndexOf(',');
                if (comma >= 0)
                {
                    string k = MapTypeName(inner[..comma].Trim());
                    string v = MapTypeName(inner[(comma + 1)..].Trim());
                    return $"map<{k}, {v}>";
                }
            }
            // Strip System. prefix for brevity
            if (fullName.StartsWith("System.", StringComparison.Ordinal))
            {
                return fullName["System.".Length..];
            }

            return fullName;
        }

        private static void WriteListing(AssemblyDefinition assembly, string dllPath, TextWriter output)
        {
            output.WriteLine($"=== ProLang MSIL Disassembly: {Path.GetFileName(dllPath)} ===");
            output.WriteLine($"Module : {assembly.Name.Name}  v{assembly.Name.Version}");
            output.WriteLine();

            foreach (ModuleDefinition module in assembly.Modules)
            {
                List<TypeDefinition> structs = module.Types
                    .Where(t => t.IsValueType && t.Name != "<Module>")
                    .OrderBy(t => t.Name)
                    .ToList();

                TypeDefinition? programType = module.Types.FirstOrDefault(t => t.Name == "Program");

                // Emitted reference types. Listed separately and by more than their fields: whether one
                // is a class at all lives in its base type, and it is unusable without a constructor, so
                // a listing that showed neither would let both regress without a snapshot moving.
                List<TypeDefinition> classes = module.Types
                    .Where(t => !t.IsValueType && t.Name != "<Module>" && t != programType && !t.IsInterface)
                    .Where(t => t.BaseType is not null && t.BaseType.FullName == "System.Object")
                    .OrderBy(t => t.Name)
                    .ToList();

                if (structs.Count > 0)
                {
                    output.WriteLine("// ── Value types (structs) ─────────────────────────────");
                    foreach (TypeDefinition s in structs)
                    {
                        WriteValueType(s, output);
                    }

                    output.WriteLine();
                }

                if (classes.Count > 0)
                {
                    output.WriteLine("// ── Reference types (classes) ─────────────────────────");
                    foreach (TypeDefinition c in classes)
                    {
                        WriteReferenceType(c, output);
                    }

                    output.WriteLine();
                }

                if (programType is not null)
                {
                    // Every method on Program is now user code. Output buffering used to be
                    // synthesised in here as __InitializeOutput/__AppendToOutput/__FlushOutput and
                    // had to be filtered out; it lives in ProLang.Runtime.Output now.
                    List<MethodDefinition> userMethods = programType.Methods
                        .OrderBy(m => m.Name)
                        .ToList();

                    if (userMethods.Count > 0)
                    {
                        output.WriteLine("// ── Methods ───────────────────────────────────────────");
                        foreach (MethodDefinition method in userMethods)
                        {
                            WriteMethod(method, assembly, output);
                        }
                    }
                }
            }
        }

        private static void WriteMethod(MethodDefinition method, AssemblyDefinition assembly, TextWriter output)
        {
            bool isEntry = assembly.EntryPoint is not null &&
                           method.FullName == assembly.EntryPoint.FullName;

            string returnType = MapTypeName(method.ReturnType.FullName);
            string parameters = string.Join(", ", method.Parameters.Select(p =>
                $"{MapTypeName(p.ParameterType.FullName)} {p.Name}"));

            output.Write(isEntry ? "[entry] " : "        ");
            output.WriteLine($"{returnType} {method.DeclaringType.Name}::{method.Name}({parameters})");

            if (!method.HasBody)
            {
                output.WriteLine("    (no body)");
                output.WriteLine();
                return;
            }

            MethodBody body = method.Body;

            // Local variable table
            if (body.Variables.Count > 0)
            {
                output.WriteLine("  Locals:");
                foreach (VariableDefinition v in body.Variables)
                {
                    output.WriteLine($"    [{v.Index}] {MapTypeName(v.VariableType.FullName),-14} V_{v.Index}");
                }
            }

            // Instructions
            output.WriteLine("  Body:");
            foreach (Instruction instr in body.Instructions)
            {
                string operand = FormatOperand(instr);
                output.WriteLine($"    IL_{instr.Offset:X4}  {instr.OpCode.Name,-16} {operand}");
            }

            output.WriteLine();
        }

        private static void WriteReferenceType(TypeDefinition type, TextWriter output)
        {
            string modifiers = type.IsSealed ? "sealed " : string.Empty;
            // The base type is spelled out rather than mapped: MapTypeName renders System.Object as
            // ProLang's `any`, which is right in a signature and misleading in a class header.
            output.WriteLine($"{modifiers}class {type.Name} extends {type.BaseType.FullName}");

            foreach (FieldDefinition field in type.Fields)
            {
                output.WriteLine($"    Field: {MapTypeName(field.FieldType.FullName),-12} {field.Name}");
            }

            foreach (MethodDefinition method in type.Methods)
            {
                string parameters = string.Join(", ", method.Parameters.Select(p => MapTypeName(p.ParameterType.FullName)));
                output.WriteLine($"    Method: {method.Name}({parameters})");
            }

            output.WriteLine();
        }

        private static void WriteValueType(TypeDefinition type, TextWriter output)
        {
            output.WriteLine($"valuetype {type.Name}");
            foreach (FieldDefinition field in type.Fields)
            {
                output.WriteLine($"    Field: {MapTypeName(field.FieldType.FullName),-12} {field.Name}");
            }
            output.WriteLine();
        }

        #endregion

    }
}
