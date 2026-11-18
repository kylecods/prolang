using System.Reflection;
using System.Text.Json;

const string usage = "usage: Aot Portable.dll output.s --classes Class[,Class] [--optimize] | Aot Portable.dll --verify-all";
bool verifyAll = args.Length == 2 && args[1] == "--verify-all";
bool optimize = args.Length == 5 && args[4] == "--optimize";
if (!verifyAll && ((!optimize && args.Length != 4) || args[2] != "--classes"))
{
    Console.Error.WriteLine(usage);
    return 2;
}

using var il = new IlReader(args[0]);
var layout = new TypeLayout();
var verifier = new StackVerifier(layout);
var runtime = Abi.RuntimeTypes(il.Assembly);
var classes = verifyAll ? runtime : args[3].Split(',').Distinct(StringComparer.Ordinal)
    .Select(name => runtime.Single(type => type.Name == name && type.IsAbstract && type.IsSealed)).ToArray();
var methods = classes.SelectMany(type => type.GetMethods(Abi.StaticMembers))
    .Where(method => method.GetMethodBody() != null).ToArray();
var optimizer = optimize ? new Optimizer(il, methods.ToHashSet()) : null;
var writer = new AssemblyWriter();
var methodsBuilt = new List<string>();
var fieldsUsed = new SortedSet<string>(StringComparer.Ordinal);
var helpers = new SortedSet<string>(StringComparer.Ordinal);
var fieldsOwned = new Dictionary<string, bool>(StringComparer.Ordinal);
int failed = 0, localRegisters = 0, stackRegisters = 0;
foreach (var method in methods)
{
    try
    {
        var body = il.Read(method);
        if (optimizer is not null) body = optimizer.Optimize(body);
        var entries = verifier.Verify(body);
        var code = new CodeGenerator(layout, verifyAll ? new AssemblyWriter() : writer, body, entries, optimize);
        code.Generate();
        localRegisters += code.LocalRegisters;
        stackRegisters += code.StackRegisters;
        foreach (var field in code.ExternalFields) fieldsUsed.Add(field);
        foreach (var helper in code.Helpers) helpers.Add(helper);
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
    Console.WriteLine($"Experiment: {optimizer.InlinedCalls} inline sites, {optimizer.FoldedValues} folded values, "
        + $"{optimizer.SimplifiedBranches} constant branches, {localRegisters} local and {stackRegisters} evaluation register assignments.");
if (verifyAll || failed != 0)
    return failed == 0 ? 0 : 1;

foreach (var type in classes)
{
    if (type.TypeInitializer != null)
        throw new NotSupportedException($"{type.Name} has a static initializer");
    foreach (var field in type.GetFields(Abi.StaticMembers))
    {
        writer.Field(field, layout);
        fieldsOwned.Add(Abi.Symbol(field), field.IsLiteral);
    }
}
fieldsUsed.ExceptWith(fieldsOwned.Keys);
writer.Write(args[1]);
File.WriteAllLines(Path.ChangeExtension(args[1], ".layout.h"), layout.LayoutChecks(runtime));
File.WriteAllText(Path.ChangeExtension(args[1], ".json"), JsonSerializer.Serialize(new
{
    Methods = methodsBuilt,
    FieldsOwned = fieldsOwned,
    FieldsUsed = fieldsUsed,
    Helpers = helpers
}, new JsonSerializerOptions { WriteIndented = true }));
return 0;
