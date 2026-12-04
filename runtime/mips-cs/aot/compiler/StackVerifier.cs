using System.Reflection;

namespace ProLang.Mips.Aot
{
    internal sealed class StackVerifier(TypeLayout layout)
    {
        private sealed class NullReference;

        #region Fields

        // CIL widens the small integer types upon loading. Signedness is specified by the opcode.
        internal static readonly Type I4 = typeof(int);
        internal static readonly Type I8 = typeof(long);
        internal static readonly Type Null = typeof(NullReference);

        #endregion

        #region Internal Methods

        internal static Type AddressElement(Type type) => type.IsByRef ? type.GetElementType()!
            : throw new NotSupportedException($"expected managed address, got {type}");

        internal static Type ArrayElement(Type type) => type.IsSZArray ? type.GetElementType()! : type == Null ? Null
            : throw new NotSupportedException($"expected array, got {type}");

        internal static bool IsBinary(string op) => op is "add" or "sub" or "mul" or "and" or "or" or "xor"
            or "div" or "div.un" or "rem" or "rem.un" || IsShift(op);

        internal static bool IsCompare(string op) => op is "ceq" or "clt" or "clt.un" or "cgt" or "cgt.un";

        internal static bool IsCompareBranch(string op) => op is "beq" or "bne.un" or "blt" or "blt.un"
            or "ble" or "ble.un" or "bge" or "bge.un" or "bgt" or "bgt.un";

        internal static bool IsLoadElement(string op) => op == "ldelem" || op.StartsWith("ldelem.", StringComparison.Ordinal);

        internal static bool IsLoadIndirect(string op) => op == "ldobj" || op.StartsWith("ldind.", StringComparison.Ordinal);

        internal static bool IsShift(string op) => op is "shl" or "shr" or "shr.un";

        internal static bool IsStoreElement(string op) => op == "stelem" || op.StartsWith("stelem.", StringComparison.Ordinal);

        internal static bool IsStoreIndirect(string op) => op == "stobj" || op.StartsWith("stind.", StringComparison.Ordinal);

        internal static Type MemoryType(Instruction instruction, Type actual)
        {
            Type type = instruction.Op is "ldobj" or "stobj" or "ldelem" or "stelem" or "ldelema"
                ? instruction.Get<Type>()
                : instruction.Op.Split('.')[^1] switch
                {
                    "i1" => typeof(sbyte),
                    "u1" => typeof(byte),
                    "i2" => typeof(short),
                    "u2" => typeof(ushort),
                    "i4" => typeof(int),
                    "u4" => typeof(uint),
                    "i8" => typeof(long),
                    "i" => typeof(int),
                    "ref" when TypeLayout.Reference(actual) => actual,
                    _ => throw new NotSupportedException($"memory opcode {instruction.Op}")
                };
            if (type != actual && actual != Null &&
                !(TypeLayout.Integer32(type) && TypeLayout.Integer32(actual) && Width(type) == Width(actual)) &&
                !(TypeLayout.Integer64(type) && TypeLayout.Integer64(actual)))
            {
                throw new NotSupportedException($"memory operand {actual} disagrees with {type}");
            }

            return type;

            static int Width(Type t) => t == typeof(byte) || t == typeof(sbyte) || t == typeof(bool) ? 1 :
                t == typeof(short) || t == typeof(ushort) || t == typeof(char) ? 2 : 4;
        }

        internal Type[]?[] Verify(IlMethod method)
        {
            if (!method.Method.IsStatic)
            {
                throw new NotSupportedException("instance runtime method");
            }

            foreach (Type type in method.Arguments.Concat(method.Locals).Append(method.Method.ReturnType))
            {
                if (type != typeof(void))
                {
                    layout.Size(type);
                }
            }

            Instruction[] code = method.Code;
            Dictionary<int, int> indices = code.Select((instruction, index) => (instruction.Offset, index))
                .ToDictionary(item => item.Offset, item => item.index);
            Type[]?[] entries = new Type[]?[code.Length];
            Queue<int> pending = new Queue<int>();
            Join(0, []);
            while (pending.TryDequeue(out int index))
            {
                Instruction ins = code[index];
                try
                {
                    Type[] next = Transfer(method, ins, entries[index]!);
                    if (next.Length > method.MaxStack)
                    {
                        throw new NotSupportedException("stack exceeds maxstack");
                    }

                    if (ins.Op == "switch")
                    {
                        foreach (int target in ins.Get<int[]>())
                        {
                            Join(indices[target], next);
                        }
                    }

                    if (ins.Op is "br" or "brtrue" or "brfalse" || IsCompareBranch(ins.Op))
                    {
                        Join(indices[ins.Index], next);
                    }

                    if (ins.Op is not ("br" or "ret"))
                    {
                        Join(index + 1, next);
                    }
                }
                catch (Exception ex) when (ex is NotSupportedException or IndexOutOfRangeException or KeyNotFoundException)
                {
                    throw new NotSupportedException($"IL_{ins.Offset:x4} {ins.Op}: {ex.Message}", ex);
                }
            }

            return entries;

            void Join(int index, Type[] next)
            {
                if ((uint)index >= (uint)code.Length)
                {
                    throw new NotSupportedException("control falls past method");
                }

                Type[]? previous = entries[index];
                if (previous is null)
                {
                    entries[index] = next;
                    pending.Enqueue(index);

                    return;
                }

                if (previous.Length != next.Length)
                {
                    throw new NotSupportedException($"different stack depths at IL_{code[index].Offset:x4}");
                }

                for (int slot = 0; slot < next.Length; slot++)
                {
                    if (previous[slot] == next[slot] || next[slot] == Null && TypeLayout.Reference(previous[slot]))
                    {
                        continue;
                    }

                    if (previous[slot] != Null || !TypeLayout.Reference(next[slot]))
                    {
                        throw new NotSupportedException($"different stack types at IL_{code[index].Offset:x4}: {previous[slot]} and {next[slot]}");
                    }

                    previous = (Type[])previous.Clone();
                    previous[slot] = next[slot];
                    entries[index] = previous;
                    pending.Enqueue(index);
                }
            }
        }

        #endregion

        #region Private Methods

        private static void Integer(Type type)
        {
            if (type != I4 && type != I8)
            {
                throw new NotSupportedException($"expected integer, got {type}");
            }
        }

        private static void Match(Type value, Type storage)
        {
            if (value != StackType(storage) && !(value == Null && TypeLayout.Reference(storage)))
            {
                throw new NotSupportedException($"expected {storage}, got {value}");
            }
        }

        private static Type StackType(Type type) =>
            TypeLayout.Integer32(type) ? I4 : TypeLayout.Integer64(type) ? I8 : type;

        private static Type[] Transfer(IlMethod method, Instruction instruction, Type[] entry)
        {
            string op = instruction.Op;
            List<Type> stack = new List<Type>(entry);
            switch (op)
            {
                case "nop":
                case "br":
                    break;
                case "ldc.i4":
                    Push(I4);
                    break;
                case "ldc.i8":
                    Push(I8);
                    break;
                case "ldstr":
                    Push(typeof(string));
                    break;
                case "ldnull":
                    Push(Null);
                    break;
                case "ldarg":
                    Push(method.Arguments[instruction.Index]);
                    break;
                case "ldloc":
                    Push(method.Locals[instruction.Index]);
                    break;
                case "ldarga":
                    Push(method.Arguments[instruction.Index].MakeByRefType());
                    break;
                case "ldloca":
                    Push(method.Locals[instruction.Index].MakeByRefType());
                    break;
                case "starg":
                    Expect(method.Arguments[instruction.Index]);
                    break;
                case "stloc":
                    Expect(method.Locals[instruction.Index]);
                    break;
                case "pop":
                    Pop();
                    break;
                case "dup":
                    Push(stack[^1]);
                    break;
                case "conv.i":
                case "conv.u":
                case "conv.i1":
                case "conv.u1":
                case "conv.i2":
                case "conv.u2":
                case "conv.i4":
                case "conv.u4":
                    Integer(Pop());
                    Push(I4);
                    break;
                case "conv.i8":
                case "conv.u8":
                    Integer(Pop());
                    Push(I8);
                    break;
                case "neg":
                case "not":
                    Type unary = Pop();
                    Integer(unary);
                    Push(unary);
                    break;
                case "brtrue":
                case "brfalse":
                    Type condition = Pop();
                    if (!TypeLayout.Pointer(condition) && condition != Null)
                    {
                        Integer(condition);
                    }

                    break;
                case "switch":
                    Expect(I4);
                    break;
                case "ret":
                    if (method.Method.ReturnType != typeof(void))
                    {
                        Expect(method.Method.ReturnType);
                    }

                    if (stack.Count != 0)
                    {
                        throw new NotSupportedException("nonempty return stack");
                    }

                    break;
                case "call":
                case "callvirt":
                    CallTarget target = Abi.Resolve(instruction.Get<MethodBase>());
                    for (int i = target.Arguments.Length - 1; i >= 0; i--)
                    {
                        Expect(target.Arguments[i]);
                    }

                    if (target.Return != typeof(void))
                    {
                        Push(target.Return);
                    }

                    break;
                case "ldsfld":
                case "ldsflda":
                case "stsfld":
                    FieldInfo staticField = instruction.Get<FieldInfo>();
                    if (!staticField.IsStatic || staticField.IsLiteral || (staticField.DeclaringType?.Namespace != Abi.RuntimeNamespace && !PspInterop.PlatformType(staticField.DeclaringType!)))
                    {
                        throw new NotSupportedException($"static field {staticField}");
                    }

                    if (op == "stsfld")
                    {
                        Expect(staticField.FieldType);
                    }
                    else
                    {
                        Push(op == "ldsflda" ? staticField.FieldType.MakeByRefType() : staticField.FieldType);
                    }

                    break;
                case "ldfld":
                case "ldflda":
                case "stfld":
                    FieldInfo field = instruction.Get<FieldInfo>();
                    Type owner = field.DeclaringType!;
                    if (field.IsStatic || !TypeLayout.Aggregate(owner))
                    {
                        throw new NotSupportedException($"field {field}");
                    }

                    if (op == "stfld")
                    {
                        Expect(field.FieldType);
                    }

                    Type receiver = Pop();
                    if (receiver != owner.MakeByRefType() && (receiver != owner || op != "ldfld"))
                    {
                        throw new NotSupportedException($"field receiver {receiver}");
                    }

                    if (op != "stfld")
                    {
                        Push(op == "ldflda" ? field.FieldType.MakeByRefType() : field.FieldType);
                    }

                    break;
                case "initobj":
                    Expect(instruction.Get<Type>().MakeByRefType());
                    break;
                case "newarr":
                    Expect(I4);
                    Push(instruction.Get<Type>().MakeArrayType());
                    break;
                case "ldlen":
                    ArrayElement(Pop());
                    Push(I4);
                    break;
                case "ldelema":
                    Expect(I4);
                    Push(MemoryType(instruction, ArrayElement(Pop())).MakeByRefType());
                    break;
                default:
                    if (IsBinary(op))
                    {
                        Type right = Pop();
                        Type left = Pop();
                        Integer(left);
                        if (right != (IsShift(op) ? I4 : left))
                        {
                            throw new NotSupportedException($"integer operands {left}, {right}");
                        }

                        Push(left);
                    }
                    else if (IsCompare(op) || IsCompareBranch(op))
                    {
                        Type right = Pop();
                        Type left = Pop();
                        if (left == right && (left == I4 || left == I8))
                        {
                            // Signedness is selected by the comparison opcode.
                        }
                        else if (!(op is "ceq" or "beq" or "bne.un" or "cgt.un")
                            || !((left == right && (TypeLayout.Pointer(left) || left == Null))
                                || left == Null && TypeLayout.Reference(right)
                                || right == Null && TypeLayout.Reference(left)))
                        {
                            throw new NotSupportedException($"comparison operands {left}, {right}");
                        }

                        if (IsCompare(op))
                        {
                            Push(I4);
                        }
                    }
                    else if (IsLoadElement(op))
                    {
                        Expect(I4);
                        Push(MemoryType(instruction, ArrayElement(Pop())));
                    }
                    else if (IsStoreElement(op))
                    {
                        Type element = Pop();
                        Expect(I4);
                        Match(element, MemoryType(instruction, ArrayElement(Pop())));
                    }
                    else if (IsLoadIndirect(op))
                    {
                        Push(MemoryType(instruction, AddressElement(Pop())));
                    }
                    else if (IsStoreIndirect(op))
                    {
                        Type value = Pop();
                        Match(value, MemoryType(instruction, AddressElement(Pop())));
                    }
                    else
                    {
                        throw new NotSupportedException($"opcode {op}");
                    }

                    break;
            }

            return stack.ToArray();

            Type Pop()
            {
                if (stack.Count == 0)
                {
                    throw new NotSupportedException("stack underflow");
                }

                Type value = stack[^1];
                stack.RemoveAt(stack.Count - 1);

                return value;
            }

            void Push(Type type) => stack.Add(StackType(type));
            void Expect(Type type) => Match(Pop(), type);
        }

        #endregion

    }
}

