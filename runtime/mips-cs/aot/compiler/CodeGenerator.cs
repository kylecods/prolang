using System.Reflection;

using static ProLang.Mips.Aot.StackVerifier;

namespace ProLang.Mips.Aot
{
    internal sealed class CodeGenerator(TypeLayout layout, AssemblyWriter writer, IlMethod method, Type[]?[] entries, bool optimize)
    {

        #region Fields

        private int[] args = [];
        private int callResult;
        private readonly HashSet<string> fields = new(StringComparer.Ordinal);
        private int frameSize;
        private readonly HashSet<string> helpers = new(StringComparer.Ordinal);
        private int[] locals = [];
        private readonly Dictionary<int, string> registerSlots = new();
        private int resultAddress;
        private readonly Type returnType = method.Method.ReturnType;
        private int savedRa;
        private int[] slots = [];
        private readonly string symbol = Abi.Symbol(method.Method);

        #endregion

        #region Properties

        internal IEnumerable<string> ExternalFields => fields;

        internal IEnumerable<string> Helpers => helpers;

        internal int LocalRegisters { get; private set; }

        internal int StackRegisters { get; private set; }

        #endregion

        #region Internal Methods

        internal void Generate()
        {
            CallLayout incoming = Abi.Locate(returnType, method.Arguments, layout);
            CallTarget[] calls = method.Code.Where((instruction, i) => entries[i] != null && instruction.Op is "call" or "callvirt")
                .Select(instruction => Abi.Resolve(instruction.Get<MethodBase>())).ToArray();
            // On the PSP both failure stubs longjmp to main. They cannot return
            // into this frame and therefore do not make its original $ra live.
            bool leaf = optimize && calls.All(call => call.Symbol is "Runtime_Fail" or "Host_Fail" || call.Intrinsic is { Operation: not "call2" })
                && !method.Code.Where((_, i) => entries[i] != null).Any(ins => ins.Op == "newarr");
            int incomingWords = incoming.Arguments.Select(arg => arg.FirstWord + arg.Words).DefaultIfEmpty(0).Max();
            // The fixed templates use $t0-$t5 and $t8-$t9, and the profiler uses
            // $t6/$t7. Only unused incoming argument registers are safe homes here.
            string[] volatileHomes = leaf ? Enumerable.Range(0, 4).Skip(Math.Max(1, incomingWords))
                .Select(word => $"$a{word}").ToArray() : [];
            int nextVolatileHome = 0;
            int cursor = calls.Select(call => Abi.Locate(call.Return, call.NativeArguments, layout).StackBytes).DefaultIfEmpty(0).Max();
            resultAddress = incoming.IndirectReturn ? Reserve(4, 4) : -1;
            int maxCallResult = calls.Where(call => TypeLayout.Aggregate(call.Return) && layout.Size(call.Return) > 8)
                .Select(call => layout.Size(call.Return)).DefaultIfEmpty(0).Max();
            callResult = Reserve(maxCallResult, 8);
            args = method.Arguments.Select(type => Reserve(Math.Max(4, layout.Size(type)), layout.Alignment(type))).ToArray();
            locals = method.Locals.Select(type => Reserve(Math.Max(4, layout.Size(type)), layout.Alignment(type))).ToArray();

            // Reserve each evaluation slot for its largest verified value, including transient operands.
            int stackSize = optimize ? entries.Max(entry => entry?.Length ?? 0) : method.MaxStack;
            int[] widths = new int[stackSize];
            foreach (Type[]? entry in entries)
            {
                if (entry != null)
                {
                    for (int i = 0; i < entry.Length; i++)
                    {
                        widths[i] = Math.Max(widths[i], entry[i] == Null ? 4 : layout.Size(entry[i]));
                    }
                }
            }

            slots = widths.Select(width => Reserve(Math.Max(4, width), width > 4 ? 8 : 4)).ToArray();
            List<(string Register, int Offset)> savedRegisters = new List<(string Register, int Offset)>();
            if (optimize)
            {
                foreach (RegisterCandidate candidate in RegisterAllocation.Select(method, entries, layout, widths, 8 + volatileHomes.Length))
                {
                    int offset = candidate.Kind switch
                    {
                        StorageKind.Argument => args[candidate.Index],
                        StorageKind.Local => locals[candidate.Index],
                        _ => slots[candidate.Index]
                    };
                    for (int word = 0; word < candidate.Words; word++)
                    {
                        string register;
                        if (nextVolatileHome < volatileHomes.Length)
                        {
                            register = volatileHomes[nextVolatileHome++];
                        }
                        else
                        {
                            register = $"$s{savedRegisters.Count}";
                            savedRegisters.Add((register, Reserve(4, 4)));
                        }

                        registerSlots.Add(offset + 4 * word, register);
                    }

                    if (candidate.Kind == StorageKind.Local)
                    {
                        LocalRegisters++;
                    }

                    if (candidate.Kind == StorageKind.Evaluation)
                    {
                        StackRegisters++;
                    }
                }
            }

            savedRa = leaf ? -1 : Reserve(4, 4);
            bool frameless = leaf && !incoming.IndirectReturn && maxCallResult == 0 && savedRegisters.Count == 0
                && args.Select((offset, i) => IsRegisterOnly(offset, layout.Size(method.Arguments[i]))).All(covered => covered)
                && locals.Select((offset, i) => IsRegisterOnly(offset, layout.Size(method.Locals[i]))).All(covered => covered)
                && slots.Select((offset, i) => IsRegisterOnly(offset, widths[i])).All(covered => covered);
            frameSize = frameless ? 0 : TypeLayout.Align(cursor, 8);
            if (frameSize + incoming.StackBytes > short.MaxValue)
            {
                throw new NotSupportedException($"frame too large: {frameSize} bytes");
            }

            writer.Function(symbol);
            if (frameSize != 0)
            {
                Emit($"addiu $sp,$sp,-{frameSize}");
            }

            if (savedRa >= 0)
            {
                Emit($"sw $ra,{savedRa}($sp)");
            }

            foreach ((string register, int offset) in savedRegisters)
            {
                Emit($"sw {register},{offset}($sp)");
            }

            if (incoming.IndirectReturn)
            {
                Emit($"sw $a0,{resultAddress}($sp)");
            }

            for (int i = 0; i < incoming.Arguments.Length; i++)
            {
                ArgumentLocation arg = incoming.Arguments[i];
                string first = IncomingWord(arg.FirstWord, "$t0");
                if (TypeLayout.Aggregate(arg.Type))
                {
                    Copy(arg.Type, 0, first, args[i], "$sp", fromStack: false, toStack: false);
                }
                else
                {
                    StoreScalar(arg.Type, first, args[i], "$sp");
                    if (arg.Words == 2)
                    {
                        SaveWord(IncomingWord(arg.FirstWord + 1, "$t0"), args[i] + 4, "$sp");
                    }
                }
            }

            if (method.InitLocals)
            {
                bool[]? initializers = optimize ? LocalInitialization.Required(method) : null;
                for (int i = 0; i < locals.Length; i++)
                {
                    if (initializers is null || initializers[i])
                    {
                        Clear(method.Locals[i], locals[i], "$sp");
                    }
                }
            }

            for (int i = 0; i < method.Code.Length; i++)
            {
                Type[]? entry = entries[i];
                if (entry == null)
                {
                    continue;
                }

                Instruction instruction = method.Code[i];
                Emit($"{Label(instruction.Offset)}: # {instruction.Op}");
                try
                {
                    GenerateInstruction(instruction, entry);
                }
                catch (NotSupportedException ex)
                {
                    throw new NotSupportedException($"IL_{instruction.Offset:x4} {instruction.Op}: {ex.Message}", ex);
                }
            }

            if (!frameless)
            {
                Emit($"{symbol}_return:");
                foreach ((string register, int offset) in savedRegisters)
                {
                    Emit($"lw {register},{offset}($sp)");
                }

                if (savedRa >= 0)
                {
                    Emit($"lw $ra,{savedRa}($sp)");
                }

                Emit($"jr $ra\n{(frameSize == 0 ? "nop" : $"addiu $sp,$sp,{frameSize}")}");
            }

            writer.EndFunction(symbol);

            bool IsRegisterOnly(int offset, int size)
            {
                for (int word = 0; word < size; word += 4)
                {
                    if (!registerSlots.ContainsKey(offset + word))
                    {
                        return false;
                    }
                }

                return true;
            }

            int Reserve(int size, int alignment)
            {
                int offset = TypeLayout.Align(cursor, alignment);
                cursor = offset + size;

                return offset;
            }
        }

        #endregion

        #region Private Methods

        private static string ArgReg(int word) => "$" + (word + 4);

        private void Binary(string op, Type operand, int slot)
        {
            if (operand == I8)
            {
                Load("$t0", slot);
                Load("$t2", slot + 1);
                Load("$t1", slot, 4);
                if (IsShift(op))
                {
                    Shift64(op);
                }
                else
                {
                    Load("$t3", slot + 1, 4);
                    Emit(op switch
                    {
                        "add" => "addu $t4,$t0,$t2\nsltu $t5,$t4,$t0\naddu $t1,$t1,$t3\naddu $t1,$t1,$t5\nmove $t0,$t4",
                        "sub" => "sltu $t5,$t0,$t2\nsubu $t0,$t0,$t2\nsubu $t1,$t1,$t3\nsubu $t1,$t1,$t5",
                        "and" or "or" or "xor" => $"{op} $t0,$t0,$t2\n{op} $t1,$t1,$t3",
                        _ => throw new NotSupportedException($"64-bit {op}")
                    });
                }

                Save("$t1", slot, 4);
                Save("$t0", slot);
            }
            else
            {
                string left = WordOperand(slot, "$t0");
                string right = WordOperand(slot + 1, "$t2");
                string result = ResultRegister(slot, "$t0");
                Emit(op switch
                {
                    "add" => $"addu {result},{left},{right}",
                    "sub" => $"subu {result},{left},{right}",
                    "mul" => $"mult {left},{right}\nmflo {result}",
                    "and" or "or" or "xor" => $"{op} {result},{left},{right}",
                    "shl" => $"sllv {result},{left},{right}",
                    "shr" => $"srav {result},{left},{right}",
                    "shr.un" => $"srlv {result},{left},{right}",
                    "div" => $"div $zero,{left},{right}\nmflo {result}",
                    "div.un" => $"divu $zero,{left},{right}\nmflo {result}",
                    "rem" => $"div $zero,{left},{right}\nmfhi {result}",
                    "rem.un" => $"divu $zero,{left},{right}\nmfhi {result}",
                    _ => throw new NotSupportedException($"32-bit {op}")
                });
                Save(result, slot);
            }
        }

        private void Branch(string assembly) => writer.Branch(assembly);

        private void Call(CallTarget target, int depth)
        {
            if (target.Intrinsic is { } intrinsic)
            {
                EmitIntrinsic(intrinsic, depth - target.Arguments.Length);

                return;
            }

            CallLayout call = Abi.Locate(target.Return, target.NativeArguments, layout);
            int result = depth - target.Arguments.Length;
            if (call.IndirectReturn)
            {
                Emit($"addiu $a0,$sp,{callResult}");
            }

            for (int i = 0; i < target.Arguments.Length; i++)
            {
                ArgumentLocation arg = call.Arguments[i];
                int slot = result + i;
                if (TypeLayout.Aggregate(arg.Type))
                {
                    // Materialize register lanes before taking the ABI address of
                    // this by-value argument's private evaluation slot.
                    for (int word = 0; word < layout.Size(arg.Type); word += 4)
                    {
                        if (registerSlots.TryGetValue(slots[slot] + word, out string? cached))
                        {
                            Emit($"sw {cached},{slots[slot] + word}($sp)");
                        }
                    }

                    Emit($"addiu $t9,$sp,{slots[slot]}");
                    OutgoingWord(arg.FirstWord, "$t9");
                }
                else
                {
                    OutgoingWord(arg.FirstWord, WordOperand(slot, "$t9"));
                    if (arg.Words == 2)
                    {
                        Load("$t9", slot, 4);
                        OutgoingWord(arg.FirstWord + 1, "$t9");
                    }
                }
            }

            if (target.Bridge is { } bridge)
            {
                for (int i = 0; i < bridge.ExtraArguments.Length; i++)
                {
                    BridgeArgument argument = bridge.ExtraArguments[i];
                    ArgumentLocation location = call.Arguments[target.Arguments.Length + i];
                    fields.Add(argument.StaticField);
                    Emit($"la $t9,{argument.StaticField}");
                    for (int word = 0; word < location.Words; word++)
                    {
                        Emit($"lw $t8,{word * 4}($t9)");
                        OutgoingWord(location.FirstWord + word, "$t8");
                    }
                }

                Helper(target.Symbol);
            }
            else
            {
                Branch($"jal {target.Symbol}");
            }

            if (target.Return == typeof(void))
            {
                return;
            }

            if (call.IndirectReturn)
            {
                Copy(target.Return, callResult, "$sp", slots[result], "$sp", false, true);
            }
            else
            {
                Save("$v0", result);
                if (layout.Size(target.Return) > 4)
                {
                    Save("$v1", result, 4);
                }
            }
        }

        private void CheckedLength()
        {
            string present = writer.Label();
            Branch($"bne $t0,$zero,{present}");
            Fail("null array");
            Emit($"{present}:\nlw $t2,{Abi.ArrayLengthOffset}($t0)");
        }

        private void Clear(Type type, int offset, string address)
        {
            if (layout.Size(type) < 4)
            {
                StoreScalar(type, "$zero", offset, address);

                return;
            }

            for (int i = 0; i < layout.Size(type); i += 4)
            {
                SaveWord("$zero", offset + i, address);
            }
        }

        private void Compare(Instruction instruction, Type operand, int slot)
        {
            string op = instruction.Op;
            bool unsigned = op.EndsWith(".un", StringComparison.Ordinal);
            string comparison = unsigned ? op[..^3] : op;
            bool swap = comparison is "cgt" or "bgt" or "ble";
            bool equality = comparison is "ceq" or "beq" or "bne";
            bool invert = comparison is "ceq" or "beq" or "bge" or "ble";
            int first = swap ? slot + 1 : slot;
            int second = swap ? slot : slot + 1;
            string left = WordOperand(first, "$t0");
            string right = WordOperand(second, "$t2");
            if (operand == I8)
            {
                Load("$t1", first, 4);
                Load("$t3", second, 4);
            }

            if (equality)
            {
                Emit($"xor $t0,{left},{right}");
                if (operand == I8)
                {
                    Emit("xor $t1,$t1,$t3\nor $t0,$t0,$t1");
                }

                Emit("sltu $t0,$zero,$t0");
            }
            else
            {
                string less = unsigned ? "sltu" : "slt";
                if (operand == I8)
                {
                    string done = writer.Label();
                    Emit("sltu $t0,$t0,$t2");
                    Branch($"beq $t1,$t3,{done}");
                    Emit($"{less} $t0,$t1,$t3\n{done}:");
                }
                else
                {
                    Emit($"{less} $t0,{left},{right}");
                }
            }

            if (IsCompareBranch(op))
            {
                Branch($"{(invert ? "beq" : "bne")} $t0,$zero,{Label(instruction.Index)}");
            }
            else
            {
                if (invert)
                {
                    Emit("xori $t0,$t0,1");
                }

                Save("$t0", slot);
            }
        }

        private void ConvertInteger(string op, Type previous, int slot)
        {
            if (op is "conv.i8" or "conv.u8")
            {
                if (previous == I8)
                {
                    return;
                }

                if (op == "conv.i8")
                {
                    Load("$t0", slot);
                    Emit("sra $t0,$t0,31");
                    Save("$t0", slot, 4);
                }
                else
                {
                    Save("$zero", slot, 4);
                }

                return;
            }

            Type? narrowType = op switch
            {
                "conv.i1" => typeof(sbyte),
                "conv.u1" => typeof(byte),
                "conv.i2" => typeof(short),
                "conv.u2" => typeof(ushort),
                _ => null
            };
            if (narrowType == null)
            {
                return;
            }

            Load("$t0", slot);
            Narrow(narrowType, "$t0");
            Save("$t0", slot);
        }

        private void Copy(Type type, int from, string source, int to, string destination, bool fromStack, bool toStack)
        {
            int size = type == Null ? 4 : layout.Size(type);
            if (TypeLayout.Aggregate(type) || size == 8)
            {
                for (int i = 0; i < size; i += 4)
                {
                    CopyScalar(typeof(int), from + i, source, to + i, destination, fromStack, toStack);
                }

                return;
            }

            CopyScalar(type == Null ? typeof(int) : type, from, source, to, destination, fromStack, toStack);
        }

        private void CopyScalar(Type type, int from, string source, int to, string destination, bool fromStack, bool toStack)
        {
            int size = layout.Size(type);
            string load = fromStack ? "lw" : size switch
            {
                1 => type == typeof(sbyte) ? "lb" : "lbu",
                2 => type == typeof(short) ? "lh" : "lhu",
                _ => "lw"
            };
            string? targetRegister = destination == "$sp" ? registerSlots.GetValueOrDefault(to) : null;
            string transfer = targetRegister ?? "$t8";
            if (source == "$sp" && registerSlots.TryGetValue(from, out string? cached))
            {
                Move(transfer, cached);
            }
            else
            {
                Emit($"{load} {transfer},{from}({source})");
            }

            if (targetRegister is not null)
            {
                if (!toStack)
                {
                    Narrow(type, targetRegister);
                }
            }
            else if (toStack)
            {
                Emit($"sw {transfer},{to}({destination})");
            }
            else
            {
                StoreScalar(type, transfer, to, destination);
            }
        }

        private void ElementAddress(int array, Type type)
        {
            Load("$t0", array);
            Load("$t1", array + 1);
            CheckedLength();
            string valid = writer.Label();
            Emit("sltu $t2,$t1,$t2");
            Branch($"bne $t2,$zero,{valid}");
            Fail("array index out of bounds");
            Emit($"{valid}:");
            int size = layout.Size(type);
            if (size != 1)
            {
                Emit($"li $t2,{size}\nmultu $t1,$t2\nmflo $t1");
            }

            Emit("addu $t0,$t0,$t1");
        }

        private void Emit(string assembly) => writer.Emit(assembly);

        private void EmitIntrinsic(PspIntrinsic intrinsic, int slot)
        {
            switch (intrinsic.Operation)
            {
                case "identity":
                    return;
                case "symbol":
                    Emit($"la $t0,{intrinsic.Symbol ?? throw new NotSupportedException("Missing PSP symbol")}");
                    Save("$t0", slot);
                    return;
                case "load8":
                case "load16":
                case "load32":
                    string load = intrinsic.Operation switch
                    {
                        "load8" => "lbu",
                        "load16" => "lhu",
                        _ => "lw"
                    };
                    Emit($"{load} $t0,0({WordOperand(slot, "$t0")})");
                    Save("$t0", slot);
                    return;
                case "store8":
                case "store16":
                case "store32":
                    string store = intrinsic.Operation switch
                    {
                        "store8" => "sb",
                        "store16" => "sh",
                        _ => "sw"
                    };
                    Emit($"{store} {WordOperand(slot + 1, "$t1")},0({WordOperand(slot, "$t0")})");
                    return;
                case "call2":
                    Load("$t9", slot);
                    Load("$a0", slot + 1);
                    Load("$a1", slot + 2);
                    Branch("jalr $t9");
                    return;
                case "storeFloat":
                    string address = WordOperand(slot, "$t0");
                    string integer = WordOperand(slot + 1, "$t1");
                    Emit($"mtc1 {integer},$f0\ncvt.s.w $f0,$f0\nswc1 $f0,0({address})");
                    return;
                default:
                    throw new NotSupportedException($"unknown PSP intrinsic {intrinsic.Operation}");
            }
        }

        private void Fail(string message)
        {
            Emit($"la $a0,{writer.String(message)}");
            Helper("Host_Fail");
            Emit("break 0");
        }

        private void GenerateInstruction(Instruction instruction, Type[] stack)
        {
            int n = stack.Length;
            string op = instruction.Op;
            switch (op)
            {
                case "nop":
                case "pop":
                    break;
                case "dup":
                    Copy(stack[^1], slots[n - 1], "$sp", slots[n], "$sp", true, true);
                    break;
                case "ldc.i4":
                case "ldc.i8":
                    string literal = ResultRegister(n, "$t0");
                    Emit($"li {literal},{unchecked((int)instruction.Value)}");
                    Save(literal, n);
                    if (op == "ldc.i8")
                    {
                        Emit($"li $t0,{unchecked((int)(instruction.Value >> 32))}");
                        Save("$t0", n, 4);
                    }

                    break;
                case "ldnull":
                    Save("$zero", n);
                    break;
                case "ldstr":
                    Emit($"la $t0,{writer.String(instruction.Get<string>())}");
                    Save("$t0", n);
                    break;
                case "ldarg":
                case "ldloc":
                    (Type[], int[]) source = op == "ldarg" ? (method.Arguments, args) : (method.Locals, locals);
                    Copy(source.Item1[instruction.Index], source.Item2[instruction.Index], "$sp", slots[n], "$sp", false, true);
                    break;
                case "ldarga":
                case "ldloca":
                    Emit($"addiu $t0,$sp,{(op == "ldarga" ? args : locals)[instruction.Index]}");
                    Save("$t0", n);
                    break;
                case "starg":
                case "stloc":
                    (Type[], int[]) dest = op == "starg" ? (method.Arguments, args) : (method.Locals, locals);
                    Copy(dest.Item1[instruction.Index], slots[n - 1], "$sp", dest.Item2[instruction.Index], "$sp", true, false);
                    break;
                case "ldsfld":
                case "ldsflda":
                case "stsfld":
                    FieldInfo staticField = instruction.Get<FieldInfo>();
                    string fieldSymbol = Abi.Symbol(staticField);
                    fields.Add(fieldSymbol);
                    Emit($"la $t0,{fieldSymbol}");
                    if (op == "ldsflda")
                    {
                        Save("$t0", n);
                    }
                    else if (op == "ldsfld")
                    {
                        Copy(staticField.FieldType, 0, "$t0", slots[n], "$sp", false, true);
                    }
                    else
                    {
                        Copy(staticField.FieldType, slots[n - 1], "$sp", 0, "$t0", true, false);
                    }

                    break;
                case "ldfld":
                case "ldflda":
                case "stfld":
                    FieldInfo field = instruction.Get<FieldInfo>();
                    int index = n - (op == "stfld" ? 2 : 1);
                    int offset = layout.Offset(field);
                    if (optimize && op == "ldfld" && !stack[index].IsByRef)
                    {
                        Copy(field.FieldType, slots[index] + offset, "$sp", slots[index], "$sp", false, true);
                        break;
                    }

                    if (stack[index].IsByRef)
                    {
                        Load("$t0", index);
                    }
                    else
                    {
                        Emit($"addiu $t0,$sp,{slots[index]}");
                    }

                    if (op == "ldflda")
                    {
                        Emit($"addiu $t0,$t0,{offset}");
                        Save("$t0", index);
                    }
                    else if (op == "ldfld")
                    {
                        Copy(field.FieldType, offset, "$t0", slots[index], "$sp", false, true);
                    }
                    else
                    {
                        Copy(field.FieldType, slots[n - 1], "$sp", offset, "$t0", true, false);
                    }

                    break;
                case "initobj":
                    Load("$t0", n - 1);
                    Clear(instruction.Get<Type>(), 0, "$t0");
                    break;
                case "newarr":
                    Load("$a0", n - 1);
                    Emit($"li $a1,{layout.Size(instruction.Get<Type>())}");
                    Helper("pvm_array");
                    Save("$v0", n - 1);
                    break;
                case "ldlen":
                    Load("$t0", n - 1);
                    CheckedLength();
                    Save("$t2", n - 1);
                    break;
                case "ldelema":
                    ElementAddress(n - 2, instruction.Get<Type>());
                    Save("$t0", n - 2);
                    break;
                case "br":
                    Branch($"b {Label(instruction.Index)}");
                    break;
                case "brtrue":
                case "brfalse":
                    string condition = WordOperand(n - 1, "$t0");
                    if (stack[^1] == I8)
                    {
                        Load("$t1", n - 1, 4);
                        Emit("or $t0,$t0,$t1");
                    }

                    Branch($"{(op == "brtrue" ? "bne" : "beq")} {condition},$zero,{Label(instruction.Index)}");
                    break;
                case "switch":
                    Switch(instruction, n - 1);
                    break;
                case "call":
                case "callvirt":
                    Call(Abi.Resolve(instruction.Get<MethodBase>()), n);
                    break;
                case "ret":
                    Return(n);
                    break;
                case "neg":
                case "not":
                    Unary(op, stack[^1], n - 1);
                    break;
                default:
                    if (IsBinary(op))
                    {
                        Binary(op, stack[n - 2], n - 2);
                    }
                    else if (IsCompare(op) || IsCompareBranch(op))
                    {
                        Compare(instruction, stack[n - 2], n - 2);
                    }
                    else if (op.StartsWith("conv.", StringComparison.Ordinal))
                    {
                        ConvertInteger(op, stack[^1], n - 1);
                    }
                    else if (IsLoadElement(op) || IsStoreElement(op))
                    {
                        bool store = IsStoreElement(op);
                        int array = n - (store ? 3 : 2);
                        Type element = MemoryType(instruction, ArrayElement(stack[array]));
                        ElementAddress(array, element);
                        if (store)
                        {
                            Copy(element, slots[n - 1], "$sp", 0, "$t0", true, false);
                        }
                        else
                        {
                            Copy(element, 0, "$t0", slots[array], "$sp", false, true);
                        }
                    }
                    else if (IsLoadIndirect(op) || IsStoreIndirect(op))
                    {
                        bool store = IsStoreIndirect(op);
                        int address = n - (store ? 2 : 1);
                        Type element = MemoryType(instruction, AddressElement(stack[address]));
                        Load("$t0", address);
                        if (store)
                        {
                            Copy(element, slots[n - 1], "$sp", 0, "$t0", true, false);
                        }
                        else
                        {
                            Copy(element, 0, "$t0", slots[address], "$sp", false, true);
                        }
                    }
                    else
                    {
                        throw new NotSupportedException($"emitter opcode {op}");
                    }

                    break;
            }
        }

        private void Helper(string name)
        {
            helpers.Add(name);
            Branch($"jal {name}");
        }

        private string IncomingWord(int word, string scratch)
        {
            if (word < Abi.RegisterArguments)
            {
                return ArgReg(word);
            }

            Emit($"lw {scratch},{frameSize + (word - Abi.RegisterArguments) * 4}($sp)");

            return scratch;
        }

        private string Label(int offset) => $".L{symbol}_{offset:x4}";

        private void Load(string register, int slot, int extra = 0)
        {
            if (registerSlots.TryGetValue(slots[slot] + extra, out string? cached))
            {
                Move(register, cached);
            }
            else
            {
                Emit($"lw {register},{slots[slot] + extra}($sp)");
            }
        }

        private void Move(string destination, string source)
        {
            if (destination != source)
            {
                Emit($"move {destination},{source}");
            }
        }

        private void Narrow(Type type, string register)
        {
            if (type == typeof(bool))
            {
                Emit($"sltu {register},$zero,{register}");
            }
            else if (type == typeof(byte))
            {
                Emit($"andi {register},{register},255");
            }
            else if (type == typeof(ushort) || type == typeof(char))
            {
                Emit($"andi {register},{register},65535");
            }
            else if (type == typeof(sbyte))
            {
                Emit($"seb {register},{register}");
            }
            else if (type == typeof(short))
            {
                Emit($"seh {register},{register}");
            }
        }

        private void OutgoingWord(int word, string reg)
        {
            if (word < Abi.RegisterArguments)
            {
                Emit($"move {ArgReg(word)},{reg}");
            }
            else
            {
                Emit($"sw {reg},{(word - Abi.RegisterArguments) * 4}($sp)");
            }
        }

        private string ResultRegister(int slot, string scratch) => registerSlots.GetValueOrDefault(slots[slot], scratch);

        private void Return(int depth)
        {
            if (returnType != typeof(void))
            {
                int index = depth - 1;
                if (resultAddress >= 0)
                {
                    Emit($"lw $v0,{resultAddress}($sp)");
                    Copy(returnType, slots[index], "$sp", 0, "$v0", true, false);
                }
                else
                {
                    Load("$v0", index);
                    if (layout.Size(returnType) > 4)
                    {
                        Load("$v1", index, 4);
                    }

                    Narrow(returnType, "$v0");
                }
            }

            Branch(frameSize == 0 && savedRa < 0 ? "jr $ra" : $"b {symbol}_return");
        }

        private void Save(string register, int slot, int extra = 0) => SaveWord(register, slots[slot] + extra, "$sp");

        private void SaveWord(string register, int offset, string address)
        {
            if (address == "$sp" && registerSlots.TryGetValue(offset, out string? cached))
            {
                Move(cached, register);
            }
            else
            {
                Emit($"sw {register},{offset}({address})");
            }
        }

        private void Shift64(string op)
        {
            string large = writer.Label();
            string done = writer.Label();
            Emit("andi $t2,$t2,63\nandi $t3,$t2,32");
            Branch($"bne $t3,$zero,{large}");
            Branch($"beq $t2,$zero,{done}");
            Emit("subu $t3,$zero,$t2");
            string right = op == "shr" ? "srav" : "srlv";
            if (op == "shl")
            {
                Emit("srlv $t4,$t0,$t3\nsllv $t0,$t0,$t2\nsllv $t1,$t1,$t2\nor $t1,$t1,$t4");
            }
            else
            {
                Emit($"sllv $t4,$t1,$t3\nsrlv $t0,$t0,$t2\n{right} $t1,$t1,$t2\nor $t0,$t0,$t4");
            }

            Branch($"b {done}");
            Emit($"{large}:");
            if (op == "shl")
            {
                Emit("sllv $t1,$t0,$t2\nmove $t0,$zero");
            }
            else
            {
                Emit($"{right} $t0,$t1,$t2\n{(op == "shr" ? "sra $t1,$t1,31" : "move $t1,$zero")}");
            }

            Emit($"{done}:");
        }

        private void StoreScalar(Type type, string register, int offset, string address)
        {
            if (address == "$sp" && registerSlots.TryGetValue(offset, out string? cached))
            {
                Move(cached, register);
                Narrow(type, cached);

                return;
            }

            string store = layout.Size(type) switch
            {
                1 => "sb",
                2 => "sh",
                _ => "sw"
            };
            Emit($"{store} {register},{offset}({address})");
        }

        private void Switch(Instruction instruction, int index)
        {
            int[] targets = instruction.Get<int[]>();
            if (targets.Length == 0)
            {
                return;
            }

            string table = writer.JumpTable(targets.Select(Label).ToArray());
            string fallback = writer.Label();
            Load("$t0", index);
            Emit($"li $t1,{targets.Length}\nsltu $t1,$t0,$t1");
            Branch($"beq $t1,$zero,{fallback}");
            Emit($"sll $t0,$t0,2\nla $t1,{table}\naddu $t0,$t0,$t1\nlw $t0,0($t0)");
            Branch("jr $t0");
            Emit($"{fallback}:");
        }

        private void Unary(string op, Type operand, int slot)
        {
            Load("$t0", slot);
            if (operand == I8)
            {
                Load("$t1", slot, 4);
                if (op == "neg")
                {
                    Emit("sltu $t2,$zero,$t0\nsubu $t1,$zero,$t1\nsubu $t1,$t1,$t2");
                }
                else
                {
                    Emit("nor $t1,$t1,$zero");
                }

                Save("$t1", slot, 4);
            }

            Emit(op == "neg" ? "subu $t0,$zero,$t0" : "nor $t0,$t0,$zero");
            Save("$t0", slot);
        }

        private string WordOperand(int slot, string scratch)
        {
            if (registerSlots.TryGetValue(slots[slot], out string? cached))
            {
                return cached;
            }

            Load(scratch, slot);

            return scratch;
        }

        #endregion

    }
}

