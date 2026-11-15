using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;

if (args.Length != 2) throw new ArgumentException("usage: Aot Portable.dll output.s");
var path=Path.GetFullPath(args[0]); using var fs=File.OpenRead(path); using var pe=new PEReader(fs); var md=pe.GetMetadataReader(); var asm=Assembly.LoadFrom(path);
var ops=typeof(OpCodes).GetFields().Where(f=>f.FieldType==typeof(OpCode)).Select(f=>(OpCode)f.GetValue(null)!).ToDictionary(x=>unchecked((ushort)x.Value));
var output = new StringBuilder(".set noreorder\n.text\n"); var strings=new Dictionary<string,string>(); int unique=0;
void Emit(string s) => output.AppendLine(s);
string Str(string s) { if(s.Any(c=>c==0||c>127)) throw new Exception("non-ASCII string"); if(!strings.TryGetValue(s,out var label)) strings[s]=label=$".LC{strings.Count}"; return label; }
string Label(string fn,int n)=>$".L{fn}_{n:x4}";
void Push(string reg) { Emit($"sw {reg},0($s0)"); Emit("addiu $s0,$s0,4"); }
void Pop(string reg) { Emit("addiu $s0,$s0,-4"); Emit($"lw {reg},0($s0)"); }
foreach(var pair in new[]{("Arithmetic","MakeInt32"),("Arithmetic","IsTruthy"),("Arithmetic","ExpectInt32"),("Metadata","ReadU8"),("Arithmetic","Binary")}) {
 var m=asm.GetType("ProLang.Portable."+pair.Item1)!.GetMethod(pair.Item2,BindingFlags.Static|BindingFlags.NonPublic)!; string fn=pair.Item1+"_"+pair.Item2;
 var def=md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.Handle(m.MetadataToken)); var body=pe.GetMethodBody(def.RelativeVirtualAddress); var il=body.GetILBytes()!; if (body.MaxStack > 54 || m.GetParameters().Length > 8 || m.GetMethodBody()!.LocalVariables.Count > 1) throw new NotSupportedException("frame shape: " + fn);
 Emit($".globl {fn}\n.type {fn}, @function\n.ent {fn}\n{fn}:"); Emit("addiu $sp,$sp,-256\nsw $ra,252($sp)\nsw $s0,248($sp)\naddiu $s0,$sp,32");
 for(int a=0;a<m.GetParameters().Length;a++) Emit($"sw ${4+a},{4*a}($sp)");
 for(int i=0;i<il.Length;) {
  int pos=i; ushort k=il[i++]; if(k==254)k=(ushort)(0xfe00|il[i++]); var op=ops[k]; string name=op.Name!;
  int n=op.OperandType switch{OperandType.InlineNone=>0,OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar=>1,OperandType.InlineVar=>2,OperandType.InlineI8 or OperandType.InlineR=>8,OperandType.InlineSwitch=>4+4*BitConverter.ToInt32(il,i),_=>4}; int v=n==0?0:n==1?il[i]:BitConverter.ToInt32(il,i); int next=i+n;
  Emit($"{Label(fn,pos)}: # {name}");
  if(name.StartsWith("ldarg.")){int a=int.Parse(name[6..]);Emit($"lw $t0,{4*a}($sp)");Push("$t0");}
  else if(name.StartsWith("ldc.i4.") && name != "ldc.i4.s"){int c=name[7..]=="m1"?-1:int.Parse(name[7..]);Emit($"li $t0,{c}");Push("$t0");}
  else if(name is "ldc.i4" or "ldc.i4.s"){Emit($"li $t0,{(name.EndsWith(".s")?(sbyte)v:v)}");Push("$t0");}
  else if(name=="ldloca.s"){if(v!=0)throw new Exception("local");Emit("addiu $t0,$sp,16");Push("$t0");}
  else if(name=="ldloc.0"){if(pair.Item2=="MakeInt32") Emit("addiu $t0,$sp,16"); else Emit("lw $t0,16($sp)");Push("$t0");}
  else if(name=="stloc.0"){Pop("$t0");Emit("sw $t0,16($sp)");}
  else if(name=="initobj"){Pop("$t0");Emit("sw $zero,0($t0)\nsw $zero,4($t0)");}
  else if(name=="ldfld"){var f=(FieldInfo)asm.ManifestModule.ResolveField(v)!;int off=f.Name switch {"Kind"=>0,"Data"=>4,_=>throw new Exception("field")};Pop("$t0");Emit($"lw $t0,{off}($t0)");Push("$t0");}
  else if(name=="stfld"){var f=(FieldInfo)asm.ManifestModule.ResolveField(v)!;int off=f.Name switch {"Kind"=>0,"Data"=>4,_=>throw new Exception("field")};Pop("$t1");Pop("$t0");Emit($"sw $t1,{off}($t0)");}
  else if(name=="ldsfld"){var f=asm.ManifestModule.ResolveField(v)!;if(f.Name!="Image")throw new Exception("static field");Emit("la $t0,Metadata_Image\nlw $t0,0($t0)");Push("$t0");}
  else if(name=="ldstr"){Emit($"la $t0,{Str(asm.ManifestModule.ResolveString(v))}");Push("$t0");}
  else if(name=="pop"){Pop("$t0");}
  else if(name=="call"){var target=asm.ManifestModule.ResolveMethod(v)!; int count=target.GetParameters().Length; for(int a=count-1;a>=0;a--) Pop("$"+(4+a)); string dest=target.DeclaringType!.Name+"_"+target.Name; if(dest is not ("Runtime_Fail" or "Metadata_Consume")) throw new Exception("call "+dest); Emit($"jal {dest}\nnop");Push("$v0");}
  else if(name=="ldelem.u1"){Pop("$t1");Pop("$t0");string ok=$".Lok{unique++}", valid=$".Lok{unique++}";Emit($"bne $t0,$zero,{ok}\nnop\nla $a0,{Str("null array")}\njal Runtime_Fail\nnop\n{ok}:\nlw $t2,-16($t0)\nsltu $t2,$t1,$t2\nbne $t2,$zero,{valid}\nnop\nla $a0,{Str("array index out of bounds")}\njal Runtime_Fail\nnop\n{valid}:\naddu $t0,$t0,$t1\nlbu $t0,0($t0)");Push("$t0");}
  else if(name is "add" or "sub" or "mul" or "and" or "or" or "xor" or "shl" or "shr" or "shr.un" or "cgt" or "cgt.un" or "clt" or "clt.un" or "div" or "div.un" or "rem" or "rem.un") { Pop("$t1");Pop("$t0"); string x=name switch {"add"=>"addu $t0,$t0,$t1","sub"=>"subu $t0,$t0,$t1","mul"=>"mult $t0,$t1\nmflo $t0","and"=>"and $t0,$t0,$t1","or"=>"or $t0,$t0,$t1","xor"=>"xor $t0,$t0,$t1","shl"=>"sllv $t0,$t0,$t1","shr"=>"srav $t0,$t0,$t1","shr.un"=>"srlv $t0,$t0,$t1","cgt"=>"slt $t0,$t1,$t0","cgt.un"=>"sltu $t0,$t1,$t0","clt"=>"slt $t0,$t0,$t1","clt.un"=>"sltu $t0,$t0,$t1","div"=>"div $zero,$t0,$t1\nmflo $t0","div.un"=>"divu $zero,$t0,$t1\nmflo $t0","rem"=>"div $zero,$t0,$t1\nmfhi $t0",_=>"divu $zero,$t0,$t1\nmfhi $t0"};Emit(x);Push("$t0"); }
  else if(name is "br.s" or "br"){int delta=n==1?(sbyte)v:v;Emit($"b {Label(fn,next+delta)}\nnop");}
  else if(name is "brtrue.s" or "brfalse.s"){Pop("$t0");Emit($"{(name=="brtrue.s"?"bne":"beq")} $t0,$zero,{Label(fn,next+(sbyte)v)}\nnop");}
  else if(name is "beq.s" or "bne.un.s"){Pop("$t1");Pop("$t0");Emit($"{(name=="beq.s"?"beq":"bne")} $t0,$t1,{Label(fn,next+(sbyte)v)}\nnop");}
  else if(name=="switch"){Pop("$t0"); for(int j=0;j<v;j++)Emit($"li $t1,{j}\nbeq $t0,$t1,{Label(fn,next+BitConverter.ToInt32(il,i+4+4*j))}\nnop");}
  else if(name=="ret"){Pop("$v0");if(pair.Item2=="MakeInt32")Emit("lw $v1,4($v0)\nlw $v0,0($v0)");Emit("lw $ra,252($sp)\nlw $s0,248($sp)\njr $ra\naddiu $sp,$sp,256");}
  else throw new NotSupportedException($"{fn} IL_{pos:x4}: {name}");
  i=next;
 }
 Emit($".end {fn}\n.size {fn},.-{fn}");
}
Emit(".section .rodata"); foreach(var (str,label) in strings) Emit($"{label}:\n.byte {string.Join(",",str.Select(c=>(int)c).Append(0))}");
File.WriteAllText(args[1],output.ToString(),new UTF8Encoding(false));


