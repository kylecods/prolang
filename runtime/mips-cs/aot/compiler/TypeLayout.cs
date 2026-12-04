using System.Reflection;
using System.Runtime.InteropServices;

namespace ProLang.Mips.Aot
{
    internal sealed record StructLayout(int Size, int Alignment, Dictionary<FieldInfo, int> Offsets);

    internal sealed class TypeLayout
    {

        #region Fields

        private readonly Dictionary<Type, StructLayout> structs = new();

        #endregion

        #region Internal Methods

        internal static bool Aggregate(Type type) => type.IsValueType && type.Namespace == Abi.RuntimeNamespace;

        internal static int Align(int offset, int alignment) => checked((offset + alignment - 1) & -alignment);

        internal int Alignment(Type type) => Aggregate(type) ? Struct(type).Alignment : Size(type);

        internal static bool Integer32(Type type) => type == typeof(int) || type == typeof(uint)
            || type == typeof(bool) || type == typeof(byte) || type == typeof(sbyte)
            || type == typeof(short) || type == typeof(ushort) || type == typeof(char);

        internal static bool Integer64(Type type) => type == typeof(long) || type == typeof(ulong);

        // Compile these assertions with the same SDK and generated struct declarations as runtime.c.
        internal IEnumerable<string> LayoutChecks(IEnumerable<Type> modelTypes)
        {
            yield return "#include <stddef.h>";
            yield return "_Static_assert(sizeof(pvm_array_header) == 16, \"pvm array header size\");";
            yield return "_Static_assert(offsetof(pvm_array_header, info.length) == 0, \"pvm array length offset\");";
            foreach (Type type in modelTypes.Where(Aggregate))
            {
                StructLayout layout = Struct(type);
                yield return Assertion($"sizeof({type.Name})", layout.Size);
                yield return Assertion($"_Alignof({type.Name})", layout.Alignment);
                foreach ((FieldInfo field, int offset) in layout.Offsets)
                {
                    yield return Assertion($"offsetof({type.Name}, {field.Name})", offset);
                }
            }

            static string Assertion(string expression, int expected) =>
                $"_Static_assert({expression} == {expected}, \"AOT layout: {expression}\");";
        }

        internal int Offset(FieldInfo field) => Struct(field.DeclaringType!).Offsets[field];

        internal static bool Pointer(Type type) => type.IsByRef || Reference(type);

        internal static bool Reference(Type type) => type.IsSZArray || type == typeof(string);

        internal int Size(Type type)
        {
            if (type == typeof(bool) || type == typeof(byte) || type == typeof(sbyte))
            {
                return 1;
            }

            if (type == typeof(short) || type == typeof(ushort) || type == typeof(char))
            {
                return 2;
            }

            if (Pointer(type) || Integer32(type))
            {
                return 4;
            }

            if (Integer64(type))
            {
                return 8;
            }

            if (Aggregate(type))
            {
                return Struct(type).Size;
            }

            throw new NotSupportedException($"storage type {type}");
        }

        internal StructLayout Struct(Type type)
        {
            if (structs.TryGetValue(type, out StructLayout? result))
            {
                return result;
            }

            if (!Aggregate(type) || type.StructLayoutAttribute is not { Value: LayoutKind.Sequential, Pack: 0, Size: 0 })
            {
                throw new NotSupportedException($"struct layout {type}");
            }

            int offset = 0;
            int alignment = 1;
            Dictionary<FieldInfo, int> fields = new Dictionary<FieldInfo, int>();
            foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .OrderBy(field => field.MetadataToken))
            {
                int fieldAlignment = Alignment(field.FieldType);
                alignment = Math.Max(alignment, fieldAlignment);
                offset = Align(offset, fieldAlignment);
                fields.Add(field, offset);
                offset += Size(field.FieldType);
            }

            if (offset == 0)
            {
                throw new NotSupportedException($"empty struct {type}");
            }

            result = new StructLayout(Align(offset, alignment), alignment, fields);
            structs.Add(type, result);

            return result;
        }

        #endregion

    }
}

