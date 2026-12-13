namespace ProLang.Mips.Aot
{
    internal static class LocalInitialization
    {

        #region Internal Methods

        // A zero initializer is observable only if a path can reach a read before
        // the first complete assignment. Taking an address counts as a read.
        internal static bool[] Required(IlMethod method)
        {
            Instruction[] code = method.Code;
            Dictionary<int, int> indices = code.Select((ins, index) => (ins.Offset, index)).ToDictionary(item => item.Offset, item => item.index);
            int[][] edges = new int[code.Length][];
            for (int i = 0; i < code.Length; i++)
            {
                Instruction ins = code[i];
                edges[i] = ins.Op switch
                {
                    "ret" => [],
                    "br" => [indices[ins.Index]],
                    "switch" => [i + 1, .. ins.Get<int[]>().Select(target => indices[target])],
                    _ when ins.Op is "brtrue" or "brfalse" || StackVerifier.IsCompareBranch(ins.Op) =>
                        [i + 1, indices[ins.Index]],
                    _ => [i + 1]
                };
            }

            bool[] required = new bool[method.Locals.Length];
            int[] visited = new int[code.Length];
            Stack<int> pending = new Stack<int>();
            for (int local = 0; local < required.Length; local++)
            {
                int stamp = local + 1;
                pending.Push(0);
                while (pending.TryPop(out int i))
                {
                    if (visited[i] == stamp)
                    {
                        continue;
                    }

                    visited[i] = stamp;
                    Instruction ins = code[i];
                    if ((ins.Op is "ldloc" or "ldloca") && ins.Index == local)
                    {
                        required[local] = true;
                        pending.Clear();
                        break;
                    }

                    if (ins.Op == "stloc" && ins.Index == local)
                    {
                        continue;
                    }

                    foreach (int next in edges[i])
                    {
                        pending.Push(next);
                    }
                }
            }

            return required;
        }

        #endregion

    }
}

