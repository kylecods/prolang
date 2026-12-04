using System.Reflection;

namespace ProLang.Mips.Aot
{
    internal sealed record ArgumentLocation(Type Type, int FirstWord, int Words);

    internal sealed record CallLayout(bool IndirectReturn, ArgumentLocation[] Arguments, int StackBytes);

    internal sealed record BridgeArgument(Type Type, string StaticField);

    internal sealed record HostBridge(string Symbol, params BridgeArgument[] ExtraArguments);

    internal sealed record CallTarget(string Symbol, Type Return, Type[] Arguments, HostBridge? Bridge = null, PspIntrinsic? Intrinsic = null)
    {

        #region Properties

        internal Type[] NativeArguments => Bridge is null ? Arguments :
            [.. Arguments, .. Bridge.ExtraArguments.Select(argument => argument.Type)];

        #endregion

    }

    internal static class Abi
    {

        #region Fields

        internal const int ArrayLengthOffset = -16;
        internal const int RegisterArguments = 8;
        internal const string RuntimeNamespace = "ProLang.Portable";
        internal const BindingFlags StaticMembers = BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.Static | BindingFlags.DeclaredOnly;

        private static readonly HashSet<string> DesktopTypes =
            ["Host", "DesktopProgram", "AbiTests", "HeapTests", "JitGoldenTests", "LoaderTests", "PlanTests"];

        private static readonly Dictionary<(string Type, string Member), HostBridge> HostBridges = new()
        {
            [(RuntimeNamespace + ".Host", "Ascii")] = new("Host_Ascii"),
            [(RuntimeNamespace + ".Host", "Buttons")] = new("Host_Buttons"),
            [(RuntimeNamespace + ".Host", "Call")] = new("Host_Call"),
            [(RuntimeNamespace + ".Host", "Clear")] = new("Host_Clear"),
            [(RuntimeNamespace + ".Host", "CodeReady")] = new("pvm_code_ready", new BridgeArgument(typeof(byte[]), "Metadata_Image")),
            [(RuntimeNamespace + ".Host", "Collected")] = new("Host_Collected"),
            [(RuntimeNamespace + ".Host", "CollectStats")] = new("Host_CollectStats"),
            [(RuntimeNamespace + ".Host", "Counter")] = new("Host_Counter"),
            [(RuntimeNamespace + ".Host", "Fail")] = new("Host_Fail"),
            [(RuntimeNamespace + ".Host", "GlobalSlot")] = new("Host_GlobalSlot"),
            [(RuntimeNamespace + ".Host", "Helper")] = new("Host_Helper"),
            [(RuntimeNamespace + ".Host", "Init")] = new("Host_Init"),
            [(RuntimeNamespace + ".Host", "Length")] = new("Host_Length"),
            [(RuntimeNamespace + ".Host", "Line")] = new("Host_Line"),
            [(RuntimeNamespace + ".Host", "MethodSlot")] = new("Host_MethodSlot"),
            [(RuntimeNamespace + ".Host", "Millis")] = new("Host_Millis"),
            [(RuntimeNamespace + ".Host", "Number")] = new("Host_Number"),
            [(RuntimeNamespace + ".Host", "Present")] = new("Host_Present"),
            [(RuntimeNamespace + ".Host", "Rect")] = new("Host_Rect"),
            [(RuntimeNamespace + ".Host", "ReleaseChars")] = new("Host_ReleaseChars"),
            [(RuntimeNamespace + ".Host", "ReleaseInts")] = new("Host_ReleaseInts"),
            [(RuntimeNamespace + ".Host", "ReleaseOps")] = new("Host_ReleaseOps"),
            [(RuntimeNamespace + ".Host", "ReleaseVals")] = new("Host_ReleaseVals"),
            [(RuntimeNamespace + ".Host", "ReleaseWords")] = new("Host_ReleaseWords"),
            [(RuntimeNamespace + ".Host", "Reset")] = new("Host_Reset"),
            [(RuntimeNamespace + ".Host", "Sleep")] = new("Host_Sleep"),
            [(RuntimeNamespace + ".Host", "Text")] = new("Host_Text"),
            [(RuntimeNamespace + ".Host", "Vsync")] = new("Host_Vsync"),
            [(RuntimeNamespace + ".Host", "Write")] = new("Host_Write"),
            [("System.String", "get_Chars")] = new("pvm_string_at"),
            [("System.String", "get_Length")] = new("Host_Length")
        };

        #endregion

        #region Internal Methods

        internal static CallLayout Locate(Type result, Type[] parameters, TypeLayout layout)
        {
            bool indirect = TypeLayout.Aggregate(result) && layout.Size(result) > 8;
            int word = indirect ? 1 : 0;
            List<ArgumentLocation> arguments = new List<ArgumentLocation>();
            foreach (Type type in parameters)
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

        internal static CallTarget Resolve(MethodBase method)
        {
            if (method is not MethodInfo target || target.DeclaringType is not { FullName: { } typeName } declaringType)
            {
                throw new NotSupportedException($"call target {method}");
            }

            Type[] parameters = target.GetParameters().Select(parameter => parameter.ParameterType).ToArray();
            if (HostBridges.TryGetValue((typeName, target.Name), out HostBridge? bridge))
            {
                return new CallTarget(bridge.Symbol, target.ReturnType,
                    target.IsStatic ? parameters : [declaringType, .. parameters], bridge);
            }

            if (target.IsStatic && PspInterop.Resolve(target, parameters) is { } platform)
            {
                return platform;
            }

            if (!target.IsStatic || declaringType.Namespace != RuntimeNamespace || declaringType.Name == "Host")
            {
                throw new NotSupportedException($"unmapped call target {typeName}.{target.Name}");
            }

            return new CallTarget(Symbol(target), target.ReturnType, parameters);
        }

        internal static Type[] RuntimeTypes(Assembly assembly) => assembly.GetTypes()
            .Where(type => type.Namespace == RuntimeNamespace
                && !DesktopTypes.Contains(type.Name) && !type.Name.Contains('<'))
            .OrderBy(type => type.Name, StringComparer.Ordinal).ToArray();

        internal static string Symbol(MemberInfo member) => PspInterop.Export(member) ?? $"{member.DeclaringType!.Name}_{member.Name}";

        #endregion

    }
}

