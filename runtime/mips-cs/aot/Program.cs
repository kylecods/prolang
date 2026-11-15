using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

if (args.Length != 1) throw new ArgumentException("Supply Portable.dll path");
var path = Path.GetFullPath(args[0]);
using var stream = File.OpenRead(path);
using var pe = new PEReader(stream);
var md = pe.GetMetadataReader();
var asm = Assembly.LoadFrom(path);
var opcodes = typeof(OpCodes).GetFields().Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => unchecked((ushort)o.Value));
var counts = new SortedDictionary<string,int>();
var types = new SortedSet<string>();
var external = new SortedDictionary<string,int>();
var sites = new List<string>();
var byrefs = new List<string>();
var excluded = new HashSet<string> { "Host", "DesktopProgram", "AbiTests", "HeapTests", "JitGoldenTests", "LoaderTests", "PlanTests" };
var translated = asm.GetTypes().Where(t => t.Namespace == "ProLang.Portable" && !excluded.Contains(t.Name) && !t.Name.Contains('<')).ToHashSet();
string T(Type? t) => t?.FullName ?? "<unknown>";
void Add(Type? t) { if (t != null) types.Add(T(t)); }
int methods = 0;
foreach (var type in translated.OrderBy(t=>t.Name)) {
 foreach (var field in type.GetFields(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance|BindingFlags.DeclaredOnly)) Add(field.FieldType);
 foreach (var m in type.GetMethods(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance|BindingFlags.DeclaredOnly).Cast<MethodBase>().Concat(type.GetConstructors(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance|BindingFlags.DeclaredOnly))) {
  var returnType = (m as MethodInfo)?.ReturnType ?? typeof(void); Add(returnType); if (returnType.IsByRef) byrefs.Add($"{type.Name}.{m.Name}: return {T(returnType)}"); foreach (var p in m.GetParameters()) { Add(p.ParameterType); if (p.ParameterType.IsByRef) byrefs.Add($"{type.Name}.{m.Name}: parameter {p.Name}: {T(p.ParameterType)}"); }
  var body = m.GetMethodBody(); if (body == null) continue; methods++;
  foreach(var l in body.LocalVariables) { Add(l.LocalType); if (l.LocalType.IsByRef) byrefs.Add($"{type.Name}.{m.Name}: local {l.LocalIndex}: {T(l.LocalType)}"); }
  var def = md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.Handle(m.MetadataToken));
  var il = pe.GetMethodBody(def.RelativeVirtualAddress).GetILBytes()!;
  for(int i=0;i<il.Length;) {
   int start=i; ushort v=il[i++]; if(v==0xfe) v=(ushort)(0xfe00|il[i++]); var op=opcodes[v];
   counts[op.Name!]=counts.GetValueOrDefault(op.Name!)+1;
   int n=op.OperandType switch { OperandType.InlineNone=>0, OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar=>1, OperandType.InlineVar=>2, OperandType.InlineI8 or OperandType.InlineR=>8, OperandType.InlineSwitch=>4+4*BitConverter.ToInt32(il,i), _=>4 };
   if (op.OperandType == OperandType.InlineMethod) { int token=BitConverter.ToInt32(il,i); var target=asm.ManifestModule.ResolveMethod(token); if(target != null && (target.DeclaringType == null || !translated.Contains(target.DeclaringType))) { var key=$"{T(target.DeclaringType)}::{target}"; external[key]=external.GetValueOrDefault(key)+1; } }
   if(op.Name is "ldelema" or "ldflda" or "switch" or "newarr" or "ldstr") sites.Add($"{type.Name}.{m.Name} IL_{start:x4}: {op.Name}");
   i+=n;
  }
 }
}
Console.WriteLine($"Translated types: {translated.Count}, methods with IL bodies: {methods}");
Console.WriteLine("\n## Opcodes"); foreach(var kv in counts) Console.WriteLine($"{kv.Key}: {kv.Value}");
Console.WriteLine("\n## Field, local, parameter and return types"); foreach(var t in types) Console.WriteLine(t);
Console.WriteLine("\n## External call targets"); foreach(var kv in external) Console.WriteLine($"{kv.Value} {kv.Key}");
Console.WriteLine("\n## Special instruction sites"); foreach(var site in sites) Console.WriteLine(site);

Console.WriteLine("\n## By-ref signatures and locals"); foreach (var entry in byrefs) Console.WriteLine(entry);


