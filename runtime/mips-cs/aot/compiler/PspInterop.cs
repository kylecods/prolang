using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace ProLang.Mips.Aot
{
    /// <summary>Metadata understood by the PSP backend. The assembly runs no interop on desktop.</summary>
    internal static partial class PspInterop
    {

        #region Fields

        private const string Namespace = "ProLang.Psp";

        #endregion

        #region Internal Methods

        internal static string? Export(MemberInfo member) =>
            PlatformType(member.DeclaringType!) && Attribute(member, "Export") is { } data
                ? SymbolName((string)data.ConstructorArguments[0].Value!) : null;

        internal static bool Inline(MethodInfo method) => PlatformType(method.DeclaringType!) && Attribute(method, "Inline") != null;

        internal static bool IsDefinition(MethodInfo method) => method.GetMethodBody() != null &&
            !(PlatformType(method.DeclaringType!) && (Attribute(method, "Import") != null || Attribute(method, "Intrinsic") != null));

        internal static bool IsPlatformAssembly(Assembly assembly) => Module(assembly) != null;

        internal static bool PlatformType(Type type) => type.Namespace == Namespace;

        internal static Type[] PlatformTypes(Assembly assembly) => assembly.GetTypes().Where(type =>
            PlatformType(type) && type.IsClass && type.IsAbstract && type.IsSealed).OrderBy(type => type.Name).ToArray();

        internal static CallTarget? Resolve(MethodInfo method, Type[] arguments)
        {
            if (!PlatformType(method.DeclaringType!))
            {
                return null;
            }

            if (Attribute(method, "Import") is { } import)
            {
                return new CallTarget(SymbolName((string)import.ConstructorArguments[0].Value!), method.ReturnType, arguments);
            }

            if (Attribute(method, "Intrinsic") is not { } intrinsic)
            {
                return new CallTarget(Abi.Symbol(method), method.ReturnType, arguments);
            }

            string operation = (string)intrinsic.ConstructorArguments[0].Value!;
            string? symbol = (string?)intrinsic.ConstructorArguments[1].Value;

            return new CallTarget(Abi.Symbol(method), method.ReturnType, arguments, Intrinsic:
                new PspIntrinsic(operation, symbol == null ? null : SymbolName(symbol)));
        }

        internal static bool UseIr(MethodInfo method) => PlatformType(method.DeclaringType!) &&
            method.DeclaringType!.Name is "Arrays" or "Code" or "PspText" or "Display" or "ConsoleGrid";

        internal static void WriteModule(AssemblyWriter writer, Assembly assembly)
        {
            IList<CustomAttributeTypedArgument> arguments = Module(assembly)!.ConstructorArguments;
            string name = (string)arguments[0].Value!;
            if (name.Length > 27 || name.Any(c => c is '\0' or > '\x7f'))
            {
                throw new NotSupportedException("PSP module name must fit 27 ASCII bytes");
            }

            writer.Emit(".section .rodata.sceModuleInfo,\"a\",@progbits\n.p2align 4\n.globl module_info\nmodule_info:");
            writer.Emit($".half {arguments[1].Value}\n.byte {arguments[3].Value},{arguments[2].Value}");
            writer.Emit($".byte {string.Join(",", Encoding.ASCII.GetBytes(name))}\n.space {28 - name.Length}");
            writer.Emit(".word _gp,__lib_ent_top,__lib_ent_bottom,__lib_stub_top,__lib_stub_bottom");
            writer.Emit(".size module_info,.-module_info\n.data\n.p2align 2");
            Startup("sce_newlib_attribute", 4);
            Startup("sce_newlib_stack_kb_size", 5);
            Startup("sce_newlib_heap_kb_size", 6);

            void Startup(string symbol, int index) => writer.Emit($".globl {symbol}\n{symbol}:\n.word {arguments[index].Value}");
        }

        internal static bool WriteStorage(AssemblyWriter writer, FieldInfo field)
        {
            if (!PlatformType(field.DeclaringType!))
            {
                return false;
            }

            if (Attribute(field, "Storage") is not { } storage)
            {
                return false;
            }

            int size = (int)storage.ConstructorArguments[0].Value!;
            int alignment = (int)storage.ConstructorArguments[1].Value!;
            string? hex = (string?)storage.ConstructorArguments[2].Value;
            if (field.FieldType != typeof(uint) || field.IsLiteral || size < 4 || alignment < 4 ||
                (alignment & (alignment - 1)) != 0)
            {
                throw new NotSupportedException($"PSP storage declaration {field}");
            }

            byte[] contents = hex == null ? [] : Convert.FromHexString(hex);
            if (contents.Length > size)
            {
                throw new NotSupportedException($"PSP storage contents exceed {size}");
            }

            string symbol = Abi.Symbol(field);
            writer.Emit(contents.Length == 0 ? ".bss" : ".section .rodata,\"a\",@progbits");
            writer.Emit($".balign {alignment}\n.globl {symbol}\n.type {symbol},@object\n.size {symbol},{size}\n{symbol}:");
            foreach (byte[] row in contents.Chunk(16))
            {
                writer.Emit($".byte {string.Join(",", row)}");
            }

            if (size > contents.Length)
            {
                writer.Emit($".space {size - contents.Length}");
            }

            return true;
        }

        #endregion

        #region Private Methods

        private static CustomAttributeData? Attribute(MemberInfo member, string name) =>
            member.CustomAttributes.SingleOrDefault(data => data.AttributeType.FullName == $"{Namespace}.Psp{name}Attribute");

        [GeneratedRegex(@"\A[A-Za-z_][A-Za-z0-9_]*\z", RegexOptions.CultureInvariant)]
        private static partial Regex Identifier();

        private static CustomAttributeData? Module(Assembly assembly) =>
            assembly.CustomAttributes.SingleOrDefault(data => data.AttributeType.FullName == $"{Namespace}.PspModuleAttribute");

        private static string SymbolName(string name) => Identifier().IsMatch(name) ? name :
            throw new NotSupportedException($"Invalid PSP symbol {name}");

        #endregion

    }

    internal sealed record PspIntrinsic(string Operation, string? Symbol);
}

