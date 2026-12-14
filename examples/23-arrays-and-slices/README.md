# 23 — Silk-Style Fixed Arrays (`[T; N]`) and Slices (`[T]` / `mut [T]`)

Demonstrates ProLang's Milestone 2 array and slice model:

- Fixed inline value arrays: `[T; N]` with compile-time constant length (`[int; 2 * 2]`), array literals (`[2, 4, 6, 8]`), repeat initializers (`[0; 4]`), and value-copy semantics on assignment/calls.
- Contiguous bounds-checked slice views: read-only `[T]` and mutable `mut [T]` with sub-slicing (`a[start..end]`, `a[..end]`, `a[start..]`, `a[..]`), `.len` / `.length()`, zero-copy coercion `[T; N] -> [T]` / `mut [T]`, and compile-time write protection on read-only `[T]`.

## Run on .NET

```powershell
dotnet run --project src/ProLang/ProLang.csproj -c Release -- examples/23-arrays-and-slices/arrays_and_slices.prl -o arrays_and_slices.dll
dotnet arrays_and_slices.dll
```

## Inspect C99 / ZeroPsp Output

```powershell
dotnet run --project src/ProLang/ProLang.csproj -c Release -- examples/23-arrays-and-slices/arrays_and_slices.prl --emit-c
dotnet run --project src/ProLang/ProLang.csproj -c Release -- examples/23-arrays-and-slices/arrays_and_slices.prl --emit-psp
```
