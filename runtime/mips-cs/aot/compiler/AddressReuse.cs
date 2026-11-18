using System.Reflection;

internal sealed class AddressReuse
{
    internal int RemovedChecks { get; private set; }

    internal IlMethod Optimize(IlMethod method)
    {
        var code = method.Code;
        var offsets = code.Select((ins, index) => (ins.Offset, index))
            .ToDictionary(item => item.Offset, item => item.index);
        var edges = new int[code.Length][];
        var targets = new HashSet<int>();
        var mutableArgs = code.Where(ins => ins.Op is "starg" or "ldarga").Select(ins => ins.Index).ToHashSet();
        for (int i = 0; i < code.Length; i++)
        {
            var ins = code[i];
            int[] branches = ins.Op switch
            {
                "switch" => ins.Get<int[]>().Select(target => offsets[target]).ToArray(),
                "br" or "brtrue" or "brfalse" => [offsets[ins.Index]],
                _ when StackVerifier.IsCompareBranch(ins.Op) => [offsets[ins.Index]],
                _ => []
            };
            targets.UnionWith(branches);
            edges[i] = ins.Op is "br" or "ret" ? branches : [i + 1, .. branches];
        }

        var sites = new Dictionary<(FieldInfo Field, int Arg, Type Element), List<int>>();
        for (int i = 0; i + 2 < code.Length; i++)
        {
            if (code[i].Op != "ldsfld" || code[i + 1].Op != "ldarg" || code[i + 2].Op != "ldelema" ||
                targets.Contains(i + 1) || targets.Contains(i + 2) || mutableArgs.Contains(code[i + 1].Index))
                continue;
            var key = (code[i].Get<FieldInfo>(), code[i + 1].Index, code[i + 2].Get<Type>());
            if (!sites.TryGetValue(key, out var group)) sites.Add(key, group = []);
            group.Add(i);
        }

        int label = Math.Min(0, code.Min(ins => ins.Offset)) - 1;
        var replacement = new Dictionary<int, Instruction[]>();
        var locals = method.Locals.ToList();
        foreach (var (key, group) in sites.Where(item => item.Value.Count > 1))
        {
            // Intersection at joins: a dominating successful check must have
            // materialized the address on every incoming path. Opaque calls and
            // stores can reassign or free the array through aliases.
            var gens = group.Select(i => i + 2).ToHashSet();
            var available = new bool?[code.Length];
            var pending = new Queue<int>();
            available[0] = false;
            pending.Enqueue(0);
            while (pending.TryDequeue(out int i))
            {
                bool next = gens.Contains(i) || available[i] == true && !Clobbers(code[i].Op);
                foreach (int edge in edges[i])
                {
                    bool merged = (available[edge] ?? true) && next;
                    if (available[edge] == merged) continue;
                    available[edge] = merged;
                    pending.Enqueue(edge);
                }
            }

            if (!group.Any(i => available[i] == true)) continue;
            int cache = locals.Count;
            locals.Add(key.Element.MakeByRefType());
            foreach (int i in group)
            {
                if (available[i] is null) continue;
                if (available[i] == true)
                {
                    replacement.Add(i, [code[i] with { Op = "nop", Operand = null, Value = 0 }]);
                    replacement.Add(i + 1, [code[i + 1] with { Op = "nop", Operand = null, Value = 0 }]);
                    replacement.Add(i + 2, [code[i + 2] with { Op = "ldloc", Value = cache, Operand = null }]);
                    RemovedChecks++;
                }
                else
                    replacement.Add(i + 2, [code[i + 2], new(label--, "dup", 0, null),
                        new(label--, "stloc", cache, null)]);
            }
        }

        return replacement.Count == 0 ? method : method with
        {
            Code = code.SelectMany((ins, i) => replacement.TryGetValue(i, out var body) ? body : [ins]).ToArray(),
            Locals = locals.ToArray(),
            MaxStack = method.MaxStack + 1
        };
    }

    private static bool Clobbers(string op) => op is "call" or "callvirt" or "newarr" or "stsfld" or "stfld" or "initobj"
        || StackVerifier.IsStoreIndirect(op);
}
