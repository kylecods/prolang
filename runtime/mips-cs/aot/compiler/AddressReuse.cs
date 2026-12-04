using System.Reflection;

namespace ProLang.Mips.Aot
{
    internal sealed class AddressReuse
    {

        #region Properties

        internal int RemovedChecks { get; private set; }

        #endregion

        #region Internal Methods

        internal IlMethod Optimize(IlMethod method)
        {
            Instruction[] code = method.Code;
            Dictionary<int, int> offsets = code.Select((ins, index) => (ins.Offset, index))
                .ToDictionary(item => item.Offset, item => item.index);
            int[][] edges = new int[code.Length][];
            HashSet<int> targets = new HashSet<int>();
            HashSet<int> mutableArgs = code.Where(ins => ins.Op is "starg" or "ldarga").Select(ins => ins.Index).ToHashSet();
            for (int i = 0; i < code.Length; i++)
            {
                Instruction ins = code[i];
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

            Dictionary<(FieldInfo Field, int Arg, Type Element), List<int>> sites = new Dictionary<(FieldInfo Field, int Arg, Type Element), List<int>>();
            for (int i = 0; i + 2 < code.Length; i++)
            {
                if (code[i].Op != "ldsfld" || code[i + 1].Op != "ldarg" || code[i + 2].Op != "ldelema" ||
                    targets.Contains(i + 1) || targets.Contains(i + 2) || mutableArgs.Contains(code[i + 1].Index))
                {
                    continue;
                }

                (FieldInfo, int, Type) key = (code[i].Get<FieldInfo>(), code[i + 1].Index, code[i + 2].Get<Type>());
                if (!sites.TryGetValue(key, out List<int>? group))
                {
                    sites.Add(key, group = []);
                }

                group.Add(i);
            }

            int label = Math.Min(0, code.Min(ins => ins.Offset)) - 1;
            Dictionary<int, Instruction[]> replacement = new Dictionary<int, Instruction[]>();
            List<Type> locals = method.Locals.ToList();
            foreach (((FieldInfo Field, int Arg, Type Element) key, List<int> group) in sites.Where(item => item.Value.Count > 1))
            {
                // Intersection at joins: a dominating successful check must have
                // materialized the address on every incoming path. Opaque calls and
                // stores can reassign or free the array through aliases.
                HashSet<int> gens = group.Select(i => i + 2).ToHashSet();
                bool?[] available = new bool?[code.Length];
                Queue<int> pending = new Queue<int>();
                available[0] = false;
                pending.Enqueue(0);
                while (pending.TryDequeue(out int i))
                {
                    bool next = gens.Contains(i) || available[i] == true && !Clobbers(code[i].Op);
                    foreach (int edge in edges[i])
                    {
                        bool merged = (available[edge] ?? true) && next;
                        if (available[edge] == merged)
                        {
                            continue;
                        }

                        available[edge] = merged;
                        pending.Enqueue(edge);
                    }
                }

                if (!group.Any(i => available[i] == true))
                {
                    continue;
                }

                int cache = locals.Count;
                locals.Add(key.Element.MakeByRefType());
                foreach (int i in group)
                {
                    if (available[i] is null)
                    {
                        continue;
                    }

                    if (available[i] == true)
                    {
                        replacement.Add(i, [code[i] with { Op = "nop", Operand = null, Value = 0 }]);
                        replacement.Add(i + 1, [code[i + 1] with { Op = "nop", Operand = null, Value = 0 }]);
                        replacement.Add(i + 2, [code[i + 2] with { Op = "ldloc", Value = cache, Operand = null }]);
                        RemovedChecks++;
                    }
                    else
                    {
                        replacement.Add(i + 2, [code[i + 2], new(label--, "dup", 0, null),
                            new(label--, "stloc", cache, null)]);
                    }
                }
            }

            return replacement.Count == 0 ? method : method with
            {
                Code = code.SelectMany((ins, i) => replacement.TryGetValue(i, out Instruction[]? body) ? body : [ins]).ToArray(),
                Locals = locals.ToArray(),
                MaxStack = method.MaxStack + 1
            };
        }

        #endregion

        #region Private Methods

        private static bool Clobbers(string op) => op is "call" or "callvirt" or "newarr" or "stsfld" or "stfld" or "initobj"
            || StackVerifier.IsStoreIndirect(op);

        #endregion

    }
}

