# Portable C99 Bootstrap Artifact (`prolangc_bootstrap.c`)

`prolangc_bootstrap.c` is a single, self-contained ISO C99 source file emitted directly by `prolangc` via its target-independent IR backend (`compiler/c_backend.prl`, `--format c`).

It solves the fresh-clone compiler bootstrap problem (Zig model) with **zero binary blobs in git** and **zero `.NET` / Stage-0 dependency**:

```powershell
# On a fresh git clone (no prolangc-native.exe on disk yet):
pwsh -NoProfile -File compiler/build.ps1

# Or force a clean cold-start bootstrap from C99 at any time:
pwsh -NoProfile -File compiler/build.ps1 -FromBootstrapC

# Refresh prolangc_bootstrap.c after compiler changes:
pwsh -NoProfile -File compiler/build.ps1 -UpdateBootstrapC
```

### How It Works
1. `compiler/build.ps1` compiles `prolangc_bootstrap.c` with any available C99 compiler on `PATH` (`zig cc`, `clang`, `gcc`, `cc`, or MSVC `cl.exe`) into a temporary seed executable.
2. The C seed compiles `compiler/prolang.json` into native Windows x86-64 PE32+ **Stage-A**.
3. **Stage-A** compiles `compiler/prolang.json` into **Stage-B** and asserts `SHA-256(Stage-A) === SHA-256(Stage-B)` (bit-for-bit identical to a native-to-native build).
4. The temporary C seed is deleted and `artifacts/prolangc/prolangc-native.exe` is promoted as the verified native compiler.
