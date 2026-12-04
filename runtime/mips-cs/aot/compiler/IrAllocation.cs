namespace ProLang.Mips.Aot
{
    internal sealed record IrHome(string? Register, int Offset, int? Constant = null);

    internal sealed class IrAllocation
    {
        private sealed class Interval(int id)
        {

            #region Fields

            internal int End;
            internal string? Register;
            internal int Start = int.MaxValue;

            #endregion

            #region Properties

            internal int Id { get; } = id;

            #endregion

        }

        #region Fields

        internal readonly Dictionary<int, IrHome> Homes = new();
        internal readonly List<string> Saved = [];

        #endregion

        #region Properties

        internal int SpillBytes { get; private set; }

        #endregion

        #region Constructors

        internal IrAllocation(IrFunction function, IrBlock[] order, bool restrictedTemporaries, bool color, bool terminalTraps, CallLayout? leafArguments = null)
        {
            int count = function.Blocks.Count;
            HashSet<int>[] used = new HashSet<int>[count];
            HashSet<int>[] defined = new HashSet<int>[count];
            HashSet<int>[] liveIn = Enumerable.Range(0, count).Select(_ => new HashSet<int>()).ToArray();
            HashSet<int>[] liveOut = Enumerable.Range(0, count).Select(_ => new HashSet<int>()).ToArray();
            foreach (IrBlock block in order)
            {
                HashSet<int> use = used[block.Id] = [];
                HashSet<int> def = defined[block.Id] = block.Parameters.ToHashSet();
                foreach (IrNode node in block.Nodes)
                {
                    foreach (int input in node.Inputs)
                    {
                        if (!def.Contains(input))
                        {
                            use.Add(input);
                        }
                    }

                    def.UnionWith(node.Results);
                }

                foreach (int input in block.End.Inputs.Concat(block.End.Edges.SelectMany(edge => edge.Values)))
                {
                    if (!def.Contains(input))
                    {
                        use.Add(input);
                    }
                }
            }

            bool changed;
            do
            {
                changed = false;
                foreach (IrBlock block in order.Reverse())
                {
                    int id = block.Id;
                    HashSet<int> exits = liveOut[id];
                    foreach (IrEdge edge in block.End.Edges)
                    {
                        exits.UnionWith(liveIn[edge.Target]);
                    }

                    HashSet<int> entry = liveIn[id];
                    int size = entry.Count;
                    entry.UnionWith(used[id]);
                    entry.UnionWith(exits.Where(value => !defined[id].Contains(value)));
                    changed |= size != entry.Count;
                }
            }
            while (changed);

            if (color)
            {
                AssignColors(function, liveOut, restrictedTemporaries, terminalTraps, leafArguments);

                return;
            }

            Dictionary<int, Interval> intervals = new Dictionary<int, Interval>();
            List<int> callPositions = new List<int>();
            int point = 0;
            foreach (IrBlock block in order)
            {
                foreach (int id in liveIn[block.Id].Concat(block.Parameters))
                {
                    Touch(id);
                }

                point++;
                foreach (IrNode node in block.Nodes)
                {
                    foreach (int id in node.Inputs)
                    {
                        Touch(id);
                    }

                    if (node.Op is "call" or "alloc")
                    {
                        callPositions.Add(point);
                    }

                    point++;
                    foreach (int id in node.Results)
                    {
                        Touch(id);
                    }

                    point++;
                }

                foreach (int id in block.End.Inputs.Concat(block.End.Edges.SelectMany(edge => edge.Values)))
                {
                    Touch(id);
                }

                foreach (int id in liveOut[block.Id])
                {
                    Touch(id);
                }

                point++;
            }

            SortedSet<string> volatileRegisters = new SortedSet<string>(Enumerable.Range(restrictedTemporaries ? 4 : 0,
                restrictedTemporaries ? 2 : 6).Select(i => "$t" + i), StringComparer.Ordinal);
            SortedSet<string> savedRegisters = new SortedSet<string>(Enumerable.Range(0, 8).Select(i => "$s" + i), StringComparer.Ordinal);
            List<Interval> active = new List<Interval>();
            foreach (Interval interval in intervals.Values.OrderBy(item => item.Start).ThenBy(item => item.Id))
            {
                for (int i = active.Count - 1; i >= 0; i--)
                {
                    Interval previous = active[i];
                    if (previous.End >= interval.Start)
                    {
                        continue;
                    }

                    (previous.Register!.StartsWith("$s", StringComparison.Ordinal) ? savedRegisters : volatileRegisters)
                        .Add(previous.Register);
                    active.RemoveAt(i);
                }

                bool acrossCall = callPositions.Any(call => call >= interval.Start && call < interval.End);
                bool callerSaved = !acrossCall && volatileRegisters.Count > 0;
                SortedSet<string> bank = callerSaved ? volatileRegisters : savedRegisters;
                if (bank.Count == 0)
                {
                    Homes.Add(interval.Id, new IrHome(null, SpillBytes));
                    SpillBytes += 4;
                    continue;
                }

                string register = bank.Min!;
                bank.Remove(register);
                interval.Register = register;
                if (!callerSaved && !Saved.Contains(register))
                {
                    Saved.Add(register);
                }

                Homes.Add(interval.Id, new IrHome(register, 0));
                active.Add(interval);
            }

            foreach ((int id, int value) in function.Constants)
            {
                Homes.Add(id, new IrHome(null, 0, value));
            }

            void Touch(int id)
            {
                if (function.Constants.ContainsKey(id))
                {
                    return;
                }

                if (!intervals.TryGetValue(id, out Interval? interval))
                {
                    intervals.Add(id, interval = new Interval(id));
                }

                interval.Start = Math.Min(interval.Start, point);
                interval.End = Math.Max(interval.End, point);
            }
        }

        #endregion

        #region Internal Methods

        internal static IrBlock[] Order(IrFunction function, bool hotLayout)
        {
            if (!hotLayout)
            {
                return function.Blocks.ToArray();
            }

            HashSet<int> visited = new HashSet<int>();
            List<IrBlock> reverse = new List<IrBlock>();
            Visit(0);
            reverse.Reverse();

            return reverse.ToArray();

            void Visit(int id)
            {
                if (!visited.Add(id))
                {
                    return;
                }

                IrBlock block = function.Blocks[id];
                // Visit cold edges first so reverse postorder prefers the ordinary
                // successor. The last conditional edge is the original fallthrough.
                foreach (IrEdge edge in block.End.Edges.OrderByDescending(edge => IsCold(function.Blocks[edge.Target])))
                {
                    Visit(edge.Target);
                }

                reverse.Add(block);
            }

            static bool IsCold(IrBlock block) => block.Nodes.Any(node => node.Op == "call" &&
                Abi.Resolve((System.Reflection.MethodBase)node.Data!).Symbol is "Host_Fail" or "Runtime_Fail");
        }

        #endregion

        #region Private Methods

        private void AssignColors(IrFunction function, HashSet<int>[] liveOut, bool restrictedTemporaries, bool terminalTraps, CallLayout? leafArguments)
        {
            Dictionary<int, IrColoring.Value> values = IrColoring.Interference(function, liveOut, terminalTraps);
            string[] temporaries = restrictedTemporaries ? ["$t4", "$t5"] : ["$t0", "$t1", "$t2", "$t3", "$t4", "$t5"];
            if (leafArguments is not null)
            {
                temporaries = ["$a0", "$a1", "$a2", "$a3", .. temporaries];
                foreach (IrNode node in function.Blocks[0].Nodes.Where(node => node.Op == "argument"))
                {
                    int word = leafArguments.Arguments[node.Immediate].FirstWord;
                    if (word < 4)
                    {
                        Homes.Add(node.Results[0], new IrHome($"$a{word}", 0));
                    }
                }
            }

            string[] saved = ["$s0", "$s1", "$s2", "$s3", "$s4", "$s5", "$s6", "$s7"];
            foreach ((int id, IrColoring.Value value) in values.OrderByDescending(item => item.Value.Uses)
                         .ThenByDescending(item => item.Value.Conflicts.Count).ThenBy(item => item.Key))
            {
                if (Homes.ContainsKey(id))
                {
                    continue;
                }

                HashSet<IrHome> taken = value.Conflicts.Where(Homes.ContainsKey).Select(other => Homes[other]).ToHashSet();
                string[] candidates = value.AcrossCall ? saved : [.. temporaries, .. saved];
                Dictionary<IrHome, int> affinity = value.Affinities.Where(item => Homes.ContainsKey(item.Key))
                    .GroupBy(item => Homes[item.Key]).ToDictionary(group => group.Key, group => group.Sum(item => item.Value));
                IrHome? register = candidates.Select(name => new IrHome(name, 0)).Where(home => !taken.Contains(home))
                    .OrderByDescending(home => affinity.GetValueOrDefault(home)).FirstOrDefault();
                if (register is not null)
                {
                    Homes.Add(id, register);
                    if (register.Register!.StartsWith("$s", StringComparison.Ordinal) && !Saved.Contains(register.Register))
                    {
                        Saved.Add(register.Register);
                    }

                    continue;
                }

                int offset = 0;
                while (taken.Contains(new IrHome(null, offset)))
                {
                    offset += 4;
                }

                Homes.Add(id, new IrHome(null, offset));
                SpillBytes = Math.Max(SpillBytes, offset + 4);
            }

            foreach ((int id, int value) in function.Constants)
            {
                Homes.Add(id, new IrHome(null, 0, value));
            }
        }

        #endregion

    }
}

