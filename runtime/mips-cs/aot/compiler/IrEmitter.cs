using System.Numerics;
using System.Reflection;

namespace ProLang.Mips.Aot
{
    internal sealed class IrEmitter(IrFunction function, AssemblyWriter writer, bool schedule, bool color, bool hot, bool platform = false)
    {

        #region Fields

        private IrAllocation allocation = null!;
        private string? bounds;
        private int callResult;
        private int copies;
        private List<string>? delayCandidates;
        private readonly List<(string Label, IrEdge Edge)> edges = [];
        private readonly HashSet<string> fields = new(StringComparer.Ordinal);
        private int frameBytes;
        private int[] frameSlots = [];
        private readonly HashSet<string> helpers = new(StringComparer.Ordinal);
        private CallLayout incoming = null!;
        private int[] incomingEdges = [];
        private readonly TypeLayout layout = function.Layout;
        private string? nullArray;
        private int primedStaticBlock = -1;
        private int resultAddress;
        private int returnAddress;
        private readonly List<(string Register, int Offset)> saved = [];
        private int spillBase;
        private readonly string symbol = Abi.Symbol(function.Method.Method);

        #endregion

        #region Properties

        internal IEnumerable<string> ExternalFields => fields;

        internal int FilledDelays { get; private set; }

        internal IEnumerable<string> Helpers => helpers;

        #endregion

        #region Internal Methods

        internal void Generate()
        {
            Type result = function.Method.Method.ReturnType;
            incoming = Abi.Locate(result, function.Method.Arguments, layout);
            IrNode[] nodes = function.Blocks.SelectMany(block => block.Nodes).ToArray();
            if (platform)
            {
                incomingEdges = new IrFlow(function).Incoming.Select(edges => edges.Count).ToArray();
            }

            CallTarget[] calls = nodes.Where(node => node.Op == "call").Select(node => Abi.Resolve((MethodBase)node.Data!)).ToArray();
            CallLayout[] layouts = calls.Select(call => Abi.Locate(call.Return, call.NativeArguments, layout)).ToArray();
            IrBlock[] order = IrAllocation.Order(function, schedule);
            CallLayout? leafArguments = platform && !nodes.Any(node => node.ReturningCall) &&
                incoming.Arguments.All(arg => arg.Words == 1 && !TypeLayout.Aggregate(arg.Type)) ? incoming : null;
            allocation = new IrAllocation(function, order, Words(incoming) > 4 || layouts.Any(call => Words(call) > 4), color, hot, leafArguments);
            int cursor = layouts.Select(call => call.StackBytes).DefaultIfEmpty(0).Max();
            copies = Reserve(calls.Select(call => call.Arguments.Where(TypeLayout.Aggregate)
                .Sum(type => TypeLayout.Align(layout.Size(type), 8))).DefaultIfEmpty(0).Max(), 8);
            callResult = Reserve(calls.Where(call => TypeLayout.Aggregate(call.Return) && layout.Size(call.Return) > 8)
                .Select(call => layout.Size(call.Return)).DefaultIfEmpty(0).Max(), 8);
            spillBase = Reserve(allocation.SpillBytes, 4);
            frameSlots = function.FrameTypes.Select(type => Reserve(layout.Size(type), layout.Alignment(type))).ToArray();
            resultAddress = incoming.IndirectReturn ? Reserve(4, 4) : -1;
            bool returningCall = hot ? nodes.Any(node => node.ReturningCall) :
                calls.Length > 0 || nodes.Any(node => node.Op == "alloc");
            returnAddress = returningCall ? Reserve(4, 4) : -1;
            foreach (string register in allocation.Saved)
            {
                saved.Add((register, Reserve(4, 4)));
            }

            frameBytes = TypeLayout.Align(cursor, 8);
            if (frameBytes + incoming.StackBytes > short.MaxValue)
            {
                throw new NotSupportedException($"IR frame too large: {frameBytes}");
            }

            writer.Function(symbol);
            if (frameBytes > 0)
            {
                Emit($"addiu $sp,$sp,-{frameBytes}");
            }

            if (returnAddress >= 0)
            {
                Emit($"sw $ra,{returnAddress}($sp)");
            }

            if (resultAddress >= 0)
            {
                Emit($"sw $a0,{resultAddress}($sp)");
            }

            foreach ((string register, int offset) in saved)
            {
                Emit($"sw {register},{offset}($sp)");
            }

            for (int index = 0; index < order.Length; index++)
            {
                IrBlock block = order[index];
                Emit($"{Label(block.Id)}: # IR from IL_{block.IlOffset:x4}");
                for (int i = 0; i < block.Nodes.Count; i++)
                {
                    IrNode node = block.Nodes[i];
                    string? delay = platform && node.Op is "nonnull" or "bounds" && i + 1 < block.Nodes.Count
                        ? NonTrappingDelay(block.Nodes[i + 1]) : null;
                    EmitNode(node, delay, i == 0 && primedStaticBlock == block.Id);
                    if (delay is not null)
                    {
                        i++;
                    }
                }

                EmitEnd(block.End, index + 1 < order.Length ? order[index + 1].Id : -1);
            }

            foreach ((string label, IrEdge edge) in edges)
            {
                Emit($"{label}:");
                Jump(edge, -1);
            }

            if (nullArray is not null)
            {
                Failure(nullArray, "null array");
            }

            if (bounds is not null)
            {
                Failure(bounds, "array index out of bounds");
            }

            if (frameBytes > 0)
            {
                Emit($"{symbol}_return:");
                foreach ((string register, int offset) in saved)
                {
                    Emit($"lw {register},{offset}($sp)");
                }

                if (returnAddress >= 0)
                {
                    Emit($"lw $ra,{returnAddress}($sp)");
                }

                Emit($"jr $ra\naddiu $sp,$sp,{frameBytes}");
            }

            writer.EndFunction(symbol);

            int Reserve(int bytes, int alignment)
            {
                if (bytes == 0)
                {
                    return cursor;
                }

                int offset = TypeLayout.Align(cursor, alignment);
                cursor = offset + bytes;

                return offset;
            }
        }

        #endregion

        #region Private Methods

        private string ArgumentRegister(int word) => platform && word < 4 ? "$a" + word : "$" + (word + 4);

        private void Arithmetic(IrNode node, string destination)
        {
            string op = node.Op;
            string x = Read(node.Inputs[0], "$t8");
            if (node.Inputs.Length == 1)
            {
                Emit(op switch
                {
                    "neg" => $"subu {destination},$zero,{x}",
                    "not" => $"nor {destination},{x},$zero",
                    "bool" => $"sltu {destination},$zero,{x}",
                    "conv.i1" => $"seb {destination},{x}",
                    "conv.i2" => $"seh {destination},{x}",
                    "conv.u1" => $"andi {destination},{x},255",
                    "conv.u2" => $"andi {destination},{x},65535",
                    _ => throw new NotSupportedException($"IR unary {op}")
                });

                return;
            }

            if (Home(node.Inputs[1]).Constant is int literal)
            {
                if (platform && op == "mul" && literal > 0)
                {
                    int shift = BitOperations.TrailingZeroCount((uint)literal);
                    int odd = literal >> shift;
                    if (odd > 1 && BitOperations.IsPow2((uint)(odd - 1)))
                    {
                        int high = BitOperations.TrailingZeroCount((uint)(odd - 1));
                        Emit($"sll $v1,{x},{high}\naddu {destination},{x},$v1");
                        if (shift != 0)
                        {
                            Emit($"sll {destination},{destination},{shift}");
                        }

                        return;
                    }
                }

                string? immediate = op switch
                {
                    "add" when literal is >= short.MinValue and <= short.MaxValue => $"addiu {destination},{x},{literal}",
                    "sub" when literal is >= -short.MaxValue and <= -(int)short.MinValue => $"addiu {destination},{x},{-literal}",
                    "and" or "or" or "xor" when literal is >= 0 and <= ushort.MaxValue => $"{op}i {destination},{x},{literal}",
                    "shl" => $"sll {destination},{x},{literal & 31}",
                    "shr" => $"sra {destination},{x},{literal & 31}",
                    "shr.un" => $"srl {destination},{x},{literal & 31}",
                    "mul" when literal > 0 && BitOperations.IsPow2((uint)literal) =>
                        $"sll {destination},{x},{BitOperations.TrailingZeroCount((uint)literal)}",
                    _ => null
                };
                if (immediate is not null)
                {
                    Emit(immediate);

                    return;
                }
            }

            string y = Read(node.Inputs[1], "$t9");
            Emit(op switch
            {
                "add" => $"addu {destination},{x},{y}",
                "sub" => $"subu {destination},{x},{y}",
                "mul" => $"mult {x},{y}\nmflo {destination}",
                "and" or "or" or "xor" => $"{op} {destination},{x},{y}",
                "shl" => $"sllv {destination},{x},{y}",
                "shr" => $"srav {destination},{x},{y}",
                "shr.un" => $"srlv {destination},{x},{y}",
                "div" => $"div $zero,{x},{y}\nmflo {destination}",
                "div.un" => $"divu $zero,{x},{y}\nmflo {destination}",
                "rem" => $"div $zero,{x},{y}\nmfhi {destination}",
                "rem.un" => $"divu $zero,{x},{y}\nmfhi {destination}",
                "ceq" => $"xor {destination},{x},{y}\nsltiu {destination},{destination},1",
                "clt" => $"slt {destination},{x},{y}",
                "clt.un" => $"sltu {destination},{x},{y}",
                "cgt" => $"slt {destination},{y},{x}",
                "cgt.un" => $"sltu {destination},{y},{x}",
                _ => throw new NotSupportedException($"IR binary {op}")
            });
        }

        private void Call(IrNode node)
        {
            CallTarget target = Abi.Resolve((MethodBase)node.Data!);
            if (target.Intrinsic is { Operation: "call2" })
            {
                Move("$t9", Read(node.Inputs[0], "$t8"));
                Move("$a0", Read(node.Inputs[1], "$t8"));
                Move("$a1", Read(node.Inputs[2], "$t8"));
                writer.Branch("jalr $t9");

                return;
            }

            if (target.Intrinsic is { } intrinsic)
            {
                throw new NotSupportedException($"IR PSP intrinsic {intrinsic.Operation}");
            }

            CallLayout call = Abi.Locate(target.Return, target.NativeArguments, layout);
            if (hot)
            {
                delayCandidates = [];
            }

            if (call.IndirectReturn)
            {
                Emit($"addiu $a0,$sp,{callResult}");
            }

            int word = 0;
            int copyOffset = copies;
            for (int i = 0; i < target.Arguments.Length; i++)
            {
                ArgumentLocation arg = call.Arguments[i];
                int size = function.Words(arg.Type);
                if (TypeLayout.Aggregate(arg.Type))
                {
                    for (int lane = 0; lane < size; lane++)
                    {
                        Emit($"sw {Read(node.Inputs[word + lane], "$t8")},{copyOffset + lane * 4}($sp)");
                    }

                    Emit($"addiu $t8,$sp,{copyOffset}");
                    Outgoing(arg.FirstWord, "$t8");
                    copyOffset += TypeLayout.Align(layout.Size(arg.Type), 8);
                }
                else
                {
                    for (int lane = 0; lane < size; lane++)
                    {
                        Outgoing(arg.FirstWord + lane, Read(node.Inputs[word + lane], "$t8"));
                    }
                }

                word += size;
            }

            if (target.Bridge is { } bridge)
            {
                for (int i = 0; i < bridge.ExtraArguments.Length; i++)
                {
                    BridgeArgument extra = bridge.ExtraArguments[i];
                    ArgumentLocation arg = call.Arguments[target.Arguments.Length + i];
                    fields.Add(extra.StaticField);
                    Emit($"la $t9,{extra.StaticField}");
                    for (int lane = 0; lane < arg.Words; lane++)
                    {
                        Emit($"lw $t8,{lane * 4}($t9)");
                        Outgoing(arg.FirstWord + lane, "$t8");
                    }
                }
            }

            CallSymbol(target.Symbol, target.Bridge is not null, FinishDelayCandidates());
            for (int i = 0; i < node.Results.Length; i++)
            {
                if (call.IndirectReturn)
                {
                    Emit($"lw $t8,{callResult + i * 4}($sp)");
                    Write(node.Results[i], "$t8");
                }
                else
                {
                    Write(node.Results[i], "$v" + i);
                }
            }
        }

        private void CallSymbol(string name, bool host, string? delay = null)
        {
            if (host)
            {
                helpers.Add(name);
            }

            DelayedBranch($"jal {name}", delay);
        }

        private List<string> Copies(IrEdge edge)
        {
            List<int> parameters = function.Blocks[edge.Target].Parameters;
            List<(IrHome Source, IrHome Target)> pending = edge.Values.Select((id, p) => (Source: Home(id), Target: Home(parameters[p])))
                .Where(move => move.Source != move.Target).ToList();
            List<string> result = new List<string>();
            while (pending.Count > 0)
            {
                int safe = pending.FindIndex(move => pending.All(other => other.Source != move.Target));
                if (safe < 0)
                {
                    IrHome source = pending[0].Source;
                    IrHome scratch = new IrHome("$t9", 0);
                    Append(source, scratch);
                    for (int i = 0; i < pending.Count; i++)
                    {
                        if (pending[i].Source == source)
                        {
                            pending[i] = (scratch, pending[i].Target);
                        }
                    }

                    continue;
                }

                (IrHome Source, IrHome Target) move = pending[safe];
                pending.RemoveAt(safe);
                Append(move.Source, move.Target);
            }

            return result;

            void Append(IrHome source, IrHome target)
            {
                string transfer = target.Register ?? "$t8";
                if (source.Register is { } from)
                {
                    transfer = from;
                }
                else if (source.Constant is int constant)
                {
                    if (constant == 0)
                    {
                        transfer = "$zero";
                    }
                    else
                    {
                        result.Add($"li {transfer},{constant}");
                    }
                }
                else
                {
                    result.Add($"lw {transfer},{spillBase + source.Offset}($sp)");
                }

                if (target.Register is { } destination)
                {
                    if (destination != transfer)
                    {
                        result.Add($"move {destination},{transfer}");
                    }
                }
                else
                {
                    result.Add($"sw {transfer},{spillBase + target.Offset}($sp)");
                }
            }
        }

        private void DelayedBranch(string instruction, string? delay)
        {
            if (delay is null)
            {
                writer.Branch(instruction);
            }
            else
            {
                Emit($"{instruction}\n{delay}");
                FilledDelays++;
            }
        }

        private string EdgeLabel(IrEdge edge)
        {
            if (Copies(edge).Count == 0)
            {
                return Label(edge.Target);
            }

            string label = writer.Label();
            edges.Add((label, edge));

            return label;
        }

        private void Emit(string line)
        {
            if (delayCandidates is { } lines)
            {
                lines.Add(line);
            }
            else
            {
                writer.Emit(line);
            }
        }

        private void EmitEnd(IrEnd end, int next)
        {
            switch (end.Op)
            {
                case "trap":
                    Emit("break 0");
                    return;
                case "ret":
                    if (hot)
                    {
                        delayCandidates = [];
                    }

                    if (incoming.IndirectReturn)
                    {
                        Emit($"lw $v0,{resultAddress}($sp)");
                        for (int lane = 0; lane < end.Inputs.Length; lane++)
                        {
                            Emit($"sw {Read(end.Inputs[lane], "$t8")},{lane * 4}($v0)");
                        }
                    }
                    else
                    {
                        for (int lane = 0; lane < end.Inputs.Length; lane++)
                        {
                            Move("$v" + lane, Read(end.Inputs[lane], "$t8"));
                        }

                        Narrow(function.Method.Method.ReturnType);
                    }

                    DelayedBranch(frameBytes == 0 ? "jr $ra" : $"b {symbol}_return", FinishDelayCandidates());
                    return;
                case "jump":
                    Jump(end.Edges[0], next);
                    return;
                case "switch":
                    IrEdge[] cases = end.Edges[..^1];
                    if (cases.Length == 0)
                    {
                        Jump(end.Edges[^1], next);
                        return;
                    }

                    string index = Read(end.Inputs[0], "$t8");
                    Emit($"li $t9,{cases.Length}\nsltu $v1,{index},$t9");
                    string defaultTarget = EdgeLabel(end.Edges[^1]);
                    DelayedBranch($"beq $v1,$zero,{defaultTarget}", hot ? $"sll $v1,{index},2" : null);
                    if (!hot)
                    {
                        Emit($"sll $v1,{index},2");
                    }

                    Emit($"la $t9,{writer.JumpTable(cases.Select(EdgeLabel).ToArray())}\naddu $t9,$t9,$v1\nlw $t9,0($t9)");
                    writer.Branch("jr $t9");
                    return;
            }

            bool invert = schedule && end.Edges[0].Target == next && end.Edges[1].Target != next;
            IrEdge taken = end.Edges[invert ? 1 : 0];
            IrEdge fallthrough = end.Edges[invert ? 0 : 1];
            string target = EdgeLabel(taken);
            string? delay = StaticBaseDelay(fallthrough, next);
            string x = Read(end.Inputs[0], "$t8");
            string y = end.Inputs.Length == 2 ? Read(end.Inputs[1], "$t9") : "$zero";
            if (end.Op is "brtrue" or "brfalse" or "beq" or "bne.un")
            {
                bool equality = end.Op is "beq" or "brfalse";
                DelayedBranch($"{(equality != invert ? "beq" : "bne")} {x},{y},{target}", delay);
            }
            else if (platform && y == "$zero" && end.Op is "bgt" or "bge" or "blt" or "ble")
            {
                string op = invert ? end.Op switch
                {
                    "bgt" => "ble",
                    "bge" => "blt",
                    "blt" => "bge",
                    _ => "bgt"
                } : end.Op;
                DelayedBranch($"{op}z {x},{target}", delay);
            }
            else
            {
                bool unsigned = end.Op.EndsWith(".un", StringComparison.Ordinal);
                string op = unsigned ? end.Op[..^3] : end.Op;
                bool swap = op is "bgt" or "ble";
                bool zero = op is "bge" or "ble";
                Emit($"{(unsigned ? "sltu" : "slt")} $v1,{(swap ? y : x)},{(swap ? x : y)}");
                DelayedBranch($"{(zero != invert ? "beq" : "bne")} $v1,$zero,{target}", delay);
            }

            Jump(fallthrough, next);
        }

        private void EmitNode(IrNode node, string? delay, bool staticBaseReady)
        {
            int result = node.Results.Length > 0 ? node.Results[0] : -1;
            string destination = result >= 0 ? Home(result).Register ?? "$v0" : "$v0";
            switch (node.Op)
            {
                case "argument":
                    ArgumentLocation arg = incoming.Arguments[node.Immediate];
                    if (TypeLayout.Aggregate(arg.Type))
                    {
                        string pointer = ReadIncoming(arg.FirstWord, "$t9");
                        for (int l = 0; l < node.Results.Length; l++)
                        {
                            Emit($"lw $t8,{l * 4}({pointer})");
                            Write(node.Results[l], "$t8");
                        }
                    }
                    else
                    {
                        for (int l = 0; l < node.Results.Length; l++)
                        {
                            Write(node.Results[l], ReadIncoming(arg.FirstWord + l, "$t8"));
                        }
                    }

                    return;
                case "frame":
                    Emit($"addiu {destination},$sp,{frameSlots[node.Immediate]}");
                    break;
                case "string":
                    Emit($"la {destination},{writer.String((string)node.Data!)}");
                    break;
                case "symbol":
                    Emit($"la {destination},{(string)node.Data!}");
                    break;
                case "static":
                    string field = Abi.Symbol((FieldInfo)node.Data!);
                    fields.Add(field);
                    Emit($"la {destination},{field}");
                    break;
                case "loadStatic":
                case "storeStatic":
                    bool write = node.Op == "storeStatic";
                    IrStaticMemory memory = (IrStaticMemory)node.Data!;
                    fields.Add(Abi.Symbol(memory.Field));
                    string operand = StaticOperand(node);
                    string register = write ? Read(node.Inputs[0], "$t9") : destination;
                    if (!staticBaseReady)
                    {
                        Emit($"lui $t8,%hi({operand})");
                    }

                    Emit($"{MemoryOp(memory.Type, write)} {register},%lo({operand})($t8)");
                    if (write)
                    {
                        return;
                    }

                    break;
                case "load":
                    Emit($"{MemoryOp((Type)node.Data!, false)} {destination},{node.Immediate}({Read(node.Inputs[0], "$t8")})");
                    break;
                case "store":
                    string pointerRegister = Read(node.Inputs[0], "$t8");
                    string stored = Read(node.Inputs[1], "$t9");
                    Emit($"{MemoryOp((Type)node.Data!, true)} {stored},{node.Immediate}({pointerRegister})");
                    return;
                case "storeFloat":
                    string address = Read(node.Inputs[0], "$t8");
                    string integer = Read(node.Inputs[1], "$t9");
                    Emit($"mtc1 {integer},$f0\ncvt.s.w $f0,$f0\nswc1 $f0,{node.Immediate}({address})");
                    return;
                case "nonnull":
                    DelayedBranch($"beq {Read(node.Inputs[0], "$t8")},$zero,{nullArray ??= writer.Label()}", delay);
                    return;
                case "length":
                    string array = Read(node.Inputs[0], "$t8");
                    writer.Branch($"beq {array},$zero,{nullArray ??= writer.Label()}");
                    Emit($"lw {destination},{Abi.ArrayLengthOffset}({array})");
                    break;
                case "bounds":
                    string index = Read(node.Inputs[0], "$t8");
                    string length = Read(node.Inputs[1], "$t9");
                    Emit($"sltu $v0,{index},{length}");
                    DelayedBranch($"beq $v0,$zero,{bounds ??= writer.Label()}", delay);
                    return;
                case "alloc":
                    Move("$a0", Read(node.Inputs[0], "$t8"));
                    Emit($"li $a1,{layout.Size((Type)node.Data!)}");
                    CallSymbol("pvm_array", true);
                    Write(result, "$v0");
                    return;
                case "call":
                    Call(node);
                    return;
                default:
                    Arithmetic(node, destination);
                    break;
            }

            Write(result, destination);
        }

        private void Failure(string label, string diagnostic)
        {
            Emit($"{label}:\nla $a0,{writer.String(diagnostic)}");
            CallSymbol("Host_Fail", true);
            Emit("break 0");
        }

        private string? FinishDelayCandidates()
        {
            if (delayCandidates is not { } lines)
            {
                return null;
            }

            delayCandidates = null;
            if (lines.Count == 0)
            {
                return null;
            }

            string last = lines[^1];
            bool eligible = !last.Contains('\n') && last.Split(' ')[0] is
                "move" or "lw" or "sw" or "addiu" or "andi" or "seb" or "seh" or "sltu";
            foreach (string line in lines.Take(eligible ? lines.Count - 1 : lines.Count))
            {
                Emit(line);
            }

            return eligible ? last : null;
        }

        private IrHome Home(int id) => allocation.Homes[id];

        private void Jump(IrEdge edge, int next)
        {
            List<string> copiesForEdge = Copies(edge);
            if (edge.Target != next && schedule && copiesForEdge.Count > 0 &&
                copiesForEdge[^1].Split(' ')[0] is "move" or "lw" or "sw")
            {
                foreach (string line in copiesForEdge.SkipLast(1))
                {
                    Emit(line);
                }

                Emit($"b {Label(edge.Target)}\n{copiesForEdge[^1]}");
                FilledDelays++;

                return;
            }

            foreach (string line in copiesForEdge)
            {
                Emit(line);
            }

            if (edge.Target != next)
            {
                writer.Branch($"b {Label(edge.Target)}");
            }
        }

        private string Label(int block) => $".L{symbol}_IR{block}";

        private string MemoryOp(Type type, bool store) => layout.Size(type) switch
        {
            1 => store ? "sb" : type == typeof(sbyte) ? "lb" : "lbu",
            2 => store ? "sh" : type == typeof(short) ? "lh" : "lhu",
            4 => store ? "sw" : "lw",
            _ => throw new NotSupportedException($"IR memory lane {type}")
        };

        private void Move(string target, string source)
        {
            if (target != source)
            {
                Emit($"move {target},{source}");
            }
        }

        private void Narrow(Type type)
        {
            string? op = Type.GetTypeCode(type) switch
            {
                TypeCode.Boolean => "sltu $v0,$zero,$v0",
                TypeCode.SByte => "seb $v0,$v0",
                TypeCode.Byte => "andi $v0,$v0,255",
                TypeCode.Int16 => "seh $v0,$v0",
                TypeCode.UInt16 or TypeCode.Char => "andi $v0,$v0,65535",
                _ => null
            };
            if (op is not null)
            {
                Emit(op);
            }
        }

        private string? NonTrappingDelay(IrNode node)
        {
            if (node.Op is not ("add" or "mul") || Home(node.Results[0]).Register is not { } destination ||
                Home(node.Inputs[0]).Register is not { } source || Home(node.Inputs[1]).Constant is not int literal)
            {
                return null;
            }

            return node.Op switch
            {
                "add" when literal is >= short.MinValue and <= short.MaxValue => $"addiu {destination},{source},{literal}",
                "mul" when literal > 0 && BitOperations.IsPow2((uint)literal) =>
                    $"sll {destination},{source},{BitOperations.TrailingZeroCount((uint)literal)}",
                _ => null
            };
        }

        private void Outgoing(int word, string register)
        {
            if (word < Abi.RegisterArguments)
            {
                Move(ArgumentRegister(word), register);
            }
            else
            {
                Emit($"sw {register},{4 * (word - Abi.RegisterArguments)}($sp)");
            }
        }

        private string Read(int id, string scratch)
        {
            IrHome home = Home(id);
            if (home.Register is { } register)
            {
                return register;
            }

            if (home.Constant == 0)
            {
                return "$zero";
            }

            if (home.Constant is int value)
            {
                Emit($"li {scratch},{value}");
            }
            else
            {
                Emit($"lw {scratch},{spillBase + home.Offset}($sp)");
            }

            return scratch;
        }

        private string ReadIncoming(int word, string scratch)
        {
            if (word < Abi.RegisterArguments)
            {
                return ArgumentRegister(word);
            }

            Emit($"lw {scratch},{frameBytes + 4 * (word - Abi.RegisterArguments)}($sp)");

            return scratch;
        }

        private string? StaticBaseDelay(IrEdge fallthrough, int next)
        {
            // $t8 is scratch on either edge. Only omit the original lui if
            // this branch is the load block's single way in.
            if (!platform || next < 0 || fallthrough.Target != next || incomingEdges[next] != 1 ||
                Copies(fallthrough).Count != 0 || function.Blocks[next].Nodes.FirstOrDefault() is not { Op: "loadStatic" } load)
            {
                return null;
            }

            primedStaticBlock = next;

            return $"lui $t8,%hi({StaticOperand(load)})";
        }

        private static string StaticOperand(IrNode node)
        {
            string symbol = Abi.Symbol(((IrStaticMemory)node.Data!).Field);

            return node.Immediate switch
            {
                > 0 => $"{symbol}+{node.Immediate}",
                < 0 => $"{symbol}{node.Immediate}",
                _ => symbol
            };
        }

        private static int Words(CallLayout call) =>
            call.Arguments.Select(arg => arg.FirstWord + arg.Words).DefaultIfEmpty(0).Max();

        private void Write(int id, string source)
        {
            IrHome home = Home(id);
            if (home.Register is { } register)
            {
                Move(register, source);
            }
            else
            {
                Emit($"sw {source},{spillBase + home.Offset}($sp)");
            }
        }

        #endregion

    }
}

