# 22 — Attributes (`@[...]`)

Demonstrates ProLang's `@[...]` attribute syntax (Milestone 1) across declarations, fields, enum members, globals, `imp` blocks, parameters, and generics.

## Examples

- [`attributes.prl`](attributes.prl) — Layout (`@[packed]`, `@[align(4 * 4)]`, `@[offset(N)]`), linkage (`@[section(".bss")]`, `@[export("...")]`), inlining (`@[inline]`, `@[inline("always")]`, `@[inline("never")]`, `@[noinline]`), metadata (`@[deprecated("...")]`, `@[unused]`, custom repeatable `@[tag(...)]`), and validated FFI/PSP attributes (`@[extern(...)]`, `@[psp_import(...)]`). Compiles cleanly on `.NET MSIL`, `--emit-c`, and `--emit-psp`.
- [`generic_attributes.prl`](generic_attributes.prl) — Attribute propagation across monomorphized generic structs (`@[packed] struct TaggedValue<T>`) and generic functions (`@[inline] func unwrap<T>(...)`).

## Run on .NET

```powershell
dotnet run --project src/ProLang/ProLang.csproj -c Release -- examples/22-attributes/attributes.prl -o attributes.dll
dotnet attributes.dll

dotnet run --project src/ProLang/ProLang.csproj -c Release -- examples/22-attributes/generic_attributes.prl -o generic_attributes.dll
dotnet generic_attributes.dll
```

## Inspect C99 / ZeroPsp Output

```powershell
dotnet run --project src/ProLang/ProLang.csproj -c Release -- examples/22-attributes/attributes.prl --emit-c
dotnet run --project src/ProLang/ProLang.csproj -c Release -- examples/22-attributes/attributes.prl --emit-psp
```
