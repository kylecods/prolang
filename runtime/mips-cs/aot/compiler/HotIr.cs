using System.Reflection;

using static ProLang.Mips.Aot.StackVerifier;

namespace ProLang.Mips.Aot
{
    internal sealed record IrNode(string Op, int[] Results, int[] Inputs, object? Data = null, int Immediate = 0)
    {

        #region Properties

        internal bool Effect => Op is "call" or "alloc" or "store" or "length" or "nonnull" or "bounds" or "storeFloat" or "storeStatic";

        internal bool ReturningCall => Op == "alloc" || Op == "call" &&
            Abi.Resolve((MethodBase)Data!).Symbol is not ("Runtime_Fail" or "Host_Fail");

        #endregion

    }

    internal sealed record IrStaticMemory(FieldInfo Field, Type Type);

    internal sealed record IrEdge(int Target, int[] Values);

    internal sealed record IrEnd(string Op, int[] Inputs, IrEdge[] Edges);

    internal sealed class IrBlock(int id, int ilOffset)
    {

        #region Properties

        internal IrEnd End { get; set; } = null!;

        internal int Id { get; } = id;

        internal int IlOffset { get; } = ilOffset;

        internal List<IrNode> Nodes { get; set; } = [];

        internal List<int> Parameters { get; } = [];

        #endregion

    }

    internal sealed class IrFunction(IlMethod method, TypeLayout layout)
    {

        #region Fields

        private readonly Dictionary<int, int> constantIds = new();
        private int count;

        #endregion

        #region Properties

        internal List<IrBlock> Blocks { get; } = [];

        internal Dictionary<int, int> Constants { get; } = new();

        internal List<Type> FrameTypes { get; } = [];

        internal TypeLayout Layout { get; } = layout;

        internal IlMethod Method { get; } = method;

        internal int ValueCount => count;

        #endregion

        #region Internal Methods

        internal IrBlock Block(int offset)
        {
            IrBlock block = new IrBlock(Blocks.Count, offset);
            Blocks.Add(block);

            return block;
        }

        internal int Constant(int value)
        {
            if (constantIds.TryGetValue(value, out int id))
            {
                return id;
            }

            id = Value();
            constantIds.Add(value, id);
            Constants.Add(id, value);

            return id;
        }

        internal int Value() => count++;

        internal int[] Values(int words) => Enumerable.Range(0, words).Select(_ => Value()).ToArray();

        internal int Words(Type type) => type == typeof(void) ? 0 : type == Null ? 1 : (Layout.Size(type) + 3) / 4;

        #endregion

    }

    internal readonly record struct IrStackValue(Type Type, int[] Words, int VirtualAddress = -1)
    {

        #region Properties

        internal int Word => VirtualAddress >= 0 || Words.Length != 1
            ? throw new NotSupportedException("expected a physical scalar lane") : Words[0];

        #endregion

    }

    internal static class HotIr
    {

        #region Internal Methods

        internal static IrFunction Lower(IlMethod method, Type[]?[] entries, TypeLayout layout, bool wideLocals = false)
        {
            IrFunction function = new IrFunction(method, layout);
            Instruction[] code = method.Code;
            Dictionary<int, int> indices = code.Select((ins, i) => (ins.Offset, i)).ToDictionary(item => item.Offset, item => item.i);
            HashSet<int> targets = new HashSet<int>();
            SortedSet<int> starts = new SortedSet<int> { 0 };
            for (int i = 0; i < code.Length; i++)
            {
                int[] branches = code[i].Op switch
                {
                    "switch" => code[i].Get<int[]>(),
                    "br" or "brtrue" or "brfalse" => [code[i].Index],
                    _ when IsCompareBranch(code[i].Op) => [code[i].Index],
                    _ => []
                };
                if (branches.Length != 0 || code[i].Op == "ret")
                {
                    starts.Add(i + 1);
                }

                foreach (int target in branches)
                {
                    int at = indices[target];
                    starts.Add(at);
                    targets.Add(at);
                }
            }

            // A small address-taken local stays virtual if all address uses are
            // adjacent, typed field operations or initobj with no entry in between.
            bool[] pinned = new bool[method.Locals.Length];
            bool[] addressedArgs = new bool[method.Arguments.Length];
            for (int i = 0; i < code.Length; i++)
            {
                if (entries[i] is null)
                {
                    continue;
                }

                Instruction ins = code[i];
                if (ins.Op is "ldarga" or "starg")
                {
                    addressedArgs[ins.Index] = true;
                }

                if (ins.Op != "ldloca")
                {
                    continue;
                }

                Type type = method.Locals[ins.Index];
                bool simple = TypeLayout.Aggregate(type) && layout.Size(type) <= (wideLocals ? 32 : 8) && layout.Size(type) % 4 == 0
                    && i + 1 < code.Length && !targets.Contains(i + 1)
                    && (code[i + 1].Op is "initobj" or "ldfld" ||
                        i + 2 < code.Length && !targets.Contains(i + 2)
                                            && (code[i + 1].Op is "ldarg" or "ldloc" or "ldc.i4" ||
                            wideLocals && code[i + 1].Op == "ldsfld") && code[i + 2].Op == "stfld");
                if (!simple)
                {
                    pinned[ins.Index] = true;
                }
            }

            IrBlock entry = function.Block(-1);
            IrStackValue[] arguments = new IrStackValue[method.Arguments.Length];
            int?[] argHomes = new int?[arguments.Length];
            int?[] localHomes = new int?[method.Locals.Length];
            IrStackValue[] initial = new IrStackValue[method.Locals.Length];
            int[] promoted = Enumerable.Range(0, pinned.Length).Where(i => !pinned[i]).ToArray();
            IrBlock block = entry;
            for (int a = 0; a < arguments.Length; a++)
            {
                Type type = method.Arguments[a];
                arguments[a] = new IrStackValue(type, Node("argument", function.Words(type), [], type, a));
                if (addressedArgs[a])
                {
                    argHomes[a] = Frame(type);
                    Store(argHomes[a]!.Value, 0, type, arguments[a]);
                }
            }

            bool[] zeroLocals = method.InitLocals ? LocalInitialization.Required(method) : new bool[method.Locals.Length];
            for (int l = 0; l < initial.Length; l++)
            {
                Type type = method.Locals[l];
                initial[l] = Zero(type);
                if (!pinned[l])
                {
                    continue;
                }

                localHomes[l] = Frame(type);
                if (zeroLocals[l])
                {
                    Store(localHomes[l]!.Value, 0, type, initial[l]);
                }
            }

            int[] leaders = starts.Where(index => index < code.Length && entries[index] is not null).ToArray();
            Dictionary<int, IrBlock> blocks = leaders.ToDictionary(index => index, index => function.Block(code[index].Offset));
            entry.End = new IrEnd("jump", [], [new IrEdge(blocks[0].Id, promoted.SelectMany(l => initial[l].Words).ToArray())]);

            for (int b = 0; b < leaders.Length; b++)
            {
                int start = leaders[b];
                block = blocks[start];
                IrStackValue[] local = (IrStackValue[])initial.Clone();
                foreach (int l in promoted)
                {
                    local[l] = Parameter(method.Locals[l]);
                }

                List<IrStackValue> stack = entries[start]!.Select(Parameter).ToList();

                for (int i = start; i < code.Length && (i == start || !starts.Contains(i)); i++)
                {
                    Instruction ins = code[i];
                    string op = ins.Op;
                    switch (op)
                    {
                        case "nop":
                            break;
                        case "pop":
                            Pop();
                            break;
                        case "dup":
                            stack.Add(stack[^1]);
                            break;
                        case "ldnull":
                            stack.Add(Zero(Null));
                            break;
                        case "ldc.i4":
                            stack.Add(Scalar(I4, function.Constant(ins.Index)));
                            break;
                        case "ldc.i8":
                            stack.Add(new IrStackValue(I8, [function.Constant((int)ins.Value), function.Constant((int)(ins.Value >> 32))]));
                            break;
                        case "ldstr":
                            stack.Add(Scalar(typeof(string), Node("string", 1, [], ins.Get<string>())[0]));
                            break;
                        case "ldarg":
                            stack.Add(argHomes[ins.Index] is int argHome ? Load(argHome, 0, arguments[ins.Index].Type) : arguments[ins.Index]);
                            break;
                        case "ldarga":
                            stack.Add(Scalar(method.Arguments[ins.Index].MakeByRefType(), argHomes[ins.Index]!.Value));
                            break;
                        case "starg":
                            Store(argHomes[ins.Index]!.Value, 0, method.Arguments[ins.Index], Pop());
                            break;
                        case "ldloc":
                            stack.Add(localHomes[ins.Index] is int localHome ? Load(localHome, 0, local[ins.Index].Type) : local[ins.Index]);
                            break;
                        case "stloc":
                            IrStackValue item = Pop();
                            if (localHomes[ins.Index] is int destination)
                            {
                                Store(destination, 0, local[ins.Index].Type, item);
                            }
                            else
                            {
                                local[ins.Index] = Normalize(local[ins.Index].Type, item);
                            }

                            break;
                        case "ldloca":
                            Type pointerType = local[ins.Index].Type.MakeByRefType();
                            stack.Add(localHomes[ins.Index] is int home ? Scalar(pointerType, home)
                                : new IrStackValue(pointerType, [], ins.Index));
                            break;
                        case "ldsfld":
                        case "ldsflda":
                        case "stsfld":
                            FieldInfo sf = ins.Get<FieldInfo>();
                            int address = Node("static", 1, [], sf)[0];
                            if (op == "ldsfld")
                            {
                                stack.Add(Load(address, 0, sf.FieldType));
                            }
                            else if (op == "ldsflda")
                            {
                                stack.Add(Scalar(sf.FieldType.MakeByRefType(), address));
                            }
                            else
                            {
                                Store(address, 0, sf.FieldType, Pop());
                            }

                            break;
                        case "ldfld":
                        case "ldflda":
                        case "stfld":
                            FieldInfo field = ins.Get<FieldInfo>();
                            int offset = layout.Offset(field);
                            IrStackValue stored = op == "stfld" ? Pop() : default;
                            IrStackValue receiver = Pop();
                            if (receiver.VirtualAddress >= 0)
                            {
                                int index = receiver.VirtualAddress;
                                if (layout.Size(field.FieldType) % 4 != 0 || offset % 4 != 0)
                                {
                                    throw new NotSupportedException("virtual local fields must occupy aligned whole words");
                                }

                                int words = function.Words(field.FieldType);
                                if (op == "ldfld")
                                {
                                    stack.Add(new IrStackValue(field.FieldType, local[index].Words.AsSpan(offset / 4, words).ToArray()));
                                }
                                else if (op == "stfld")
                                {
                                    int[] lanes = (int[])local[index].Words.Clone();
                                    PhysicalWords(stored).CopyTo(lanes, offset / 4);
                                    local[index] = local[index] with { Words = lanes };
                                }
                                else
                                {
                                    throw new NotSupportedException("virtual local field address escapes");
                                }
                            }
                            else if (!receiver.Type.IsByRef)
                            {
                                stack.Add(new IrStackValue(field.FieldType, receiver.Words.Skip(offset / 4).Take(function.Words(field.FieldType)).ToArray()));
                            }
                            else if (op == "ldfld")
                            {
                                stack.Add(Load(receiver.Word, offset, field.FieldType));
                            }
                            else if (op == "stfld")
                            {
                                Store(receiver.Word, offset, field.FieldType, stored);
                            }
                            else
                            {
                                stack.Add(Scalar(field.FieldType.MakeByRefType(), Binary("add", receiver.Word, function.Constant(offset))));
                            }

                            break;
                        case "initobj":
                            IrStackValue initialAddress = Pop();
                            Type type = ins.Get<Type>();
                            if (initialAddress.VirtualAddress >= 0)
                            {
                                local[initialAddress.VirtualAddress] = Zero(type);
                            }
                            else
                            {
                                Store(initialAddress.Word, 0, type, Zero(type));
                            }

                            break;
                        case "ldlen":
                            stack.Add(Scalar(I4, Node("length", 1, [Pop().Word])[0]));
                            break;
                        case "newarr":
                            Type element = ins.Get<Type>();
                            stack.Add(Scalar(element.MakeArrayType(), Node("alloc", 1, [Pop().Word], element)[0]));
                            break;
                        case "call":
                        case "callvirt":
                            CallTarget target = Abi.Resolve(ins.Get<MethodBase>());
                            IrStackValue[] callArgs = new IrStackValue[target.Arguments.Length];
                            for (int a = callArgs.Length - 1; a >= 0; a--)
                            {
                                callArgs[a] = Pop();
                            }

                            int[] inputs = callArgs.SelectMany(PhysicalWords).ToArray();
                            int[] result = target.Intrinsic?.Operation switch
                            {
                                "identity" => inputs,
                                "symbol" => Node("symbol", 1, [], target.Intrinsic.Symbol),
                                "load8" => Node("load", 1, inputs, typeof(byte)),
                                "load16" => Node("load", 1, inputs, typeof(ushort)),
                                "load32" => Node("load", 1, inputs, typeof(uint)),
                                "store8" => Node("store", 0, inputs, typeof(byte)),
                                "store16" => Node("store", 0, inputs, typeof(ushort)),
                                "store32" => Node("store", 0, inputs, typeof(uint)),
                                "storeFloat" => Node("storeFloat", 0, inputs),
                                _ => Node("call", function.Words(target.Return), inputs, ins.Get<MethodBase>())
                            };
                            if (result.Length != 0)
                            {
                                stack.Add(new IrStackValue(target.Return, result));
                            }

                            break;
                        case "br":
                            block.End = new IrEnd("jump", [], [Edge(ins.Index)]);
                            break;
                        case "brtrue":
                        case "brfalse":
                            block.End = new IrEnd(op, [Pop().Word], [Edge(ins.Index), Edge(code[i + 1].Offset)]);
                            break;
                        case "switch":
                            block.End = new IrEnd(op, [Pop().Word], [.. ins.Get<int[]>().Select(Edge), Edge(code[i + 1].Offset)]);
                            break;
                        case "ret":
                            block.End = new IrEnd(op, method.Method.ReturnType == typeof(void) ? [] : PhysicalWords(Pop()), []);
                            break;
                        default:
                            if (IsCompareBranch(op))
                            {
                                int right = Pop().Word;
                                int left = Pop().Word;
                                block.End = new IrEnd(op, [left, right], [Edge(ins.Index), Edge(code[i + 1].Offset)]);
                            }
                            else if (IsBinary(op) || IsCompare(op))
                            {
                                int right = Pop().Word;
                                int left = Pop().Word;
                                stack.Add(Scalar(I4, Binary(op, left, right)));
                            }
                            else if (op is "neg" or "not" or "conv.i1" or "conv.u1" or "conv.i2" or "conv.u2")
                            {
                                stack.Add(Scalar(I4, Node(op, 1, [Pop().Word])[0]));
                            }
                            else if (op is "conv.i4" or "conv.u4" or "conv.i" or "conv.u")
                            {
                                stack.Add(Scalar(I4, Pop().Words[0]));
                            }
                            else if (op == "ldelema" || IsLoadElement(op) || IsStoreElement(op))
                            {
                                bool write = IsStoreElement(op);
                                IrStackValue value = write ? Pop() : default;
                                int index = Pop().Word;
                                IrStackValue array = Pop();
                                Type elementType = MemoryType(ins, ArrayElement(array.Type));
                                int length = Node("length", 1, [array.Word])[0];
                                Node("bounds", 0, [index, length]);
                                int stride = function.Constant(layout.Size(elementType));
                                int elementAddress = Binary("add", array.Word, Binary("mul", index, stride));
                                if (op == "ldelema")
                                {
                                    stack.Add(Scalar(elementType.MakeByRefType(), elementAddress));
                                }
                                else if (write)
                                {
                                    Store(elementAddress, 0, elementType, value);
                                }
                                else
                                {
                                    stack.Add(Load(elementAddress, 0, elementType));
                                }
                            }
                            else if (IsLoadIndirect(op) || IsStoreIndirect(op))
                            {
                                bool write = IsStoreIndirect(op);
                                IrStackValue value = write ? Pop() : default;
                                IrStackValue indirect = Pop();
                                Type storage = MemoryType(ins, AddressElement(indirect.Type));
                                if (write)
                                {
                                    Store(indirect.Word, 0, storage, value);
                                }
                                else
                                {
                                    stack.Add(Load(indirect.Word, 0, storage));
                                }
                            }
                            else
                            {
                                throw new NotSupportedException($"IR IL_{ins.Offset:x4} {op}");
                            }

                            break;
                    }

                    if (block.End is not null)
                    {
                        break;
                    }

                    if (starts.Contains(i + 1))
                    {
                        block.End = new IrEnd("jump", [], [Edge(code[i + 1].Offset)]);
                    }
                }

                IrStackValue Pop()
                {
                    IrStackValue value = stack[^1];
                    stack.RemoveAt(stack.Count - 1);

                    return value;
                }

                IrEdge Edge(int offset) => new(blocks[indices[offset]].Id,
                    [.. promoted.SelectMany(l => local[l].Words), .. stack.SelectMany(PhysicalWords)]);
            }

            return function;

            IrStackValue Parameter(Type type)
            {
                int[] words = function.Values(function.Words(type));
                block.Parameters.AddRange(words);

                return new IrStackValue(type, words);
            }

            IrStackValue Zero(Type type) => new(type, Enumerable.Repeat(function.Constant(0), function.Words(type)).ToArray());
            static IrStackValue Scalar(Type type, int value) => new(type, [value]);
            static int[] PhysicalWords(IrStackValue value) => value.VirtualAddress < 0 ? value.Words :
                throw new NotSupportedException("virtual local address escapes");
            int[] Node(string op, int words, int[] inputs, object? data = null, int immediate = 0)
            {
                int[] results = function.Values(words);
                block.Nodes.Add(new IrNode(op, results, inputs, data, immediate));

                return results;
            }

            int Binary(string op, int left, int right) => Node(op, 1, [left, right])[0];
            int Frame(Type type)
            {
                int slot = function.FrameTypes.Count;
                function.FrameTypes.Add(type);

                return Node("frame", 1, [], null, slot)[0];
            }

            IrStackValue Load(int pointer, int offset, Type type)
            {
                int count = function.Words(type);
                int[] words = Enumerable.Range(0, count).Select(i => Node("load", 1, [pointer],
                    count == 1 ? type : I4, offset + i * 4)[0]).ToArray();

                return new IrStackValue(type, words);
            }

            void Store(int pointer, int offset, Type type, IrStackValue value)
            {
                int[] words = PhysicalWords(value);
                for (int i = 0; i < words.Length; i++)
                {
                    Node("store", 0, [pointer, words[i]], words.Length == 1 ? type : I4, offset + i * 4);
                }
            }

            IrStackValue Normalize(Type type, IrStackValue value)
            {
                string? operation = Type.GetTypeCode(type) switch
                {
                    TypeCode.SByte => "conv.i1",
                    TypeCode.Byte => "conv.u1",
                    TypeCode.Int16 => "conv.i2",
                    TypeCode.Char or TypeCode.UInt16 => "conv.u2",
                    TypeCode.Boolean => "bool",
                    _ => null
                };

                return new IrStackValue(type, operation is null ? PhysicalWords(value) : Node(operation, 1, [value.Word]));
            }
        }

        internal static bool Selected(MethodInfo method) => method.DeclaringType!.Name switch
        {
            "Interpreter" => method.Name is "ExecuteResolved" or "Invoke",
            "Arithmetic" => true,
            "Objects" => method.Name is "ValidateField" or "ValidateArray" or "ArrayLength" or "RequireHandle"
                or "RequireArrayHandleInBounds" or "MakeReference" or "Deref",
            _ => false
        };

        #endregion

    }
}

