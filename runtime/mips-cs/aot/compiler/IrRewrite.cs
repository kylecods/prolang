using System.Reflection;

internal sealed class IrFlow(IrFunction function)
{
    internal IrBlock[] Blocks { get; } = function.Blocks.ToArray();
    internal List<(int From, IrEdge Edge)>[] Incoming { get; } = BuildIncoming(function);

    private static List<(int, IrEdge)>[] BuildIncoming(IrFunction function)
    {
        var incoming = function.Blocks.Select(_ => new List<(int, IrEdge)>()).ToArray();
        foreach (var block in function.Blocks)
            foreach (var edge in block.End.Edges)
                incoming[edge.Target].Add((block.Id, edge));
        return incoming;
    }

    internal HashSet<int>[] Dominators()
    {
        var all = Blocks.Select(b => b.Id).ToHashSet();
        var sets = Blocks.Select(b => b.Id == 0 ? new HashSet<int> { 0 } : new HashSet<int>(all)).ToArray();
        bool changed;
        do
        {
            changed = false;
            foreach (var block in Blocks.Skip(1))
            {
                int id = block.Id;
                var next = new HashSet<int>(all);
                foreach (var (from, _) in Incoming[id])
                    next.IntersectWith(sets[from]);
                next.Add(id);
                if (sets[id].SetEquals(next)) continue;
                sets[id] = next;
                changed = true;
            }
        } while (changed);
        return sets;
    }

    internal void Check(IrFunction function)
    {
        var definitions = new Dictionary<int, (int Block, int Node)>();
        foreach (var (id, _) in function.Constants) definitions.Add(id, (-1, -1));
        foreach (var block in Blocks)
        {
            foreach (int parameter in block.Parameters) definitions.Add(parameter, (block.Id, -1));
            for (int n = 0; n < block.Nodes.Count; n++)
                foreach (int result in block.Nodes[n].Results)
                    definitions.Add(result, (block.Id, n));
            foreach (var edge in block.End.Edges)
                if (edge.Values.Length != Blocks[edge.Target].Parameters.Count)
                    throw new InvalidOperationException($"IR edge {block.Id}->{edge.Target} arity mismatch");
        }

        var dom = Dominators();
        foreach (var block in Blocks)
        {
            for (int n = 0; n < block.Nodes.Count; n++)
                foreach (int input in block.Nodes[n].Inputs) CheckUse(input, block.Id, n);
            foreach (int input in block.End.Inputs.Concat(block.End.Edges.SelectMany(edge => edge.Values)))
                CheckUse(input, block.Id, block.Nodes.Count);
        }

        void CheckUse(int id, int block, int node)
        {
            if (!definitions.TryGetValue(id, out var def) ||
                (def.Block == block ? def.Node >= node : def.Block >= 0 && !dom[block].Contains(def.Block)))
                throw new InvalidOperationException($"IR value {id} does not dominate {block}:{node}");
        }
    }
}

internal sealed class HotInlining(IlReader reader, StackVerifier verifier, TypeLayout layout, HashSet<MethodInfo> compiled, bool expand, bool fuseLoop)
{
    // Calls per interpreter frame in M3a. Limit replication even for a very hot callee.
    private static readonly Dictionary<string, int> CallsPerFrame = new()
    {
        ["Arithmetic_ExpectInt32"] = 26060, ["Arithmetic_MakeInt32"] = 20953,
        ["Objects_RequireHandle"] = 6271, ["Arithmetic_IsTruthy"] = 2318,
    };
    // Charge and CollectIfNeeded were already inlined by the M3a template.
    // The profile's parent blocks give their execution frequencies.
    private static readonly Dictionary<string, int> LoopCallsPerFrame = new()
    {
        ["Interpreter_Charge"] = 63283, ["Heap_CollectIfNeeded"] = 57110,
        ["Arithmetic_Binary"] = 9454, ["Objects_RequireArrayHandleInBounds"] = 3162,
        ["Objects_Deref"] = 2955,
    };
    private readonly Dictionary<MethodInfo, IrFunction> cache = new();
    internal int Sites { get; private set; }

    // The platform's JIT trampolines inline the portable checks while the
    // five hot classes still get their standalone definitions from GCC.
    private static bool JitValidation(MethodInfo caller, MethodInfo target) =>
        PspInterop.PlatformType(caller.DeclaringType!) && caller.DeclaringType!.Name == "Code" &&
        (Abi.Symbol(caller), Abi.Symbol(target)) is ("pvm_array_element", "Objects_ValidateArray")
            or ("pvm_field_element", "Objects_ValidateField");

    internal void Inline(IrFunction caller)
    {
        int budget = expand ? 600 : 192;
        var pending = new Queue<IrBlock>(caller.Blocks);
        while (budget > 0 && pending.TryDequeue(out var block))
        {
            for (int i = 0; i < block.Nodes.Count; i++)
            {
                var call = block.Nodes[i];
                if (call.Op != "call" || call.Data is not MethodInfo target || target == caller.Method.Method ||
                    !compiled.Contains(target) && !JitValidation(caller.Method.Method, target))
                    continue;
                string symbol = Abi.Symbol(target);
                int callsPerFrame = CallsPerFrame.GetValueOrDefault(symbol);
                if (expand) callsPerFrame += LoopCallsPerFrame.GetValueOrDefault(symbol);
                // The cube calls ExecuteResolved once for almost every iteration of
                // Invoke's loop. Test removing its frame setup even though this body
                // exceeds the normal size limit.
                bool fuse = fuseLoop && symbol == "Interpreter_ExecuteResolved" &&
                    Abi.Symbol(caller.Method.Method) == "Interpreter_Invoke";
                bool platformInline = PspInterop.Inline(target) || JitValidation(caller.Method.Method, target);
                if (!fuse && !platformInline && callsPerFrame == 0) continue;
                if (!cache.TryGetValue(target, out var callee))
                {
                    var body = reader.Read(target);
                    callee = HotIr.Lower(body, verifier.Verify(body), layout, fuse);
                    if (fuse) Inline(callee);
                    IrRewrite.Run(callee);
                    cache.Add(target, callee);
                }
                int size = callee.Blocks.Sum(piece => piece.Nodes.Count + 1);
                if (!fuse && (callee.FrameTypes.Count != 0 || size > budget || !platformInline && size * (expand ? 50 : 100) > callsPerFrame))
                    continue;
                int frameBase = caller.FrameTypes.Count;
                caller.FrameTypes.AddRange(callee.FrameTypes);
                if (!fuse) budget -= size;
                Sites++;

                var continuation = caller.Block(block.IlOffset);
                continuation.Parameters.AddRange(call.Results);
                continuation.Nodes = block.Nodes.Skip(i + 1).ToList();
                continuation.End = block.End;
                block.Nodes = block.Nodes.Take(i).ToList();

                var mapped = callee.Constants.ToDictionary(pair => pair.Key, pair => caller.Constant(pair.Value));
                var argumentOffsets = target.GetParameters().Select(parameter => caller.Words(parameter.ParameterType)).ToArray();
                var copies = callee.Blocks.ToDictionary(piece => piece.Id, piece => caller.Block(piece.IlOffset));
                foreach (var piece in callee.Blocks)
                {
                    foreach (int parameter in piece.Parameters)
                        mapped.Add(parameter, caller.Value());
                    foreach (var node in piece.Nodes)
                    {
                        if (node.Op == "argument")
                        {
                            int at = argumentOffsets.Take(node.Immediate).Sum();
                            for (int lane = 0; lane < node.Results.Length; lane++)
                                mapped.Add(node.Results[lane], call.Inputs[at + lane]);
                        }
                        else
                            foreach (int result in node.Results) mapped.Add(result, caller.Value());
                    }
                }
                foreach (var piece in callee.Blocks)
                {
                    var copy = copies[piece.Id];
                    copy.Parameters.AddRange(Map(piece.Parameters));
                    copy.Nodes = piece.Nodes.Where(node => node.Op != "argument").Select(node =>
                        node with
                        {
                            Inputs = Map(node.Inputs), Results = Map(node.Results),
                            Immediate = node.Op == "frame" ? node.Immediate + frameBase : node.Immediate
                        }).ToList();
                    copy.End = piece.End.Op == "ret"
                        ? new IrEnd("jump", [], [new IrEdge(continuation.Id, Map(piece.End.Inputs))])
                        : new IrEnd(piece.End.Op, Map(piece.End.Inputs),
                            piece.End.Edges.Select(edge => new IrEdge(copies[edge.Target].Id, Map(edge.Values))).ToArray());
                }
                block.End = new IrEnd("jump", [], [new IrEdge(copies[0].Id, [])]);
                pending.Enqueue(continuation);
                break;

                int[] Map(IEnumerable<int> ids) => ids.Select(id => mapped[id]).ToArray();
            }
        }
    }
}

internal static class IrRewrite
{
    private static void RemoveFailureSuccessors(IrFunction function)
    {
        bool changed = false;
        foreach (var block in function.Blocks)
        {
            int trap = block.Nodes.FindIndex(node => node.Op == "call" && !node.ReturningCall);
            if (trap < 0) continue;
            var failure = block.Nodes[trap];
            block.Nodes.RemoveRange(trap, block.Nodes.Count - trap);
            block.Nodes.Add(failure with { Results = [] });
            block.End = new IrEnd("trap", [], []);
            changed = true;
        }
        if (!changed) return;
        var reachable = new HashSet<int>();
        var pending = new Stack<int>();
        pending.Push(0);
        while (pending.TryPop(out int id))
        {
            if (!reachable.Add(id)) continue;
            foreach (var edge in function.Blocks[id].End.Edges) pending.Push(edge.Target);
        }
        var live = function.Blocks.Where(block => reachable.Contains(block.Id)).ToArray();
        var ids = live.Select((block, index) => (block.Id, index)).ToDictionary(item => item.Id, item => item.index);
        function.Blocks.Clear();
        foreach (var previous in live)
        {
            var block = function.Block(previous.IlOffset);
            block.Parameters.AddRange(previous.Parameters);
            block.Nodes = previous.Nodes;
            block.End = previous.End with
            {
                Edges = previous.End.Edges.Select(edge => edge with { Target = ids[edge.Target] }).ToArray()
            };
        }
    }

    private sealed record Key(string Op, int First, int Second, object? Data, int Immediate);

    internal static int Run(IrFunction function, bool separateNullChecks = false, bool terminalFailures = false)
    {
        if (terminalFailures) RemoveFailureSuccessors(function);
        if (separateNullChecks)
        {
            // A successful check is a fact about these immutable SSA operands.
            // The header load itself is still subject to memory invalidation.
            foreach (var block in function.Blocks)
                block.Nodes = block.Nodes.SelectMany(node => node.Op == "length"
                    ? new[] { new IrNode("nonnull", [], node.Inputs),
                        node with { Op = "load", Data = typeof(int), Immediate = Abi.ArrayLengthOffset } }
                    : [node]).ToList();
        }
        var graph = new IrFlow(function);
        graph.Check(function);
        int[] parent = Enumerable.Range(0, function.ValueCount).ToArray();
        int removedChecks = 0;
        FoldParameters();

        var sets = graph.Dominators();
        var pure = new Dictionary<Key, int[]>[graph.Blocks.Length];
        var memory = new Dictionary<Key, int[]>[graph.Blocks.Length];
        foreach (var block in graph.Blocks.OrderBy(piece => sets[piece.Id].Count))
        {
            int id = block.Id;
            int dominating = sets[id].Where(other => other != id).OrderByDescending(other => sets[other].Count)
                .DefaultIfEmpty(-1).First();
            var stable = pure[id] = dominating >= 0 ? new(pure[dominating]) : [];
            var predecessor = graph.Incoming[id];
            var available = memory[id] = predecessor.Count == 1 && memory[predecessor[0].From] is { } seen
                ? new(seen) : [];
            var kept = new List<IrNode>();
            foreach (var node in block.Nodes)
            {
                if (node.Op is "call" or "alloc" or "store" or "storeFloat") available.Clear();
                if (node.Op is "argument" or "call" or "alloc" or "store" or "storeFloat")
                {
                    kept.Add(node);
                    continue;
                }
                if (terminalFailures && node.Op == "bounds" &&
                    BoundsKnown(id, Root(node.Inputs[0]), Root(node.Inputs[1])))
                {
                    removedChecks++;
                    continue;
                }
                var table = node.Op is "load" or "length" || node.Op == "bounds" && !separateNullChecks ? available : stable;
                var key = new Key(node.Op, node.Inputs.Length >= 1 ? Root(node.Inputs[0]) : -1,
                    node.Inputs.Length >= 2 ? Root(node.Inputs[1]) : -1, node.Data, node.Immediate);
                if (table.TryGetValue(key, out var previous))
                {
                    for (int i = 0; i < node.Results.Length; i++) parent[node.Results[i]] = Root(previous[i]);
                    if (node.Op is "length" or "nonnull" or "bounds") removedChecks++;
                }
                else
                {
                    table.Add(key, node.Results);
                    kept.Add(node);
                }
            }
            block.Nodes = kept;
        }
        FoldParameters();

        if (terminalFailures)
        {
            // Fold an address plus a signed 16-bit constant into the memory
            // operand. DCE will remove the add when nothing else needs it.
            var addresses = graph.Blocks.SelectMany(block => block.Nodes)
                .Where(node => node.Op is "add" or "sub" && function.Constants.ContainsKey(Root(node.Inputs[1])))
                .ToDictionary(node => node.Results[0]);
            var globals = graph.Blocks.SelectMany(block => block.Nodes).Where(node => node.Op == "static")
                .ToDictionary(node => node.Results[0], node => (FieldInfo)node.Data!);
            foreach (var block in graph.Blocks)
            {
                block.Nodes = block.Nodes.Select(node =>
                {
                    if (node.Op is not ("load" or "store" or "storeFloat")) return node;
                    int source = Root(node.Inputs[0]);
                    if (addresses.TryGetValue(source, out var address))
                    {
                        long constant = function.Constants[Root(address.Inputs[1])];
                        long offset = node.Immediate + (address.Op == "add" ? constant : -constant);
                        if (offset is >= short.MinValue and <= short.MaxValue)
                        {
                            source = Root(address.Inputs[0]);
                            node = node with { Inputs = [source, .. node.Inputs.Skip(1)], Immediate = (int)offset };
                        }
                    }
                    if (node.Op is "load" or "store" && globals.TryGetValue(source, out var global))
                    {
                        return node with
                        {
                            Op = node.Op == "load" ? "loadStatic" : "storeStatic",
                            Inputs = node.Inputs[1..], Data = new IrStaticMemory(global, (Type)node.Data!)
                        };
                    }
                    return node;
                }).ToList();
            }
        }

        // A phi only uses the values it selects if its result is live. Start
        // from effects and terminators so dead phi cycles need no special case.
        var dependencies = new Dictionary<int, int[]>();
        var live = new HashSet<int>();
        var pending = new Stack<int>();
        foreach (var block in graph.Blocks)
        {
            for (int p = 0; p < block.Parameters.Count; p++)
            {
                int id = block.Parameters[p];
                if (Root(id) == id)
                    dependencies.Add(id, graph.Incoming[block.Id].Select(item => Root(item.Edge.Values[p])).ToArray());
            }
            foreach (var node in block.Nodes)
            {
                foreach (int id in node.Results) dependencies.Add(id, node.Inputs.Select(Root).ToArray());
                if (node.Effect)
                    foreach (int input in node.Inputs) pending.Push(Root(input));
            }
            foreach (int input in block.End.Inputs) pending.Push(Root(input));
        }
        while (pending.TryPop(out int id))
            if (live.Add(id) && dependencies.TryGetValue(id, out var inputs))
                foreach (int input in inputs) pending.Push(input);

        var lanes = graph.Blocks.Select(block => block.Parameters.Select((id, lane) => (id, lane))
            .Where(item => Root(item.id) == item.id && live.Contains(item.id)).Select(item => item.lane).ToArray()).ToArray();
        foreach (var block in graph.Blocks)
        {
            var parameters = lanes[block.Id].Select(lane => block.Parameters[lane]).ToArray();
            block.Parameters.Clear();
            block.Parameters.AddRange(parameters);
            block.Nodes = block.Nodes.Where(node => node.Effect || node.Results.Any(live.Contains))
                .Select(node => node with { Inputs = node.Inputs.Select(Root).ToArray() }).ToList();
            block.End = block.End with
            {
                Inputs = block.End.Inputs.Select(Root).ToArray(),
                Edges = block.End.Edges.Select(edge =>
                    new IrEdge(edge.Target, lanes[edge.Target].Select(lane => Root(edge.Values[lane])).ToArray())).ToArray()
            };
        }
        new IrFlow(function).Check(function);
        return removedChecks;

        bool BoundsKnown(int block, int index, int length)
        {
            bool nonnegative = function.Constants.TryGetValue(index, out int literal) && literal >= 0;
            bool less = false;
            foreach (int dominator in sets[block])
            {
                var paths = graph.Incoming[dominator];
                if (paths.Count != 1) continue;
                var (from, edge) = paths[0];
                var end = graph.Blocks[from].End;
                if (end.Inputs.Length != 2 || end.Edges.Length != 2) continue;
                int left = Root(end.Inputs[0]), right = Root(end.Inputs[1]);
                bool taken = ReferenceEquals(end.Edges[0], edge);
                string relation = (end.Op, taken) switch
                {
                    ("bge", false) or ("blt", true) => "less",
                    ("ble", false) or ("bgt", true) => "greater",
                    ("bge", true) or ("blt", false) => "atLeast",
                    ("ble", true) or ("bgt", false) => "atMost",
                    _ => ""
                };
                if ((left == index && right == length && relation == "less") ||
                    (right == index && left == length && relation == "greater")) less = true;
                if ((left == index && function.Constants.GetValueOrDefault(right, -1) == 0 &&
                     relation is "atLeast" or "greater") ||
                    (right == index && function.Constants.GetValueOrDefault(left, -1) == 0 &&
                     relation is "atMost" or "less")) nonnegative = true;
            }
            return nonnegative && less;
        }

        int Root(int id)
        {
            while (parent[id] != id)
            {
                parent[id] = parent[parent[id]];
                id = parent[id];
            }
            return id;
        }

        void FoldParameters()
        {
            bool changed;
            do
            {
                changed = false;
                foreach (var block in graph.Blocks)
                {
                    for (int p = 0; p < block.Parameters.Count; p++)
                    {
                        int id = block.Parameters[p];
                        if (Root(id) != id) continue;
                        var values = graph.Incoming[block.Id].Select(item => Root(item.Edge.Values[p]))
                            .Where(value => value != id).Distinct().Take(2).ToArray();
                        if (values.Length != 1) continue;
                        parent[id] = values[0];
                        changed = true;
                    }
                }
            } while (changed);
        }
    }
}
