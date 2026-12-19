using System.Reflection;

using ProLang.Interop;

namespace ProLang.Symbols.Modules
{
    public abstract class BuiltInModule
    {

        #region Fields

        private static readonly Dictionary<string, BuiltInModule> Registry = new(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, Assembly> _loadedAssemblies = new(StringComparer.OrdinalIgnoreCase);

        #endregion

        #region Properties

        public abstract IReadOnlyList<FunctionSymbol> Functions { get; }

        /// <summary>
        /// Whether this is one of the language's own modules, rather than a .NET namespace or assembly
        /// registered by an import.
        /// </summary>
        /// <remarks>
        /// The registry holds both, and they are not interchangeable: the intrinsic modules are a
        /// fixed, documented set that belongs in a completion list, while the interop ones appear and
        /// disappear according to what some file somewhere imported. Telling them apart by the shape
        /// of their name does not work — an interop module's <see cref="Name"/> is the bare namespace,
        /// and only its registry key carries the <c>dotnet:</c> prefix.
        /// </remarks>
        public virtual bool IsIntrinsic => true;

        public abstract string Name { get; }

        /// <summary>
        /// One line saying what this module is for.
        /// </summary>
        /// <remarks>
        /// Shown beside the module's name while someone types an import, which is the moment they are
        /// choosing between modules and the only moment the answer is useful.
        /// </remarks>
        public virtual string Summary => string.Empty;

        #endregion

        #region Constructors

        static BuiltInModule()
        {
            Register(new IOModule());
            Register(new MathModule());
            Register(new MemoryModule());
            Register(new FileSystemModule());
            Register(new ArrayModule());
            Register(new ConsoleModule());
            Register(new PspModule());
            Register(new StringModule());
            Register(new TestModule());
        }

        #endregion

        #region Public Methods

        public static IEnumerable<BuiltInModule> GetAll()
        {
            return Registry.Values;
        }

        public static IEnumerable<FunctionSymbol> GetAllFunctions()
        {
            return Registry.Values.SelectMany(m => m.Functions);
        }

        /// <summary>The language's own modules: <c>io</c>, <c>math</c>, <c>fs</c> and the rest.</summary>
        public static IEnumerable<BuiltInModule> GetIntrinsic()
        {
            return Registry.Values.Where(m => m.IsIntrinsic);
        }

        /// <summary>
        /// Gets all loaded external .NET assemblies.
        /// </summary>
        public static IReadOnlyDictionary<string, Assembly> GetLoadedAssemblies()
        {
            return _loadedAssemblies;
        }

        /// <summary>
        /// Loads a .NET assembly from a file path and registers it.
        /// Prefix should be "assembly:" followed by the file path.
        /// </summary>
        public static Assembly? LoadAssemblyFromFile(string filePath)
        {
            DotNetAssemblyRegistry registry = DotNetAssemblyRegistry.Instance;
            Assembly? assembly = registry.LoadAssembly(filePath);

            if (assembly is not null)
            {
                _loadedAssemblies[filePath] = assembly;
            }

            return assembly;
        }

        /// <summary>
        /// The module a builtin belongs to, or null if the symbol is not a builtin.
        /// </summary>
        /// <remarks>
        /// By instance, never by name: <c>length</c> is a builtin twice over, once for arrays and once
        /// for strings, and <c>adding-a-builtin.md</c> makes the same point about dispatch. It answers
        /// two questions an editor asks — which import a name needs, and whether a name came from the
        /// compiler at all.
        /// </remarks>
        public static string? ModuleOf(FunctionSymbol function)
        {
            foreach (var (importPath, module) in Registry)
            {
                foreach (FunctionSymbol candidate in module.Functions)
                {
                    if (ReferenceEquals(candidate, function))
                    {
                        // The registry key, not the module's name: for an interop module they differ,
                        // and the key is the string a program writes in its import — which is what the
                        // caller is going to compare against or tell the user to type.
                        return importPath;
                    }
                }
            }

            return null;
        }

        public static void Register(BuiltInModule module)
        {
            Registry[module.Name] = module;
        }

        /// <summary>
        /// Registers a .NET namespace as a module.
        /// Prefix should be "dotnet:" followed by the namespace.
        /// </summary>
        public static bool RegisterDotNetNamespace(string namespaceName)
        {
            DotNetAssemblyRegistry registry = DotNetAssemblyRegistry.Instance;

            if (!registry.NamespaceExists(namespaceName))
            {
                return false;
            }

            DotNetInteropModule module = new DotNetInteropModule(namespaceName);
            Registry[$"dotnet:{namespaceName}"] = module;

            return true;
        }

        public static bool TryGetModule(string name, out BuiltInModule? module)
        {
            return Registry.TryGetValue(name, out module);
        }

        #endregion

        #region Internal Methods

        /// <summary>
        /// Clears dynamically registered modules (for testing).
        /// </summary>
        internal static void ClearDynamicModules()
        {
            List<string> dynamicKeys = Registry.Keys
                .Where(static k => k.StartsWith("dotnet:", StringComparison.Ordinal) || k.StartsWith("assembly:", StringComparison.Ordinal))
                .ToList();

            foreach (string key in dynamicKeys)
            {
                Registry.Remove(key);
            }
        }

        #endregion

    }
}
