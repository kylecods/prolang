using System.Reflection;
using System.Text;

namespace ProLang.Mips.Aot
{
    internal sealed class AssemblyWriter
    {

        #region Fields

        private int nextLabel;
        private readonly Dictionary<string, string> strings = new(StringComparer.Ordinal);
        private readonly List<(string Label, string[] Targets)> tables = new();
        private readonly StringBuilder text = new(".module arch=allegrex\n.section .mdebug.eabi32\n.previous\n.set noreorder\n");

        #endregion

        #region Internal Methods

        internal void Branch(string instruction)
        {
            Emit(instruction);
            Emit("nop");
        }

        internal void Emit(string assembly) => text.AppendLine(assembly);

        internal void EndFunction(string symbol) => Emit($".end {symbol}\n.size {symbol},.-{symbol}");

        internal void Field(FieldInfo field, TypeLayout layout)
        {
            Type type = field.FieldType;
            int size = layout.Size(type);
            string symbol = Abi.Symbol(field);
            // Portable classes use zero/null for nonliteral storage. The driver rejects
            // type initializers so new nonzero fields cannot silently become zero.
            long value = field.IsLiteral ? Convert.ToInt64(field.GetRawConstantValue()) : 0;
            Emit(value == 0 ? ".bss" : ".data");
            Emit($".balign {layout.Alignment(type)}\n.globl {symbol}\n.type {symbol},@object\n.size {symbol},{size}\n{symbol}:");
            if (value == 0)
            {
                Emit($".space {size}");
            }
            else
            {
                Emit(size switch
                {
                    1 => $".byte {value}",
                    2 => $".half {value}",
                    4 => $".word {value}",
                    8 => $".word {unchecked((uint)value)},{unchecked((uint)(value >> 32))}",
                    _ => throw new NotSupportedException($"literal field {field}")
                });
            }
        }

        internal void Function(string symbol)
        {
            Emit($".section .text.{symbol},\"ax\",@progbits\n.p2align 2");
            Emit($".globl {symbol}\n.type {symbol},@function\n.ent {symbol}\n{symbol}:");
        }

        internal string JumpTable(string[] targets)
        {
            string label = Label();
            tables.Add((label, targets));

            return label;
        }

        internal string Label() => $".LA{nextLabel++}";

        internal string String(string value)
        {
            if (value.Any(c => c == '\0' || c > 127))
            {
                throw new NotSupportedException("non-ASCII or embedded NUL string");
            }

            if (!strings.TryGetValue(value, out string? label))
            {
                strings.Add(value, label = Label());
            }

            return label;
        }

        internal List<ProfileBlock> Write(string path, bool profile)
        {
            Emit(".section .rodata,\"a\",@progbits");
            foreach ((string label, string[] targets) in tables)
            {
                Emit($".p2align 2\n{label}:");
                foreach (string target in targets)
                {
                    Emit($".word {target}");
                }
            }

            foreach ((string value, string label) in strings)
            {
                Emit($"{label}:\n.byte {string.Join(",", Encoding.ASCII.GetBytes(value).Append((byte)0))}");
            }

            if (profile)
            {
                (string assembly, List<ProfileBlock> blocks) = NativeProfile.Instrument(text.ToString());
                File.WriteAllText(path, assembly);

                return blocks;
            }

            File.WriteAllText(path, text.ToString());

            return [];
        }

        #endregion

    }
}

