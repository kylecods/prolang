# Example 26: Collections Standard Library (`std/collections`)

Demonstrates Milestone 5's pure-ProLang collections library built on Silk-style `[T; N]` fixed arrays, `[T]` / `mut [T]` slices, `slice_alloc<T>`, generic `class` + generic `imp`, and `prolang_hash`/`prolang_equals`:

- `List<T>` (`std/collections/list`)
- `Stack<T>` (`std/collections/stack`)
- `Deque<T>` (`std/collections/deque`)
- `HashMap<K, V>` (`std/collections/hashmap`) — primitives, strings, and custom `struct` keys
- `HashSet<T>` (`std/collections/hashset`)
- `ByteBuffer` (`std/collections/bytebuf`) — little-endian binary writer/reader for MIPS/ELF/PSP
- `slice_*` utilities (`std/collections/slice`)

## Run on .NET 11

```powershell
dotnet run --project src/ProLang/ProLang.csproj -c Release -- examples/26-collections/collections_demo.prl -o collections_demo.dll
dotnet collections_demo.dll
```
