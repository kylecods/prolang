using System.Reflection;
using System.Text.Json;

namespace ProLang.Mips.Aot
{
    internal static class Program
    {

        #region Private Methods

        private static int Main(string[] args)
        {
            const string usage = "usage: Aot Portable.dll output.s --classes Class[,Class] [--optimize] [--profile] [--ir [--ir-tune [--ir-color [--ir-hot [--ir-loop]]]]] | Aot Portable.dll --verify-all";
            bool verifyAll = args.Length == 2 && args[1] == "--verify-all";
            HashSet<string> options = args.Skip(4).ToHashSet(StringComparer.Ordinal);
            bool optimize = options.Contains("--optimize");
            bool profile = options.Contains("--profile");
            bool ir = options.Contains("--ir");
            bool tune = options.Contains("--ir-tune");
            bool color = options.Contains("--ir-color");
            bool hot = options.Contains("--ir-hot");
            bool fuseLoop = options.Contains("--ir-loop");
            if (!verifyAll && (args.Length < 4 || args[2] != "--classes" ||
                (tune && !ir) || (color && !tune) || (hot && !color) || (fuseLoop && !hot) ||
                options.Any(flag => flag is not ("--optimize" or "--profile" or "--ir" or "--ir-tune" or "--ir-color" or "--ir-hot" or "--ir-loop"))))
            {
                Console.Error.WriteLine(usage);

                return 2;
            }

            using IlReader il = new IlReader(args[0]);
            TypeLayout layout = new TypeLayout();
            StackVerifier verifier = new StackVerifier(layout);
            Type[] runtime = Abi.RuntimeTypes(il.Assembly);
            Type[] classes = verifyAll ? runtime : args[3].Split(',').Distinct(StringComparer.Ordinal)
                .Select(name => runtime.Single(type => type.Name == name && type.IsAbstract && type.IsSealed)).ToArray();
            bool platform = !verifyAll && PspInterop.IsPlatformAssembly(il.Assembly);
            if (platform)
            {
                classes = [.. classes, .. PspInterop.PlatformTypes(il.Assembly)];
            }

            MethodInfo[] methods = classes.SelectMany(type => type.GetMethods(Abi.StaticMembers))
                .Where(PspInterop.IsDefinition).ToArray();
            Optimizer? optimizer = optimize ? new Optimizer(il, methods.ToHashSet()) : null;
            AddressReuse? addressReuse = optimize ? new AddressReuse() : null;
            HotInlining? inliner = tune ? new HotInlining(il, verifier, layout, methods.ToHashSet(), hot, fuseLoop) : null;
            HotInlining? platformInliner = platform ? new HotInlining(il, verifier, layout, methods.ToHashSet(), true, false) : null;
            AssemblyWriter writer = new AssemblyWriter();
            List<string> methodsBuilt = new List<string>();
            SortedSet<string> fieldsUsed = new SortedSet<string>(StringComparer.Ordinal);
            SortedSet<string> helpers = new SortedSet<string>(StringComparer.Ordinal);
            Dictionary<string, bool> fieldsOwned = new Dictionary<string, bool>(StringComparer.Ordinal);
            int failed = 0;
            int localRegisters = 0;
            int stackRegisters = 0;
            int irMethods = 0;
            int removedChecks = 0;
            int filledDelays = 0;
            foreach (MethodInfo method in methods)
            {
                try
                {
                    IlMethod body = il.Read(method);
                    bool platformIr = PspInterop.UseIr(method);
                    if (platformIr || ir && HotIr.Selected(method))
                    {
                        IrFunction graph = HotIr.Lower(body, verifier.Verify(body), layout, hot || platformIr);
                        new IrFlow(graph).Check(graph);
                        (platformIr ? platformInliner : inliner)?.Inline(graph);
                        removedChecks += IrRewrite.Run(graph, hot || platformIr, platformIr);
                        IrEmitter native = new IrEmitter(graph, writer, tune || platformIr, color || platformIr, hot || platformIr, platformIr);
                        native.Generate();
                        fieldsUsed.UnionWith(native.ExternalFields);
                        helpers.UnionWith(native.Helpers);
                        filledDelays += native.FilledDelays;
                        irMethods++;
                        methodsBuilt.Add(Abi.Symbol(method));
                        continue;
                    }

                    if (optimizer is not null)
                    {
                        body = optimizer.Optimize(body);
                    }

                    Type[]?[] entries = verifier.Verify(body);
                    if (addressReuse is not null)
                    {
                        IlMethod rewritten = addressReuse.Optimize(body);
                        if (rewritten != body)
                        {
                            body = rewritten;
                            entries = verifier.Verify(body);
                        }
                    }

                    bool optimizeMethod = optimize || PspInterop.PlatformType(method.DeclaringType!);
                    CodeGenerator code = new CodeGenerator(layout, verifyAll ? new AssemblyWriter() : writer, body, entries, optimizeMethod);
                    code.Generate();
                    localRegisters += code.LocalRegisters;
                    stackRegisters += code.StackRegisters;
                    foreach (string field in code.ExternalFields)
                    {
                        fieldsUsed.Add(field);
                    }

                    foreach (string helper in code.Helpers)
                    {
                        helpers.Add(helper);
                    }

                    methodsBuilt.Add(Abi.Symbol(method));
                }
                catch (NotSupportedException ex)
                {
                    Console.Error.WriteLine($"{method.DeclaringType!.Name}.{method.Name}: {ex.Message}");
                    failed++;
                }
            }

            Console.WriteLine($"Compiled {methodsBuilt.Count}/{methods.Length} method bodies.");
            if (optimizer is not null)
            {
                Console.WriteLine($"Experiment: {optimizer.InlinedCalls} inline sites, {optimizer.FoldedValues} folded values, "
                    + $"{optimizer.SimplifiedBranches} constant branches, {localRegisters} local and {stackRegisters} evaluation register assignments.");
            }

            if (addressReuse is not null)
            {
                Console.WriteLine($"Reused {addressReuse.RemovedChecks} checked element addresses.");
            }

            if (ir || platform)
            {
                Console.WriteLine($"IR: {irMethods} methods, {(inliner?.Sites ?? 0) + (platformInliner?.Sites ?? 0)} inline sites, {removedChecks} removed repeated checks, {filledDelays} filled branch delay slots.");
            }

            if (verifyAll || failed != 0)
            {
                return failed == 0 ? 0 : 1;
            }

            foreach (Type type in classes)
            {
                if (type.TypeInitializer != null)
                {
                    throw new NotSupportedException($"{type.Name} has a static initializer");
                }

                foreach (FieldInfo field in type.GetFields(Abi.StaticMembers))
                {
                    if (!PspInterop.WriteStorage(writer, field))
                    {
                        writer.Field(field, layout);
                    }

                    fieldsOwned.Add(Abi.Symbol(field), field.IsLiteral);
                }
            }

            fieldsUsed.ExceptWith(fieldsOwned.Keys);
            if (platform)
            {
                PspInterop.WriteModule(writer, il.Assembly);
            }

            List<ProfileBlock> profileBlocks = writer.Write(args[1], profile);
            File.WriteAllLines(Path.ChangeExtension(args[1], ".layout.h"), layout.LayoutChecks(runtime));
            File.WriteAllText(Path.ChangeExtension(args[1], ".json"), JsonSerializer.Serialize(new
            {
                Methods = methodsBuilt,
                PlatformMethods = platform ? methods.Where(method => PspInterop.PlatformType(method.DeclaringType!))
                    .Select(Abi.Symbol).ToArray() : [],
                PlatformFields = platform ? classes.Where(PspInterop.PlatformType)
                    .SelectMany(type => type.GetFields(Abi.StaticMembers)).Select(Abi.Symbol).ToArray() : [],
                FieldsOwned = fieldsOwned,
                FieldsUsed = fieldsUsed,
                Helpers = helpers,
                ProfileBlocks = profileBlocks
            }, new JsonSerializerOptions { WriteIndented = true }));

            return 0;
        }

        #endregion

    }
}

