internal sealed record RegisterCandidate(bool Local, int Index, int Uses);

internal static class RegisterAllocation
{
    // Whole-method homes in callee-saved registers survive both branches and calls. An
    // address-taken local, a wide value or a by-value struct needs a real frame slot.
    internal static IEnumerable<RegisterCandidate> Select(
        IlMethod method, Type[]?[] entries, TypeLayout layout, int[] widths)
    {
        var pinned = new bool[method.Locals.Length];
        var localUses = new int[pinned.Length];
        var stackUses = new int[widths.Length];
        for (int i = 0; i < method.Code.Length; i++)
        {
            var stack = entries[i];
            if (stack is null) continue;
            var ins = method.Code[i];
            if (ins.Op == "ldloca") pinned[ins.Index] = true;
            if (ins.Op is "ldloc" or "stloc") localUses[ins.Index] += 2;

            // Score the top of the evaluation stack more heavily than values that
            // merely stay live underneath it. Calls and stores commonly use three.
            for (int distance = 1; distance <= Math.Min(3, stack.Length); distance++)
                stackUses[stack.Length - distance] += 4 - distance;
        }

        var candidates = new List<RegisterCandidate>();
        for (int i = 0; i < method.Locals.Length; i++)
            if (!pinned[i] && localUses[i] > 0 && !TypeLayout.Aggregate(method.Locals[i])
                && layout.Size(method.Locals[i]) <= 4)
                candidates.Add(new RegisterCandidate(true, i, localUses[i]));
        for (int i = 0; i < widths.Length; i++)
            if (widths[i] is > 0 and <= 4 && !entries.Any(entry => entry?.Length > i && TypeLayout.Aggregate(entry[i])))
                candidates.Add(new RegisterCandidate(false, i, stackUses[i]));

        return candidates.OrderByDescending(candidate => candidate.Uses).Take(8);
    }
}
