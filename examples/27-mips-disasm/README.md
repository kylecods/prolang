# Example 27: Pure-ProLang MIPS32r1 + PSP Allegrex Disassembler

Demonstrates Milestone 6's pure-ProLang MIPS32r1 + PSP Allegrex + COP1 single-precision FPU encoder (`std/mips/enc`), two-layer disassembler (`std/mips/disasm`), and structural instruction-stream validator.

## Run on .NET 11

```powershell
dotnet run --project src/ProLang/ProLang.csproj -c Release -- examples/27-mips-disasm/mips_disasm_demo.prl -o mips_disasm_demo.dll
dotnet mips_disasm_demo.dll
```

## Standalone Disassembler CLI

```powershell
dotnet run --project src/ProLang/ProLang.csproj -c Release -- tools/mips-disasm/main.prl -o mips-disasm.dll
dotnet mips-disasm.dll --base 08900000 --validate 7c827a00 7c82ba04 03e00008 00000000
```
