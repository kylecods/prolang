using System.Text;

internal sealed record ProfileBlock(int Id, string Method, string IlLabel, bool Entry);

internal static class NativeProfile
{
    internal const string CounterSymbol = "ProLang_AotProfileCounters";
    private static readonly string[] HotPrefixes = ["Interpreter_", "Objects_", "Arithmetic_", "Heap_", "Natives_"];

    internal static (string Assembly, List<ProfileBlock> Blocks) Instrument(string assembly)
    {
        string[] lines = assembly.Replace("\r\n", "\n").Split('\n');
        var destination = new StringBuilder();
        var blocks = new List<ProfileBlock>();
        var tableTargets = lines.Where(line => line.StartsWith(".word .L", StringComparison.Ordinal))
            .Select(line => line[6..]).ToHashSet(StringComparer.Ordinal);
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            destination.AppendLine(line);
            if (!line.StartsWith(".ent ", StringComparison.Ordinal)) continue;
            string symbol = line[5..];
            if (!HotPrefixes.Any(prefix => symbol.StartsWith(prefix, StringComparison.Ordinal))) continue;
            int end = Array.IndexOf(lines, $".end {symbol}", i + 1);
            if (end < 0) throw new InvalidOperationException($"Missing end of {symbol}");
            WriteFunction(destination, blocks, lines[(i + 1)..end], symbol, tableTargets);
            i = end - 1;
        }
        destination.AppendLine($".bss\n.balign 4\n.globl {CounterSymbol}\n{CounterSymbol}:\n.space {4 * blocks.Count}");
        return (destination.ToString(), blocks);
    }

    private static void WriteFunction(StringBuilder output, List<ProfileBlock> blocks, string[] lines,
        string method, HashSet<string> tableTargets)
    {
        var positions = new List<int>();
        var labels = new Dictionary<string, int>(StringComparer.Ordinal);
        var branches = new List<int>();
        var targets = new HashSet<string>(tableTargets, StringComparer.Ordinal);
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            int colon = line.IndexOf(':');
            if (colon >= 0)
            {
                labels.Add(line[..colon], positions.Count);
                continue;
            }
            if (line.Length == 0 || line.StartsWith('#')) continue;

            int space = line.IndexOf(' ');
            string op = space < 0 ? line : line[..space];
            if (op is "b" or "beq" or "bne" or "jal" or "jr" or "jalr")
            {
                branches.Add(positions.Count);
                if (op is "b" or "beq" or "bne")
                    targets.Add(line[(Math.Max(space, line.LastIndexOf(',')) + 1)..].Trim());
            }
            if (op == "break") branches.Add(positions.Count - 1);
            positions.Add(i);
        }

        // Start probes after labels and after delay slots. Calls end a block so a
        // non-returning helper does not charge the subsequent instructions.
        var starts = new HashSet<int> { 0 };
        foreach (int branch in branches) starts.Add(branch + 2);
        foreach (string target in targets)
            if (labels.TryGetValue(target, out int position)) starts.Add(position);
        var startLines = starts.Where(index => index < positions.Count)
            .Select(index => positions[index]).ToHashSet();
        string ilLabel = "entry";
        bool entry = true;
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line.StartsWith($".L{method}_", StringComparison.Ordinal) && line.Contains(": #", StringComparison.Ordinal))
                ilLabel = line[..line.IndexOf(':')];
            if (startLines.Contains(i))
            {
                int id = blocks.Count;
                blocks.Add(new ProfileBlock(id, method, ilLabel, entry));
                // $t6/$t7 are reserved for probes. Form the address with a single
                // relocation pair so the instrumentation has a fixed footprint.
                output.AppendLine($"lui $t6,%hi({CounterSymbol}+{id * 4})");
                output.AppendLine($"lw $t7,%lo({CounterSymbol}+{id * 4})($t6)");
                output.AppendLine("addiu $t7,$t7,1");
                output.AppendLine($"sw $t7,%lo({CounterSymbol}+{id * 4})($t6)");
                output.AppendLine($"aot_profile_body_{id}:");
                entry = false;
            }
            output.AppendLine(line);
        }
    }
}
