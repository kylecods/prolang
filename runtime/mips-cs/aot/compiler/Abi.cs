using System.Reflection;

internal sealed record ArgumentLocation(Type Type, int FirstWord, int Words);
internal sealed record CallLayout(bool IndirectReturn, ArgumentLocation[] Arguments, int StackBytes);
internal sealed record CallTarget(string Symbol, Type Return, Type[] Arguments, bool Host);

internal static class Abi
{
    internal const string RuntimeNamespace = "ProLang.Portable";
    internal const int RegisterArguments = 8;
    internal const int ArrayLengthOffset = -16;
    internal const BindingFlags StaticMembers = BindingFlags.Public | BindingFlags.NonPublic
        | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly HashSet<string> DesktopTypes =
        ["Host", "DesktopProgram", "AbiTests", "HeapTests", "JitGoldenTests", "LoaderTests", "PlanTests"];

    internal static Type[] RuntimeTypes(Assembly assembly) => assembly.GetTypes()
        .Where(type => type.Namespace == RuntimeNamespace
            && !DesktopTypes.Contains(type.Name) && !type.Name.Contains('<'))
        .OrderBy(type => type.Name, StringComparer.Ordinal).ToArray();

    internal static string Symbol(MemberInfo member) => $"{member.DeclaringType!.Name}_{member.Name}";

    internal static CallTarget Resolve(MethodBase method)
    {
        if (method.DeclaringType == typeof(string) && method is MethodInfo getter)
        {
            return getter.Name switch
            {
                "get_Length" => new("Host_Length", typeof(int), [typeof(string)], true),
                "get_Chars" => new("pvm_string_at", typeof(char), [typeof(string), typeof(int)], true),
                _ => throw new NotSupportedException($"string call {method}")
            };
        }

        if (method is not MethodInfo { IsStatic: true } target || target.DeclaringType?.Namespace != RuntimeNamespace)
            throw new NotSupportedException($"call target {method}");
        // This C macro supplies a fifth argument that does not occur in Portable.dll.
        if (target.DeclaringType.Name == "Host" && target.Name == "CodeReady")
            throw new NotSupportedException("Host.CodeReady requires the PSP code-ready bridge");
        return new CallTarget(Symbol(target), target.ReturnType,
            target.GetParameters().Select(parameter => parameter.ParameterType).ToArray(),
            target.DeclaringType.Name == "Host");
    }

    internal static CallLayout Locate(Type result, Type[] parameters, TypeLayout layout)
    {
        bool indirect = TypeLayout.Aggregate(result) && layout.Size(result) > 8;
        int word = indirect ? 1 : 0;
        var arguments = new List<ArgumentLocation>();
        foreach (var type in parameters)
        {
            // GCC's Allegrex EABI uses an even register pair (or an aligned stack pair)
            // for 64-bit arguments. A by-value runtime struct travels as a copy's address.
            int words = TypeLayout.Integer64(type) ? 2 : 1;
            word = TypeLayout.Align(word, words);
            arguments.Add(new ArgumentLocation(type, word, words));
            word += words;
        }
        return new CallLayout(indirect, arguments.ToArray(), Math.Max(0, word - RegisterArguments) * 4);
    }
}
