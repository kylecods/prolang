using System.Reflection;

// This experiment deliberately keeps CIL as the optimization input and re-verifies the result.
internal sealed class Optimizer(IlReader reader, HashSet<MethodInfo> compiled)
{
    private const int MaxCalleeInstructions = 24;
    private const int InlineBudget = 240;
    private readonly Dictionary<MethodInfo, IlMethod> bodies = new();
    internal int InlinedCalls { get; private set; }
    internal int FoldedValues { get; private set; }
    internal int SimplifiedBranches { get; private set; }

    internal IlMethod Optimize(IlMethod method)
    {
        var code = new List<Instruction>();
        var locals = method.Locals.ToList();
        int nextLabel = -1, usedBudget = 0, extraStack = 0;
        int NewLabel() => nextLabel--;
        void Emit(string op, long value = 0, object? operand = null) =>
            code.Add(new Instruction(NewLabel(), op, value, operand));

        foreach (var ins in method.Code)
        {
            if (ins.Op != "call" || usedBudget >= InlineBudget ||
                ins.Get<MethodBase>() is not MethodInfo target ||
                target == method.Method || !compiled.Contains(target) ||
                !TryInline(target, out var body))
            {
                code.Add(ins);
                continue;
            }

            usedBudget += body.Code.Length;
            extraStack = Math.Max(extraStack, body.MaxStack + 2);
            InlinedCalls++;
            int argumentStart = locals.Count;
            locals.AddRange(body.Arguments);
            int localStart = locals.Count;
            locals.AddRange(body.Locals);
            int continuation = NewLabel();
            var labels = body.Code.ToDictionary(item => item.Offset, _ => NewLabel());

            // The original call label remains a valid target. Pop arguments in reverse
            // order into private local slots, including ABI by-value struct arguments.
            code.Add(ins with { Op = "nop", Value = 0, Operand = null });
            for (int i = body.Arguments.Length - 1; i >= 0; i--)
                Emit("stloc", argumentStart + i);
            if (body.InitLocals)
                for (int i = 0; i < body.Locals.Length; i++)
                {
                    Emit("ldloca", localStart + i);
                    Emit("initobj", operand: body.Locals[i]);
                }

            foreach (var item in body.Code)
            {
                int label = labels[item.Offset];
                if (item.Op == "ret")
                {
                    // Preserve the narrow native ABI return conversion at the inline exit.
                    string? narrow = Narrowing(target.ReturnType);
                    if (target.ReturnType == typeof(bool))
                    {
                        code.Add(new Instruction(label, "ldc.i4", 0, null));
                        Emit("cgt.un");
                        Emit("br", continuation);
                    }
                    else if (narrow is not null)
                    {
                        code.Add(new Instruction(label, narrow, 0, null));
                        Emit("br", continuation);
                    }
                    else
                        code.Add(new Instruction(label, "br", continuation, null));
                    continue;
                }

                var clone = item with { Offset = label };
                code.Add(item.Op switch
                {
                    "ldarg" => clone with { Op = "ldloc", Value = argumentStart + item.Index },
                    "ldarga" => clone with { Op = "ldloca", Value = argumentStart + item.Index },
                    "starg" => clone with { Op = "stloc", Value = argumentStart + item.Index },
                    "ldloc" or "ldloca" or "stloc" => clone with { Value = localStart + item.Index },
                    _ when Branch(item.Op) => clone with { Value = labels[item.Index] },
                    _ => clone
                });
            }
            code.Add(new Instruction(continuation, "nop", 0, null));
        }

        Fold(code, locals);
        return method with { Code = code.ToArray(), Locals = locals.ToArray(), MaxStack = method.MaxStack + extraStack };
    }

    private bool TryInline(MethodInfo method, out IlMethod body)
    {
        if (!bodies.TryGetValue(method, out body!))
        {
            body = reader.Read(method);
            bodies.Add(method, body);
        }
        // The templates cannot scalarize an inline struct copy. Keep those calls
        // out of line so their argument and local copies do not enlarge hot frames.
        return body.Code.Length <= MaxCalleeInstructions && !method.ReturnType.IsByRef
            && !body.Locals.Any(type => type.IsByRef || TypeLayout.Aggregate(type))
            && !body.Arguments.Any(type => type.IsByRef || TypeLayout.Aggregate(type))
            && !body.Code.Any(item => item.Op == "switch" || Branch(item.Op) && item.Index <= item.Offset);
    }

    private void Fold(List<Instruction> code, List<Type> locals)
    {
        RemoveBranchesToNext(code);
        var pinned = code.Where(item => item.Op == "ldloca").Select(item => item.Index).ToHashSet();
        bool changed;
        do
        {
            changed = false;
            var targets = Targets(code);
            var constants = new Dictionary<int, int>();
            int previous = -1, beforePrevious = -1;
            for (int i = 0; i < code.Count; i++)
            {
                var item = code[i];
                if (targets.Contains(item.Offset))
                {
                    constants.Clear();
                    previous = beforePrevious = -1;
                }
                if (item.Op == "nop")
                    continue;

                bool one = previous >= 0 && code[previous].Op == "ldc.i4";
                bool two = one && beforePrevious >= 0 && code[beforePrevious].Op == "ldc.i4";
                int right = one ? code[previous].Index : 0;
                int left = two ? code[beforePrevious].Index : 0;
                if (item.Op == "ldloc" && constants.TryGetValue(item.Index, out int value))
                {
                    code[i] = item with { Op = "ldc.i4", Value = value };
                    changed = true;
                    FoldedValues++;
                }
                else if (one && item.Op is "brtrue" or "brfalse")
                {
                    FoldBranch((right != 0) == (item.Op == "brtrue"));
                }
                else if (two && StackVerifier.IsCompareBranch(item.Op))
                {
                    Nop(beforePrevious);
                    FoldBranch(Compare(item.Op, left, right));
                }
                else if (two && FoldBinary(item.Op, left, right) is int result)
                {
                    Nop(beforePrevious);
                    Nop(previous);
                    code[i] = item with { Op = "ldc.i4", Value = result };
                    changed = true;
                    FoldedValues++;
                    beforePrevious = previous = -1;
                }
                else if (item.Op == "stloc")
                {
                    int local = item.Index;
                    if (!pinned.Contains(local) && one && locals[local] == typeof(int))
                        constants[local] = right;
                    else
                        constants.Remove(local);
                }

                if (Branch(item.Op) || item.Op is "switch" or "ret")
                {
                    constants.Clear();
                    previous = beforePrevious = -1;
                }
                else
                {
                    beforePrevious = previous;
                    previous = i;
                }

                void Nop(int index) => code[index] = code[index] with { Op = "nop", Value = 0, Operand = null };
                void FoldBranch(bool taken)
                {
                    Nop(previous);
                    code[i] = item with { Op = taken ? "br" : "nop", Value = taken ? item.Value : 0 };
                    changed = true;
                    SimplifiedBranches++;
                }
            }
        } while (changed);

        RemoveBranchesToNext(code);
    }

    private static void RemoveBranchesToNext(List<Instruction> code)
    {
        for (int i = 0; i + 1 < code.Count; i++)
            if (code[i].Op == "br" && code[i].Index == code[i + 1].Offset)
                code[i] = code[i] with { Op = "nop", Value = 0 };
    }

    private static HashSet<int> Targets(List<Instruction> code)
    {
        var targets = new HashSet<int>();
        foreach (var item in code)
            if (Branch(item.Op)) targets.Add(item.Index);
            else if (item.Op == "switch") targets.UnionWith(item.Get<int[]>());
        return targets;
    }

    private static bool Branch(string op) => op is "br" or "brtrue" or "brfalse" || StackVerifier.IsCompareBranch(op);

    private static bool Compare(string op, int left, int right) => op switch
    {
        "beq" or "ceq" => left == right,
        "bne.un" => left != right,
        "blt" or "clt" => left < right,
        "ble" => left <= right,
        "bgt" or "cgt" => left > right,
        "bge" => left >= right,
        "blt.un" or "clt.un" => (uint)left < (uint)right,
        "ble.un" => (uint)left <= (uint)right,
        "bgt.un" or "cgt.un" => (uint)left > (uint)right,
        "bge.un" => (uint)left >= (uint)right,
        _ => throw new NotSupportedException($"constant comparison {op}")
    };

    private static int? FoldBinary(string op, int left, int right) => op switch
    {
        "add" => unchecked(left + right), "sub" => unchecked(left - right), "mul" => unchecked(left * right),
        "and" => left & right, "or" => left | right, "xor" => left ^ right,
        "shl" => left << right, "shr" => left >> right, "shr.un" => left >>> right,
        _ when StackVerifier.IsCompare(op) => Compare(op, left, right) ? 1 : 0,
        _ => null
    };

    private static string? Narrowing(Type type) => Type.GetTypeCode(type) switch
    {
        TypeCode.Byte => "conv.u1", TypeCode.SByte => "conv.i1",
        TypeCode.Char or TypeCode.UInt16 => "conv.u2", TypeCode.Int16 => "conv.i2",
        _ => null
    };
}
