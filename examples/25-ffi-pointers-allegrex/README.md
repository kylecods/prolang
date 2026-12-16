# Example 25: Native FFI, Raw Pointers, and Allegrex Intrinsics

Demonstrates Milestone 4 features in ProLang:

- **`extern func` declarations** annotated with `@[extern(...)]` (native C/Win32 P/Invoke) or `@[psp_import(module = ..., nid = ...)]` (PSP kernel/user NID imports).
- **Raw unmanaged pointers (`*T` / `*mut T`)** with `&x`, `&mut x`, postfix `p.*` and prefix `*p` dereference, read-only enforcement on `*T`, pointer arithmetic (`p + n`, `p - n`, `p += n`), pointer indexing (`p[i]`), `null` comparisons, and integer ↔ pointer `as` casts.
- **All 14 PSP Allegrex hardware intrinsics**: `allegrex_ext`, `allegrex_ins`, `allegrex_rotr`, `allegrex_bitrev`, `allegrex_seb`, `allegrex_seh`, `allegrex_wsbh`, `allegrex_wsbw`, `allegrex_min`, `allegrex_max`, `allegrex_clz`, `allegrex_clo`, `allegrex_madd`, and `allegrex_msub`.

## Run on .NET 11

```powershell
dotnet run --project src/ProLang/ProLang.csproj -c Release -- examples/25-ffi-pointers-allegrex/ffi_pointers_allegrex.prl -o ffi_pointers_allegrex.dll
dotnet ffi_pointers_allegrex.dll
```
