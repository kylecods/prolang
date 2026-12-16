# 24 — Generics Upgrades & Structural Hashing

Demonstrates Milestone 3 generics features:

- Self-referential generic reference types (`class StackNode<T> { value: T; next: StackNode<T>; }`)
- Generic `imp` blocks (`imp<T> StackNode<T>` and `imp KeySlot<K, V>`) with `Type<T>->member()` calls and receiver-inferred instance calls (`s->count()`, `s->map_top(format_int)`)
- Upgraded call-site type inference across generic structs/classes, fixed arrays coerced to slices, and function types
- Built-in deterministic `prolang_hash<T>` / `prolang_equals<T>` for primitives and strings, plus structural `->hash()` / `->equals()` hooks for user `struct`/`class` types

## Run on .NET

```powershell
dotnet run --project src/ProLang/ProLang.csproj -c Release -- examples/24-generics-and-hashing/generics_and_hashing.prl -o generics_and_hashing.dll
dotnet generics_and_hashing.dll
```
