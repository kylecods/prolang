// Treat values as interfering only where their lifetimes overlap. Phi affinity
// suppresses edge copies where possible.
internal static class IrColoring
{
    internal sealed class Value
    {
        internal readonly HashSet<int> Conflicts = [];
        internal readonly Dictionary<int, int> Affinities = new();
        internal bool AcrossCall;
        internal int Uses;
    }

    internal static Dictionary<int, Value> Interference(IrFunction function, HashSet<int>[] liveOut, bool terminalTraps)
    {
        var values = new Dictionary<int, Value>();
        foreach (var block in function.Blocks)
        {
            var live = liveOut[block.Id].Where(IsValue).ToHashSet();
            foreach (var edge in block.End.Edges)
            {
                var parameters = function.Blocks[edge.Target].Parameters;
                for (int i = 0; i < edge.Values.Length; i++)
                {
                    int source = edge.Values[i], destination = parameters[i];
                    if (source != destination && IsValue(source))
                    {
                        var from = For(source).Affinities;
                        var to = For(destination).Affinities;
                        from[destination] = from.GetValueOrDefault(destination) + 1;
                        to[source] = to.GetValueOrDefault(source) + 1;
                    }
                }
                Use(edge.Values);
            }
            Use(block.End.Inputs);

            foreach (var node in block.Nodes.AsEnumerable().Reverse())
            {
                Define(node.Results);
                if (terminalTraps ? node.ReturningCall : node.Op is "call" or "alloc")
                    foreach (int id in live) For(id).AcrossCall = true;
                Use(node.Inputs);
            }
            Define(block.Parameters);

            void Use(IEnumerable<int> inputs)
            {
                foreach (int id in inputs.Where(IsValue))
                {
                    For(id).Uses++;
                    live.Add(id);
                }
            }

            void Define(IEnumerable<int> results)
            {
                var definitions = results.ToArray();
                // The emitter writes each result of the instruction even when
                // only one lane is used downstream.
                live.UnionWith(definitions);
                foreach (int id in definitions)
                {
                    var value = For(id);
                    foreach (int neighbor in live)
                    {
                        if (neighbor == id) continue;
                        value.Conflicts.Add(neighbor);
                        For(neighbor).Conflicts.Add(id);
                    }
                }
                live.ExceptWith(definitions);
            }
        }
        return values;

        bool IsValue(int id) => !function.Constants.ContainsKey(id);
        Value For(int id)
        {
            if (!values.TryGetValue(id, out var value)) values.Add(id, value = new());
            return value;
        }
    }
}
