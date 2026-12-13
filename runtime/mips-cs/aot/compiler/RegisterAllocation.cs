namespace ProLang.Mips.Aot
{
    internal enum StorageKind
    {
        Argument,
        Local,
        Evaluation
    }

    internal sealed record RegisterCandidate(StorageKind Kind, int Index, int Words, int Uses);

    internal static class RegisterAllocation
    {

        #region Internal Methods

        // Whole-method homes survive control flow and calls. Addressable locals and
        // arguments keep memory homes. Large evaluation values retain their tail
        // in memory, so a slot can still hold a register pair on its common paths.
        internal static IEnumerable<RegisterCandidate> Select(
            IlMethod method, Type[]?[] entries, TypeLayout layout, int[] widths, int available)
        {
            bool[] localAddress = new bool[method.Locals.Length];
            bool[] argAddress = new bool[method.Arguments.Length];
            int[] localUses = new int[localAddress.Length];
            int[] argUses = new int[argAddress.Length];
            int[] stackUses = new int[widths.Length];
            for (int i = 0; i < method.Code.Length; i++)
            {
                Type[]? stack = entries[i];
                if (stack is null)
                {
                    continue;
                }

                Instruction ins = method.Code[i];
                if (ins.Op == "ldloca")
                {
                    localAddress[ins.Index] = true;
                }

                if (ins.Op == "ldarga")
                {
                    argAddress[ins.Index] = true;
                }

                if (ins.Op is "ldloc" or "stloc")
                {
                    localUses[ins.Index] += 2;
                }

                if (ins.Op is "ldarg" or "starg")
                {
                    argUses[ins.Index] += 2;
                }

                for (int distance = 1; distance <= Math.Min(3, stack.Length); distance++)
                {
                    stackUses[stack.Length - distance] += 4 - distance;
                }
            }

            List<RegisterCandidate> candidates = new List<RegisterCandidate>();
            AddVariables(StorageKind.Argument, method.Arguments, argAddress, argUses);
            AddVariables(StorageKind.Local, method.Locals, localAddress, localUses);
            for (int i = 0; i < widths.Length; i++)
            {
                if (widths[i] > 0)
                {
                    candidates.Add(new(StorageKind.Evaluation, i, widths[i] > 4 ? 2 : 1, stackUses[i]));
                }
            }

            foreach (RegisterCandidate candidate in candidates.OrderByDescending(candidate => candidate.Uses))
            {
                if (candidate.Words > available)
                {
                    continue;
                }

                available -= candidate.Words;
                yield return candidate;
                if (available == 0)
                {
                    yield break;
                }
            }

            void AddVariables(StorageKind kind, Type[] types, bool[] address, int[] uses)
            {
                for (int i = 0; i < types.Length; i++)
                {
                    int size = layout.Size(types[i]);
                    if (!address[i] && uses[i] > 0 && size <= 8)
                    {
                        candidates.Add(new(kind, i, size > 4 ? 2 : 1, uses[i]));
                    }
                }
            }
        }

        #endregion

    }
}

