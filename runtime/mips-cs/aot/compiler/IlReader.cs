using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace ProLang.Mips.Aot
{
    internal sealed record Instruction(int Offset, string Op, long Value, object? Operand)
    {

        #region Properties

        public int Index => checked((int)Value);

        #endregion

        #region Public Methods

        public T Get<T>() where T : class => (T)Operand!;

        #endregion

    }

    internal sealed record IlMethod(MethodInfo Method, Instruction[] Code, Type[] Arguments,
        Type[] Locals, bool InitLocals, int MaxStack);

    internal sealed class IlReader : IDisposable
    {

        #region Fields

        private static readonly Dictionary<ushort, OpCode> Opcodes = typeof(OpCodes).GetFields()
            .Where(field => field.FieldType == typeof(OpCode))
            .Select(field => (OpCode)field.GetValue(null)!)
            .ToDictionary(op => unchecked((ushort)op.Value));

        private readonly PEReader pe;

        #endregion

        #region Properties

        internal Assembly Assembly { get; }

        #endregion

        #region Constructors

        internal IlReader(string path)
        {
            path = Path.GetFullPath(path);
            Assembly = Assembly.LoadFrom(path);
            pe = new PEReader(File.OpenRead(path));
        }

        #endregion

        #region Public Methods

        public void Dispose() => pe.Dispose();

        #endregion

        #region Internal Methods

        internal IlMethod Read(MethodInfo method)
        {
            MethodDefinitionHandle handle = MetadataTokens.MethodDefinitionHandle(method.MetadataToken & 0xffffff);
            MethodDefinition def = pe.GetMetadataReader().GetMethodDefinition(handle);
            MethodBodyBlock body = pe.GetMethodBody(def.RelativeVirtualAddress);
            if (!body.ExceptionRegions.IsEmpty)
            {
                throw new NotSupportedException("exception regions");
            }

            BlobReader reader = body.GetILReader();
            List<Instruction> result = new List<Instruction>();
            Module module = Assembly.ManifestModule;
            while (reader.RemainingBytes > 0)
            {
                int offset = reader.Offset;
                ushort code = reader.ReadByte();
                if (code == 0xfe)
                {
                    code = (ushort)(0xfe00 | reader.ReadByte());
                }

                OpCode opcode = Opcodes[code];
                string name = opcode.Name!;
                long value = 0;
                object? operand = null;
                switch (opcode.OperandType)
                {
                    case OperandType.InlineNone:
                        break;
                    case OperandType.ShortInlineI:
                        value = reader.ReadSByte();
                        break;
                    case OperandType.InlineI:
                        value = reader.ReadInt32();
                        break;
                    case OperandType.InlineI8:
                        value = reader.ReadInt64();
                        break;
                    case OperandType.ShortInlineVar:
                        value = reader.ReadByte();
                        break;
                    case OperandType.InlineVar:
                        value = reader.ReadUInt16();
                        break;
                    case OperandType.ShortInlineBrTarget:
                        value = reader.ReadSByte();
                        value += reader.Offset;
                        break;
                    case OperandType.InlineBrTarget:
                        value = reader.ReadInt32();
                        value += reader.Offset;
                        break;
                    case OperandType.InlineSwitch:
                        int count = reader.ReadInt32();
                        int end = checked(reader.Offset + count * 4);
                        int[] targets = new int[count];
                        for (int i = 0; i < count; i++)
                        {
                            targets[i] = checked(end + reader.ReadInt32());
                        }

                        operand = targets;
                        break;
                    case OperandType.InlineField:
                        operand = module.ResolveField(reader.ReadInt32());
                        break;
                    case OperandType.InlineMethod:
                        operand = module.ResolveMethod(reader.ReadInt32());
                        break;
                    case OperandType.InlineType:
                        operand = module.ResolveType(reader.ReadInt32());
                        break;
                    case OperandType.InlineString:
                        operand = module.ResolveString(reader.ReadInt32());
                        break;
                    default:
                        throw new NotSupportedException($"IL_{offset:x4} {name}: operand {opcode.OperandType}");
                }

                if (name.EndsWith(".s", StringComparison.Ordinal))
                {
                    name = name[..^2];
                }

                if (name is "ldc.i4.m1")
                {
                    name = "ldc.i4";
                    value = -1;
                }
                else if (name.Length >= 3 && name[^2] == '.' && char.IsAsciiDigit(name[^1]))
                {
                    string stem = name[..^2];
                    if (stem is "ldarg" or "ldloc" or "stloc" or "ldc.i4")
                    {
                        value = name[^1] - '0';
                        name = stem;
                    }
                }

                result.Add(new Instruction(offset, name, value, operand));
            }

            return new IlMethod(method, result.ToArray(), method.GetParameters().Select(p => p.ParameterType).ToArray(),
                method.GetMethodBody()!.LocalVariables.Select(local => local.LocalType).ToArray(),
                body.LocalVariablesInitialized, body.MaxStack);
        }

        #endregion

    }
}

