using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace ProLang.Mips.Aot.Inventory
{
    internal static class Program
    {

        #region Private Methods

        private static int Main(string[] args)
        {
            if (args.Length != 1)
            {
                throw new ArgumentException("Supply Portable.dll path");
            }

            string path = Path.GetFullPath(args[0]);
            using FileStream stream = File.OpenRead(path);
            using PEReader pe = new PEReader(stream);
            MetadataReader md = pe.GetMetadataReader();
            Assembly asm = Assembly.LoadFrom(path);
            Dictionary<ushort, OpCode> opcodes = typeof(OpCodes).GetFields().Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => unchecked((ushort)o.Value));
            SortedDictionary<string, int> counts = new SortedDictionary<string, int>();
            SortedSet<string> types = new SortedSet<string>();
            SortedDictionary<string, int> external = new SortedDictionary<string, int>();
            List<string> sites = new List<string>();
            List<string> byrefs = new List<string>();
            HashSet<string> excluded = new HashSet<string> { "Host", "DesktopProgram", "AbiTests", "HeapTests", "JitGoldenTests", "LoaderTests", "PlanTests" };
            HashSet<Type> translated = asm.GetTypes().Where(t => t.Namespace == "ProLang.Portable" && !excluded.Contains(t.Name) && !t.Name.Contains('<')).ToHashSet();
            static string T(Type? t) => t?.FullName ?? "<unknown>";
            void Add(Type? t)
            {
                if (t != null)
                {
                    types.Add(T(t));
                }
            }

            int methods = 0;
            foreach (Type type in translated.OrderBy(t => t.Name))
            {
                foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    Add(field.FieldType);
                }

                foreach (MethodBase m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly).Cast<MethodBase>().Concat(type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)))
                {
                    Type returnType = (m as MethodInfo)?.ReturnType ?? typeof(void);
                    Add(returnType);
                    if (returnType.IsByRef)
                    {
                        byrefs.Add($"{type.Name}.{m.Name}: return {T(returnType)}");
                    }

                    foreach (ParameterInfo p in m.GetParameters())
                    {
                        Add(p.ParameterType);
                        if (p.ParameterType.IsByRef)
                        {
                            byrefs.Add($"{type.Name}.{m.Name}: parameter {p.Name}: {T(p.ParameterType)}");
                        }
                    }

                    System.Reflection.MethodBody? body = m.GetMethodBody();
                    if (body == null)
                    {
                        continue;
                    }

                    methods++;
                    foreach (LocalVariableInfo l in body.LocalVariables)
                    {
                        Add(l.LocalType);
                        if (l.LocalType.IsByRef)
                        {
                            byrefs.Add($"{type.Name}.{m.Name}: local {l.LocalIndex}: {T(l.LocalType)}");
                        }
                    }

                    MethodDefinition def = md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.Handle(m.MetadataToken));
                    byte[] il = pe.GetMethodBody(def.RelativeVirtualAddress).GetILBytes()!;
                    for (int i = 0; i < il.Length;)
                    {
                        int start = i;
                        ushort v = il[i++];
                        if (v == 0xfe)
                        {
                            v = (ushort)(0xfe00 | il[i++]);
                        }

                        OpCode op = opcodes[v];
                        counts[op.Name!] = counts.GetValueOrDefault(op.Name!) + 1;
                        int n = op.OperandType switch
                        {
                            OperandType.InlineNone => 0,
                            OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                            OperandType.InlineVar => 2,
                            OperandType.InlineI8 or OperandType.InlineR => 8,
                            OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, i),
                            _ => 4
                        };
                        if (op.OperandType == OperandType.InlineMethod)
                        {
                            int token = BitConverter.ToInt32(il, i);
                            MethodBase? target = asm.ManifestModule.ResolveMethod(token);
                            if (target != null && (target.DeclaringType == null || !translated.Contains(target.DeclaringType)))
                            {
                                string key = $"{T(target.DeclaringType)}::{target}";
                                external[key] = external.GetValueOrDefault(key) + 1;
                            }
                        }

                        if (op.Name is "ldelema" or "ldflda" or "switch" or "newarr" or "ldstr")
                        {
                            sites.Add($"{type.Name}.{m.Name} IL_{start:x4}: {op.Name}");
                        }

                        i += n;
                    }
                }
            }

            Console.WriteLine($"Translated types: {translated.Count}, methods with IL bodies: {methods}");
            Console.WriteLine("\n## Opcodes");
            foreach (KeyValuePair<string, int> kv in counts)
            {
                Console.WriteLine($"{kv.Key}: {kv.Value}");
            }

            Console.WriteLine("\n## Field, local, parameter and return types");
            foreach (string t in types)
            {
                Console.WriteLine(t);
            }

            Console.WriteLine("\n## External call targets");
            foreach (KeyValuePair<string, int> kv in external)
            {
                Console.WriteLine($"{kv.Value} {kv.Key}");
            }

            Console.WriteLine("\n## Special instruction sites");
            foreach (string site in sites)
            {
                Console.WriteLine(site);
            }

            Console.WriteLine("\n## By-ref signatures and locals");
            foreach (string entry in byrefs)
            {
                Console.WriteLine(entry);
            }

            return 0;
        }

        #endregion

    }
}

