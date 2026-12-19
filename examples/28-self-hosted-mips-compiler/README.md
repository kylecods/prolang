# Example 28: Self-Hosted ProLang Compiler Targeting MIPS32r1 + PSP Allegrex

Demonstrates Milestone 7's pure-ProLang Stage-1 compiler (`compiler/`):

- **Lexer & Parser** (`compiler/token.prl`, `compiler/ast.prl`, `compiler/parser.prl`)
- **Shared IR lowering & MIPS32r1 / PSP Allegrex backend** (`compiler/ir_lower.prl`, `compiler/mips_backend.prl`) lowering `allegrex_*` intrinsics to single hardware instructions (`ext`, `ins`, `rotr`, `bitrev`, `seb`, `seh`, `wsbh`, `wsbw`, `min`, `max`, `clz`, `clo`, `madd`, `msub`)
- **Milestone 6 Disassembler & Structural Validator** (`std/mips/disasm`) checking every emitted instruction
- **ELF32-LE MIPS Relocatable Object Writer** (`compiler/elf_writer.prl`) with `.text`, `.rel.text` (`R_MIPS_26`), `.symtab`, `.strtab`, and `.sceNid.table`
- **MIPS32r1 + PSP Allegrex VM** (`compiler/mips_vm.prl`) executing the emitted machine code end-to-end

## Run on .NET 11

```powershell
dotnet run --project src/ProLang/ProLang.csproj -c Release -- examples/28-self-hosted-mips-compiler/self_hosted_mips_demo.prl -o self_hosted_mips_demo.dll
dotnet self_hosted_mips_demo.dll
```
