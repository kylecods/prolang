using System.Collections.Immutable;

using ProLang.Intermediate;
using ProLang.Interop;
using ProLang.Parse;
using ProLang.Symbols;
using ProLang.Symbols.Modules;
using ProLang.Syntax;
using ProLang.Text;

namespace ProLang.Compiler
{
    public sealed class ProLangCompilation
    {

        #region Fields

        private BoundGlobalScope? _globalScope;

        private readonly ImmutableArray<Diagnostic> _importDiagnostics;

        private readonly ImmutableHashSet<string> _importedModules;

        /// <summary>
        /// Full paths of DLLs that were resolved from the compiler's lib/ directory.
        /// These are copied next to the output assembly at emit time so the compiled
        /// program can find them at runtime without any manual deployment step.
        /// </summary>
        private readonly ImmutableHashSet<string> _libAssemblyPaths;

        private BoundProgram? _program;

        private readonly BindingRecorder? _recorder;

        private SemanticModel? _semanticModel;

        #endregion

        #region Properties

        /// <summary>The enums declared anywhere in this program's import graph.</summary>
        public ImmutableArray<EnumSymbol> EnumTypes => GlobalScope.EnumTypes;

        public ImmutableArray<FunctionSymbol> Functions => GlobalScope.Functions;

        /// <summary>
        /// The modules this program imported, in the form they were written.
        /// </summary>
        /// <remarks>
        /// Completion needs this to tell the truth. The binder's root scope only declares the builtins
        /// of modules a program actually imported, so <c>print</c> is not in scope without
        /// <c>import "io"</c> — and a completion list that ignores that offers programs that will not
        /// compile.
        /// </remarks>
        public ImmutableHashSet<string> ImportedModules => _importedModules;

        public bool IsScript { get; }

        public FunctionSymbol? MainFunction => GlobalScope.MainFunction;

        public ProLangCompilation? Previous { get; }

        /// <summary>The structs declared anywhere in this program's import graph.</summary>
        public ImmutableArray<StructSymbol> StructTypes => GlobalScope.StructTypes;

        public ImmutableArray<SyntaxTree> SyntaxTrees { get; }

        public ImmutableArray<VariableSymbol> Variables => GlobalScope.Variables;

        internal BoundGlobalScope GlobalScope
        {
            get
            {
                if (_globalScope is null)
                {
                    BoundGlobalScope globalScope = Binder.BindGlobalScope(IsScript, Previous?.GlobalScope, SyntaxTrees, _importedModules, _recorder);

                    Interlocked.CompareExchange(ref _globalScope, globalScope, null);
                }

                return _globalScope;
            }
        }

        #endregion

        #region Constructors

        private ProLangCompilation(bool isScript, ProLangCompilation? previous, ImmutableArray<Diagnostic> importDiagnostics, ImmutableHashSet<string> importedModules, ImmutableHashSet<string> libAssemblyPaths, bool recordBindings, params SyntaxTree[] syntaxTrees)
        {
            IsScript = isScript;
            Previous = previous;
            SyntaxTrees = syntaxTrees.ToImmutableArray();
            _importDiagnostics = importDiagnostics;
            _importedModules = importedModules;
            _libAssemblyPaths = libAssemblyPaths;
            _recorder = recordBindings ? new BindingRecorder() : null;
        }

        #endregion

        #region Public Methods

        public static ProLangCompilation Create(params SyntaxTree[] syntaxTrees) =>
            Create([], syntaxTrees);

        /// <summary>
        /// Creates a compilation with additional assembly references from the command line.
        /// </summary>
        /// <param name="references">
        /// Values of the <c>-r</c> option. Each accepts the same shapes as an <c>assembly:</c>
        /// import: a bare name, a path to a <c>.dll</c>, or a <c>.csproj</c>.
        /// </param>
        /// <remarks>
        /// References given here are loaded exactly as an import would load them, so their
        /// namespaces are visible to the binder. Previously <c>-r</c> reached only the emitter, which
        /// meant a referenced type resolved during code generation but was rejected during binding as
        /// undefined — the flag looked like it worked and then did not.
        /// </remarks>
        public static ProLangCompilation Create(string[] references, params SyntaxTree[] syntaxTrees)
        {
            ArgumentNullException.ThrowIfNull(references);
            ArgumentNullException.ThrowIfNull(syntaxTrees);

            var (resolved, diagnostics, importedModules, libAssemblyPaths) =
                ResolveAllImports(syntaxTrees.ToImmutableArray(), references);

            return new ProLangCompilation(isScript: false, previous: null, diagnostics, importedModules, libAssemblyPaths, recordBindings: false, resolved.ToArray());
        }

        /// <summary>
        /// Creates a compilation that also remembers what each name in the source resolved to.
        /// </summary>
        /// <param name="references">As for <see cref="Create(string[], SyntaxTree[])"/>.</param>
        /// <param name="syntaxTrees">The roots of the program. Imports are resolved from them as usual.</param>
        /// <remarks>
        /// For tooling. Binding is otherwise identical — the extra work is appending to a list as each
        /// name is resolved — but nothing in a batch compile reads the result, so it is off by default
        /// rather than paid for by every build.
        /// </remarks>
        public static ProLangCompilation CreateForAnalysis(string[] references, params SyntaxTree[] syntaxTrees) =>
            CreateForAnalysis(references, null, null, syntaxTrees);

        /// <summary>
        /// As <see cref="CreateForAnalysis(string[], SyntaxTree[])"/>, reading imported files through
        /// <paramref name="provider"/> and resolving library imports against <paramref name="stdRoot"/>.
        /// </summary>
        /// <param name="provider">
        /// Consulted before the disk, so that unsaved editor buffers are what gets analysed. Null
        /// reads the disk.
        /// </param>
        /// <param name="stdRoot">
        /// Where <c>import "ui/shape"</c> resolves from. Null uses the <c>std</c> directory beside the
        /// compiler, which is right for an installed compiler and wrong when someone has the ProLang
        /// repository itself open and is editing the library.
        /// </param>
        public static ProLangCompilation CreateForAnalysis(string[] references, ISourceTextProvider? provider,
            string? stdRoot, params SyntaxTree[] syntaxTrees)
        {
            ArgumentNullException.ThrowIfNull(references);
            ArgumentNullException.ThrowIfNull(syntaxTrees);

            var (resolved, diagnostics, importedModules, libAssemblyPaths) =
                ResolveAllImports(syntaxTrees.ToImmutableArray(), references, provider, stdRoot);

            return new ProLangCompilation(isScript: false, previous: null, diagnostics, importedModules, libAssemblyPaths, recordBindings: true, resolved.ToArray());
        }

        public ImmutableArray<Diagnostic> Emit(string moduleName, string[] references, string outputPath, EmitOptions? options = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);
            ArgumentNullException.ThrowIfNull(references);
            ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

            CodeGen.PreparedProgram prepared = PrepareProgram();

            if (!prepared.IsReady)
            {
                return prepared.Diagnostics;
            }

            ImmutableArray<Diagnostic> emitDiagnostics = Emitter.Emit(prepared.Program!, moduleName, ResolvedReferences(references), outputPath, options);

            // On success, copy any stdlib native assemblies (lib/ DLLs) next to the output
            // so the compiled program can resolve them at runtime without a manual deploy step.
            if (!emitDiagnostics.Any())
            {
                string? outputDir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
                if (outputDir is not null)
                {
                    DeployRuntimeLibrary(outputDir);

                    foreach (string libPath in _libAssemblyPaths)
                    {
                        string dest = Path.Combine(outputDir, Path.GetFileName(libPath));
                        try
                        {
                            File.Copy(libPath, dest, overwrite: true);
                        }
                        catch
                        {
                            // Non-fatal: the compiled program may still run if the DLL
                            // is already present from a previous build.
                        }
                    }
                }
            }

            return emitDiagnostics;
        }

        public ImmutableArray<Diagnostic> EmitC(string moduleName, string outputDir)
        {
            CodeGen.PreparedProgram prepared = PrepareProgram();
            if (!prepared.IsReady)
            {
                return prepared.Diagnostics;
            }

            BoundProgram program = prepared.Program!;

            Directory.CreateDirectory(outputDir);

            string cFile = Path.Combine(outputDir, $"{moduleName}.c");
            ImmutableArray<Diagnostic> emitDiagnostics = CEmitter.Emit(program, moduleName, cFile);

            // Copy runtime headers (base.h, prl_*.h, prolang_runtime.h)
            CRuntimeHeader.WriteAll(outputDir);

            // Build scripts — use plain string concatenation to avoid brace-escape issues
            string n = moduleName;
            string buildSh =
                "#!/bin/sh\n" +
                $"# Build {n} - generated by ProLang\n" +
                "set -e\n" +
                "cd \"$(dirname \"$0\")\"\n" +
                "CC=${CC:-cc}\n" +
                $"\"$CC\" -std=c99 -Wall -O2 -o {n} {n}.c -lm\n" +
                $"echo \"Built: ./{n}\"\n";

            string buildBat =
                "@echo off\r\n" +
                $"rem Build {n} - generated by ProLang\r\n" +
                "cd /d \"%~dp0\"\r\n" +
                "setlocal\r\n" +
                "\r\n" +
                "rem Try cl.exe already on PATH (Developer Command Prompt)\r\n" +
                "where cl >nul 2>&1\r\n" +
                "if %errorlevel% equ 0 goto :have_cl\r\n" +
                "\r\n" +
                "rem Auto-discover Visual Studio via vswhere\r\n" +
                "set \"VSWHERE=%ProgramFiles(x86)%\\Microsoft Visual Studio\\Installer\\vswhere.exe\"\r\n" +
                "if not exist \"%VSWHERE%\" set \"VSWHERE=%ProgramFiles%\\Microsoft Visual Studio\\Installer\\vswhere.exe\"\r\n" +
                "if not exist \"%VSWHERE%\" goto :try_gcc\r\n" +
                "\r\n" +
                "for /f \"usebackq tokens=*\" %%i in (`\"%VSWHERE%\" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set \"VS_PATH=%%i\"\r\n" +
                "if not defined VS_PATH goto :try_gcc\r\n" +
                "set \"VCVARS=%VS_PATH%\\VC\\Auxiliary\\Build\\vcvarsall.bat\"\r\n" +
                "if not exist \"%VCVARS%\" goto :try_gcc\r\n" +
                "call \"%VCVARS%\" x64 >nul 2>&1\r\n" +
                "\r\n" +
                ":have_cl\r\n" +
                $"cl /TC /std:c11 /O2 {n}.c /Fe:{n}.exe\r\n" +
                "if errorlevel 1 (echo Build failed & endlocal & exit /b 1)\r\n" +
                $"echo Built: {n}.exe\r\n" +
                "endlocal\r\n" +
                "exit /b 0\r\n" +
                "\r\n" +
                ":try_gcc\r\n" +
                "where gcc >nul 2>&1\r\n" +
                "if %errorlevel% equ 0 goto :have_gcc\r\n" +
                "where clang >nul 2>&1\r\n" +
                "if %errorlevel% equ 0 goto :have_clang\r\n" +
                "echo ERROR: No C compiler found. Install Visual Studio, MinGW, or LLVM.\r\n" +
                "endlocal\r\n" +
                "exit /b 1\r\n" +
                "\r\n" +
                ":have_gcc\r\n" +
                $"gcc -std=c99 -O2 -o {n}.exe {n}.c -lm\r\n" +
                "if errorlevel 1 (echo Build failed & endlocal & exit /b 1)\r\n" +
                $"echo Built: {n}.exe\r\n" +
                "endlocal\r\n" +
                "exit /b 0\r\n" +
                "\r\n" +
                ":have_clang\r\n" +
                $"clang -std=c99 -O2 -o {n}.exe {n}.c -lm\r\n" +
                "if errorlevel 1 (echo Build failed & endlocal & exit /b 1)\r\n" +
                $"echo Built: {n}.exe\r\n" +
                "endlocal\r\n" +
                "exit /b 0\r\n";

            string makefile =
                "CC ?= cc\n" +
                "CFLAGS = -std=c99 -Wall -O2\n\n" +
                $"{n}: {n}.c prolang_runtime.h\n" +
                $"\t$(CC) $(CFLAGS) -o $@ $< -lm\n\n" +
                "clean:\n" +
                $"\trm -f {n} {n}.exe\n\n" +
                ".PHONY: clean\n";

            string buildShPath = Path.Combine(outputDir, "build.sh");
            File.WriteAllText(buildShPath, buildSh);
            try
            {
#pragma warning disable CA1416
                File.SetUnixFileMode(buildShPath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                    UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
#pragma warning restore CA1416
            }
            catch { /* not on POSIX */ }
            File.WriteAllText(Path.Combine(outputDir, "build.bat"), buildBat, System.Text.Encoding.ASCII);
            File.WriteAllText(Path.Combine(outputDir, "Makefile"), makefile);

            return emitDiagnostics;
        }

        /// <summary>
        /// Renders the program as C# for inspection, rather than compiling it.
        /// </summary>
        /// <remarks>
        /// A diagnostic aid, not a compilation target. It shows the same lowered program the MSIL
        /// backend consumes, so control flow appears as labels and gotos. See
        /// <see cref="CodeGen.CSharp.CSharpBackend"/>.
        /// </remarks>
        public ImmutableArray<Diagnostic> EmitCSharp(string moduleName, string outputDir)
        {
            CodeGen.PreparedProgram prepared = PrepareProgram();

            if (!prepared.IsReady)
            {
                return prepared.Diagnostics;
            }

            Directory.CreateDirectory(outputDir);

            string outputPath = Path.Combine(outputDir, $"{moduleName}.cs");

            return CodeGen.CSharp.CSharpBackend.Emit(prepared.Program!, moduleName, outputPath);
        }

        public ImmutableArray<Diagnostic> EmitPsp(string moduleName, string outputDir)
        {
            // Bind + diagnose (mirror EmitC but without emitting its own main entry point)
            CodeGen.PreparedProgram prepared = PrepareProgram();
            if (!prepared.IsReady)
            {
                return prepared.Diagnostics;
            }

            BoundProgram program = prepared.Program!;

            Directory.CreateDirectory(outputDir);

            string cFile = Path.Combine(outputDir, $"{moduleName}.c");
            ImmutableArray<Diagnostic> emitDiagnostics = CEmitter.Emit(program, moduleName, cFile, emitMainEntry: false);

            // Copy runtime headers (base.h, prl_*.h, prolang_runtime.h)
            CRuntimeHeader.WriteAll(outputDir);

            // Step 2: write PSP wrapper (psp_main.c)
            string pspMain =
                "/* PSP wrapper - generated by ProLang */\n" +
                "#ifndef __PSP__\n" +
                "#error This file must be compiled with -D__PSP__ using the pspdev toolchain\n" +
                "#endif\n" +
                "\n" +
                "#include <pspkernel.h>\n" +
                "#include <pspdebug.h>\n" +
                "#include <pspdisplay.h>\n" +
                "#include <pspctrl.h>\n" +
                "\n" +
                $"PSP_MODULE_INFO(\"{moduleName}\", PSP_MODULE_USER, 1, 0);\n" +
                "PSP_MAIN_THREAD_ATTR(THREAD_ATTR_USER);\n" +
                "PSP_HEAP_SIZE_KB(8192);\n" +
                "\n" +
                "static volatile int g_running = 1;\n" +
                "\n" +
                "static int exit_cb(int a, int b, void *c) { g_running = 0; return 0; }\n" +
                "\n" +
                "static int cb_thread(SceSize a, void *b) {\n" +
                "    int id = sceKernelCreateCallback(\"Exit\", exit_cb, NULL);\n" +
                "    sceKernelRegisterExitCallback(id);\n" +
                "    sceKernelSleepThreadCB();\n" +
                "    return 0;\n" +
                "}\n" +
                "\n" +
                "// Forward declaration of ProLang entry function\n" +
                $"extern void prl___UserMain(void);\n" +
                "\n" +
                "int main(int argc, char *argv[]) {\n" +
                "    (void)argc; (void)argv;\n" +
                "    int thid = sceKernelCreateThread(\"cb\", cb_thread, 0x11, 0xFA0, 0, 0);\n" +
                "    if (thid >= 0) sceKernelStartThread(thid, 0, NULL);\n" +
                "\n" +
                "    sceCtrlSetSamplingMode(PSP_CTRL_MODE_ANALOG);\n" +
                "\n" +
                "    prl___UserMain();\n" +
                "\n" +
                "    sceKernelExitGame();\n" +
                "    return 0;\n" +
                "}\n";

            File.WriteAllText(Path.Combine(outputDir, "psp_main.c"), pspMain);

            // Step 3: write PSP Makefile
            string pspMakefile =
                $"TARGET = {moduleName}\n" +
                "OBJS = psp_main.o " + moduleName + ".o\n" +
                "CFLAGS = -O2 -G0 -Wall -D__PSP__\n" +
                "LIBS = -lpspdebug -lpspgu -lpspgum -lpspge -lpspdisplay -lpspctrl -lm -lpspuser -lc\n" +
                "\n" +
                "EXTRA_TARGETS = EBOOT.PBP\n" +
                $"PSP_EBOOT_TITLE = {moduleName}\n" +
                "\n" +
                "PSPSDK = $(shell psp-config --pspsdk-path)\n" +
                "include $(PSPSDK)/lib/build.mak\n";

            File.WriteAllText(Path.Combine(outputDir, "Makefile.psp"), pspMakefile);

            return emitDiagnostics;
        }

        public void EmitTree(TextWriter writer)
        {
            if (GlobalScope.MainFunction is not null)
            {
                EmitTree(GlobalScope.MainFunction, writer);
            }
        }

        public void EmitTree(FunctionSymbol symbol, TextWriter writer)
        {
            BoundProgram program = GetProgram();

            symbol.WriteTo(writer);
            writer.WriteLine();

            if (!program.Functions.TryGetValue(symbol, out BoundBlockStatement? body))
            {
                return;
            }

            body.WriteTo(writer);
        }

        public BoundProgram GetBoundProgram() => GetProgram();

        /// <summary>
        /// Every diagnostic the program has, up to but not including code generation.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The staging is deliberate and is the same staging <see cref="PrepareProgram"/> has always
        /// had: an unresolved import is reported alone, because binding a program whose imports are
        /// missing reports every name in it as undefined; and parse errors are reported without
        /// binding bodies, for the same reason. Reporting the earliest failure alone is what keeps an
        /// editor from filling with cascading noise from one half-typed line.
        /// </para>
        /// <para>
        /// Binding is guarded. The binder throws outright on a handful of unexpected syntax shapes,
        /// which is survivable in a compiler that is about to exit and not in a language server that
        /// has to answer the next keystroke — so a crash degrades to the syntax diagnostics rather
        /// than taking the process down.
        /// </para>
        /// </remarks>
        public ImmutableArray<Diagnostic> GetDiagnostics()
        {
            if (_importDiagnostics.Any())
            {
                return _importDiagnostics;
            }

            ImmutableArray<Diagnostic> parseDiagnostics = SyntaxTrees.SelectMany(st => st.Diagnostics).ToImmutableArray();

            try
            {
                ImmutableArray<Diagnostic> declarationDiagnostics = parseDiagnostics.Concat(GlobalScope.Diagnostics).ToImmutableArray();

                if (declarationDiagnostics.Any())
                {
                    return declarationDiagnostics;
                }

                return GetProgram().Diagnostics;
            }
            catch (Exception e) when (e is not OutOfMemoryException and not StackOverflowException)
            {
                return parseDiagnostics;
            }
        }

        /// <summary>
        /// What each name in the source resolved to, queryable by position.
        /// </summary>
        /// <remarks>
        /// Only available on a compilation made by <see cref="CreateForAnalysis"/>. Binding is forced
        /// here — the model is a view over what binding recorded, so there is nothing to view until it
        /// has run. Diagnostics are ignored: a program with errors is exactly the program someone is
        /// looking at in an editor, and the names that did resolve are still worth knowing.
        /// </remarks>
        public SemanticModel GetSemanticModel()
        {
            if (_recorder is null)
            {
                throw new InvalidOperationException(
                    $"This compilation does not record bindings. Use {nameof(CreateForAnalysis)} to create one that does.");
            }

            if (_semanticModel is not null)
            {
                return _semanticModel;
            }

            // Binding is forced directly rather than through GetDiagnostics, which deliberately stops
            // at the first stage that failed. That staging is right for reporting errors and exactly
            // wrong here: a file being typed into almost always has a syntax error somewhere, and
            // stopping would mean the editor knew nothing about the file precisely while it was being
            // written. The parser recovers, so most of the program still binds and most of it can
            // still be navigated — including the line under the cursor's neighbours.
            try
            {
                _ = GlobalScope;
                _ = GetProgram();
            }
            catch (Exception e) when (e is not OutOfMemoryException and not StackOverflowException)
            {
                // Whatever was recorded before the failure is still worth having.
            }

            Interlocked.CompareExchange(ref _semanticModel, new SemanticModel(this, _recorder), null);

            return _semanticModel;
        }

        /// <summary>
        /// Every name a program can use: its own declarations, and the builtins it imported.
        /// </summary>
        /// <remarks>
        /// Structs and enums are included. They were not, which nothing noticed because the only
        /// caller was the REPL's symbol listing — but a completion list that omits every type a
        /// program declares is missing the names most worth completing.
        /// </remarks>
        public IEnumerable<Symbol> GetSymbols()
        {
            ProLangCompilation? submission = this;

            HashSet<string> seenSymbols = new HashSet<string>(StringComparer.Ordinal);

            while (submission is not null)
            {
                List<FunctionSymbol> builtInFunctions = BuiltInModule.GetAllFunctions().ToList();

                foreach (FunctionSymbol function in submission.Functions)
                {
                    if (seenSymbols.Add(function.Name))
                    {
                        yield return function;
                    }
                }

                foreach (VariableSymbol variable in submission.Variables)
                {
                    if (seenSymbols.Add(variable.Name))
                    {
                        yield return variable;
                    }
                }

                foreach (StructSymbol structType in submission.StructTypes)
                {
                    if (seenSymbols.Add(structType.Name))
                    {
                        yield return structType;
                    }
                }

                foreach (EnumSymbol enumType in submission.EnumTypes)
                {
                    if (seenSymbols.Add(enumType.Name))
                    {
                        yield return enumType;
                    }
                }

                foreach (FunctionSymbol builtIn in builtInFunctions)
                {
                    if (seenSymbols.Add(builtIn.Name))
                    {
                        yield return builtIn;
                    }
                }

                submission = submission.Previous;

            }
        }

        #endregion

        #region Internal Methods

        /// <summary>
        /// Resolves and loads a .NET assembly reference, making its namespaces usable.
        /// </summary>
        /// <returns>True when the assembly was found and loaded.</returns>
        /// <remarks>
        /// Shared by <c>assembly:</c> imports and the <c>-r</c> command-line option, so both accept
        /// the same shapes and — more importantly — both make the assembly's types visible to the
        /// binder. <c>-r</c> used to hand its path only to the emitter, so a referenced type resolved
        /// during code generation but was rejected during binding as undefined.
        /// </remarks>
        internal static bool TryReferenceAssembly(
            string request,
            string? importingDirectory,
            TextLocation location,
            ImmutableArray<Diagnostic>.Builder diagnostics,
            HashSet<string> libAssemblyPaths)
        {
            string libDirectory = Path.Combine(AppContext.BaseDirectory, "lib");
            AssemblyResolution resolution = AssemblyReferenceResolver.Resolve(request, importingDirectory, libDirectory);

            if (!resolution.Found)
            {
                // A .csproj that was located but produced no output is a different problem from a
                // reference that could not be found at all, and needs a different instruction.
                if (request.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                    && resolution.ProbedLocations.FirstOrDefault(File.Exists) is { } projectPath)
                {
                    diagnostics.Add(new Diagnostic(location,
                        $"The referenced project '{projectPath}' has no build output. " +
                        $"Build it first: dotnet build \"{projectPath}\""));
                }
                else
                {
                    diagnostics.Add(new Diagnostic(location, AssemblyNotFoundMessage(request, resolution)));
                }

                return false;
            }

            System.Reflection.Assembly? assembly = BuiltInModule.LoadAssemblyFromFile(resolution.Path!);

            if (assembly is null)
            {
                diagnostics.Add(new Diagnostic(location,
                    $"Could not load .NET assembly '{resolution.Path}'. The file may not be a valid .NET assembly."));

                return false;
            }

            RegisterAssemblyNamespaces(assembly);

            // The assembly has to travel with the compiled program, or it will not start.
            libAssemblyPaths.Add(resolution.Path!);

            return true;
        }

        #endregion

        #region Private Methods

        private static string AssemblyNotFoundMessage(string request, AssemblyResolution resolution)
        {
            System.Text.StringBuilder message = new System.Text.StringBuilder();
            message.Append($"Could not find assembly '{request}'.");

            if (resolution.Suggestions.Count > 0)
            {
                message.Append($" Did you mean {string.Join(" or ", resolution.Suggestions.Select(s => $"'{s}'"))}?");
            }

            foreach (string probed in resolution.ProbedLocations.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                message.AppendLine();
                message.Append($"    searched: {probed}");
            }

            return message.ToString();
        }

        /// <summary>
        /// Copies <c>ProLang.Runtime.dll</c> next to a compiled program.
        /// </summary>
        /// <remarks>
        /// Emitted programs call into the runtime library for <c>print()</c>, the console module, and
        /// the string helpers, so it has to sit beside the output assembly for the program to start.
        /// This mirrors how stdlib <c>lib/</c> assemblies are already deployed.
        /// <para>
        /// A copy failure is non-fatal: the file is often already there from a previous build and
        /// locked only because the program is still running.
        /// </para>
        /// </remarks>
        private static void DeployRuntimeLibrary(string outputDirectory)
        {
            string? runtimePath = CodeGen.DotNet.RuntimeLibrary.FindAssemblyPath();

            if (runtimePath is null)
            {
                return;
            }

            string destination = Path.Combine(outputDirectory, Path.GetFileName(runtimePath));

            if (string.Equals(Path.GetFullPath(runtimePath), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            try
            {
                File.Copy(runtimePath, destination, overwrite: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private BoundProgram GetProgram()
        {
            if (_program is not null)
            {
                return _program;
            }

            BoundProgram? previous = Previous?.GetProgram();
            BoundProgram program = Binder.BindProgram(IsScript, previous, GlobalScope, _recorder);

            // Cached because binding a program is not cheap and nothing about it varies: the syntax
            // trees and the global scope are both immutable. GetDiagnostics, PrepareProgram and each
            // EmitTree overload all used to re-bind the whole import graph from scratch.
            Interlocked.CompareExchange(ref _program, program, null);

            return _program;
        }

        /// <summary>
        /// Runs every phase up to code generation and reports the first that failed.
        /// </summary>
        /// <remarks>
        /// The order matters and is why this is shared rather than repeated per backend: import
        /// resolution runs before parsing is even meaningful, and binding diagnostics are worthless
        /// if parsing already failed. Each backend calls this and emits only when it succeeds.
        /// </remarks>
        private CodeGen.PreparedProgram PrepareProgram()
        {
            ImmutableArray<Diagnostic> diagnostics = GetDiagnostics();

            if (diagnostics.Any())
            {
                return CodeGen.PreparedProgram.Failed(diagnostics);
            }

            return CodeGen.PreparedProgram.Success(GetProgram());
        }

        /// <summary>
        /// Registers all public namespaces from an assembly as importable modules.
        /// </summary>
        private static void RegisterAssemblyNamespaces(System.Reflection.Assembly assembly)
        {
            try
            {
                HashSet<string> namespaces = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                IEnumerable<Type> exportedTypes;
                try
                {
                    exportedTypes = assembly.GetExportedTypes();
                }
                catch (System.Reflection.ReflectionTypeLoadException ex)
                {
                    exportedTypes = ex.Types.Where(t => t is not null)!;
                }

                foreach (Type type in exportedTypes)
                {
                    if (!string.IsNullOrWhiteSpace(type.Namespace))
                    {
                        namespaces.Add(type.Namespace);
                    }
                }

                foreach (string ns in namespaces)
                {
                    BuiltInModule.RegisterDotNetNamespace(ns);
                }
            }
            catch
            {
                // Some assemblies may throw on GetExportedTypes
            }
        }

        private static (ImmutableArray<SyntaxTree> Trees, ImmutableArray<Diagnostic> Diagnostics, ImmutableHashSet<string> ImportedModules, ImmutableHashSet<string> LibAssemblyPaths) ResolveAllImports(
            ImmutableArray<SyntaxTree> syntaxTrees,
            string[] commandLineReferences,
            ISourceTextProvider? provider = null,
            string? stdRoot = null)
        {
            ImmutableArray<SyntaxTree>.Builder allTrees = ImmutableArray.CreateBuilder<SyntaxTree>();
            ImmutableArray<Diagnostic>.Builder diagnostics = ImmutableArray.CreateBuilder<Diagnostic>();
            HashSet<string> visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> importedModules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> libAssemblyPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Command-line references are loaded before any import, so a -r assembly is available to
            // every file rather than only to the one that names it.
            foreach (string reference in commandLineReferences)
            {
                TryReferenceAssembly(reference, Directory.GetCurrentDirectory(), default, diagnostics, libAssemblyPaths);
            }

            // Seed visited with the initially provided files
            foreach (SyntaxTree st in syntaxTrees)
            {
                string filePath = st.Text.FileName;
                if (!string.IsNullOrWhiteSpace(filePath))
                {
                    visited.Add(Path.GetFullPath(filePath));
                }
            }

            Queue<SyntaxTree> queue = new Queue<SyntaxTree>(syntaxTrees);

            while (queue.Count > 0)
            {
                SyntaxTree tree = queue.Dequeue();
                allTrees.Add(tree);

                string importingFilePath = tree.Text.FileName;
                string? importingDir = string.IsNullOrWhiteSpace(importingFilePath)
                    ? Directory.GetCurrentDirectory()
                    : Path.GetDirectoryName(Path.GetFullPath(importingFilePath));

                foreach (DeclarationSyntax decl in tree.Root.Declarations)
                {
                    if (decl is not ImportDeclarationSyntax import)
                    {
                        continue;
                    }

                    string? importPath = import.Path;

                    // An `import` with no path at all. The parser has already reported the missing
                    // string, and inserted a token whose Text and Value are both null to recover with
                    // — so reading Path here threw a NullReferenceException out of Create, before any
                    // diagnostic could be returned. A file containing the word `import` and nothing
                    // else crashed the compiler.
                    if (importPath is null)
                    {
                        continue;
                    }

                    // Handle .NET namespace imports: "dotnet:System.Text.Json"
                    if (importPath.StartsWith("dotnet:", StringComparison.OrdinalIgnoreCase))
                    {
                        string namespaceName = importPath["dotnet:".Length..];
                        if (BuiltInModule.RegisterDotNetNamespace(namespaceName))
                        {
                            importedModules.Add(importPath);
                        }
                        else
                        {
                            diagnostics.Add(new Diagnostic(import.PathToken.Location,
                                $"Could not find .NET namespace '{namespaceName}'. Ensure the assembly is loaded."));
                        }
                        continue;
                    }

                    // Handle .NET assembly references: "assembly:MyLib", "assembly:libs/MyLib.dll",
                    // or "assembly:test_lib/MyLib.csproj".
                    if (importPath.StartsWith("assembly:", StringComparison.OrdinalIgnoreCase))
                    {
                        string request = importPath["assembly:".Length..];

                        if (TryReferenceAssembly(request, importingDir, import.PathToken.Location, diagnostics, libAssemblyPaths))
                        {
                            importedModules.Add(importPath);
                        }

                        continue;
                    }

                    // Handle built-in modules
                    if (BuiltInModule.TryGetModule(importPath, out _))
                    {
                        importedModules.Add(importPath);
                        continue;
                    }

                    // Resolve: try relative to importing file, then relative to CWD.
                    // A provider, when there is one, stands in for the disk — see ISourceTextProvider.
                    bool Exists(string path) => provider?.Exists(path) == true || File.Exists(path);

                    string? resolvedPath = null;

                    if (!string.IsNullOrWhiteSpace(importingDir))
                    {
                        string candidate = Path.GetFullPath(Path.Combine(importingDir, importPath));
                        if (Exists(candidate))
                        {
                            resolvedPath = candidate;
                        }
                    }

                    if (resolvedPath is null)
                    {
                        string candidate = Path.GetFullPath(importPath);
                        if (Exists(candidate))
                        {
                            resolvedPath = candidate;
                        }
                    }

                    // Try the std/ directory next to the compiler executable
                    if (resolvedPath is null)
                    {
                        string stdDir = stdRoot ?? Path.Combine(AppContext.BaseDirectory, "std");
                        string stdName = importPath.EndsWith(".prl", StringComparison.OrdinalIgnoreCase)
                            ? importPath : importPath + ".prl";
                        string candidate = Path.GetFullPath(Path.Combine(stdDir, stdName));
                        if (Exists(candidate))
                        {
                            resolvedPath = candidate;
                        }
                    }

                    // Try the compiler's lib/ directory as a native (.dll) stdlib assembly.
                    // Allows plain `import "WinFormsHelper"` to resolve lib/WinFormsHelper.dll
                    // without an explicit "assembly:" prefix or file path.
                    if (resolvedPath is null)
                    {
                        string libDir = Path.Combine(AppContext.BaseDirectory, "lib");
                        string dllName = importPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                            ? importPath : importPath + ".dll";
                        string candidate = Path.GetFullPath(Path.Combine(libDir, dllName));
                        if (File.Exists(candidate))
                        {
                            System.Reflection.Assembly? asm = BuiltInModule.LoadAssemblyFromFile(candidate);
                            if (asm is not null)
                            {
                                importedModules.Add(importPath);
                                RegisterAssemblyNamespaces(asm);
                                libAssemblyPaths.Add(candidate); // deploy alongside output at emit time
                            }
                            else
                            {
                                diagnostics.Add(new Diagnostic(import.PathToken.Location,
                                    $"Could not load stdlib assembly '{importPath}' from '{candidate}'."));
                            }
                            continue; // handled — do NOT enqueue as a source tree
                        }
                    }

                    if (resolvedPath is null)
                    {
                        diagnostics.Add(new Diagnostic(import.PathToken.Location,
                            $"Could not find file or module '{importPath}'."));
                        continue;
                    }

                    if (!visited.Add(resolvedPath))
                    {
                        // Already imported — skip (not an error for non-circular cases)
                        continue;
                    }

                    SyntaxTree importedTree = provider is not null && provider.TryGetSourceText(resolvedPath, out SourceText? buffered)
                        ? SyntaxTree.Parse(buffered)
                        : SyntaxTree.Load(resolvedPath);

                    queue.Enqueue(importedTree);
                }
            }

            return (allTrees.ToImmutable(), diagnostics.ToImmutable(), importedModules.ToImmutableHashSet(StringComparer.OrdinalIgnoreCase), libAssemblyPaths.ToImmutableHashSet(StringComparer.OrdinalIgnoreCase));
        }

        /// <summary>
        /// The assembly paths the emitter should read, resolved rather than as written.
        /// </summary>
        /// <remarks>
        /// Everything already resolved during import handling — <c>assembly:</c> imports and
        /// <c>-r</c> alike — is passed through by full path. The emitter reads references with Cecil,
        /// which needs a real file: handing it a bare name or a <c>.csproj</c> the way the user typed
        /// it would throw. Raw entries are still forwarded when they name an existing file, so a
        /// caller passing explicit paths directly to <see cref="Emit"/> keeps working.
        /// </remarks>
        private string[] ResolvedReferences(string[] references)
        {
            List<string> resolved = new List<string>(_libAssemblyPaths);

            foreach (string reference in references)
            {
                // Only actual assemblies are forwarded verbatim. A .csproj or a bare name was already
                // turned into a real path above; passing the original spelling on as well would have
                // the emitter try to read a project file as metadata.
                bool isAssembly = reference.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                    || reference.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

                if (isAssembly && File.Exists(reference) && !resolved.Contains(reference, StringComparer.OrdinalIgnoreCase))
                {
                    resolved.Add(reference);
                }
            }

            return [.. resolved];
        }

        #endregion

    }
}
