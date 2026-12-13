using System.Collections.Immutable;
using System.Reflection;

using ProLang.Symbols;
using ProLang.Symbols.Modules;

namespace ProLang.Interop
{
    /// <summary>
    /// Represents a .NET namespace as a ProLang module. Wraps static methods, properties, 
    /// and constructors from types in a .NET namespace.
    /// </summary>
    public sealed class DotNetInteropModule : BuiltInModule
    {

        #region Fields

        private readonly Lazy<IReadOnlyList<FunctionSymbol>> _functions;

        private readonly string _namespaceName;

        private readonly Lazy<IReadOnlyList<TypeSymbol>> _types;

        #endregion

        #region Properties

        public override IReadOnlyList<FunctionSymbol> Functions => _functions.Value;

        /// <summary>A .NET namespace, registered by a <c>dotnet:</c> import rather than built in.</summary>
        public override bool IsIntrinsic => false;

        public override string Name => _namespaceName;

        public IReadOnlyList<TypeSymbol> Types => _types.Value;

        #endregion

        #region Constructors

        public DotNetInteropModule(string namespaceName)
        {
            _namespaceName = namespaceName;
            _functions = new Lazy<IReadOnlyList<FunctionSymbol>>(LoadFunctions);
            _types = new Lazy<IReadOnlyList<TypeSymbol>>(LoadTypes);
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Creates a module for a specific type, exposing all its static members.
        /// </summary>
        public static DotNetInteropModule? CreateForType(Type type)
        {
            if (!type.IsPublic)
            {
                return null;
            }

            DotNetInteropModule module = new DotNetInteropModule(type.FullName!);

            return module;
        }

        /// <summary>
        /// Gets all types in this namespace.
        /// </summary>
        public IEnumerable<Type> GetDotNetTypes()
        {
            return DotNetAssemblyRegistry.Instance.GetTypesInNamespace(_namespaceName);
        }

        public override string ToString()
        {
            return $"dotnet namespace {_namespaceName} ({Functions.Count} members)";
        }

        /// <summary>
        /// Tries to resolve a function by qualified name (e.g., "Console.WriteLine").
        /// </summary>
        public DotNetFunctionSymbol? TryResolveFunction(string qualifiedName)
        {
            return Functions.OfType<DotNetFunctionSymbol>()
                .FirstOrDefault(f => f.Name.Equals(qualifiedName, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Tries to resolve a type by name within this namespace.
        /// </summary>
        public Type? TryResolveType(string typeName)
        {
            return DotNetAssemblyRegistry.Instance.FindTypeByNamespace(_namespaceName, typeName);
        }

        #endregion

        #region Private Methods

        private IReadOnlyList<FunctionSymbol> LoadFunctions()
        {
            List<FunctionSymbol> functions = new List<FunctionSymbol>();
            DotNetAssemblyRegistry registry = DotNetAssemblyRegistry.Instance;

            foreach (Type type in GetDotNetTypes())
            {
                // Skip non-public types
                if (!type.IsPublic)
                {
                    continue;
                }

                if (type.IsEnum)
                {
                    // Expose each enum member as a zero-arg constant function returning int.
                    // Enum.GetNames/Enum.Parse need a runtime type, which a metadata-only enum is
                    // not, so the members are read from the type's literal fields instead — each
                    // enum member is a public static literal field whose value is the underlying int.
                    foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.Static))
                    {
                        if (!field.IsLiteral || field.GetRawConstantValue() is not int memberValue)
                        {
                            continue;
                        }

                        string funcName = $"{type.Name}.{field.Name}";
                        functions.Add(new DotNetEnumConstantSymbol(funcName, memberValue));
                    }
                    continue;
                }

                // Add static methods
                foreach (MethodInfo method in registry.GetStaticMethods(type))
                {
                    // Use fully qualified name: TypeName.MethodName
                    string funcName = $"{type.Name}.{method.Name}";
                    DotNetFunctionSymbol func = DotNetFunctionSymbol.FromStaticMethod(method);

                    // Create a new symbol with the qualified name
                    DotNetFunctionSymbol qualifiedFunc = new DotNetFunctionSymbol(
                        funcName,
                        func.Parameters,
                        func.Type,
                        func.MethodInfo,
                        func.ConstructorInfo,
                        func.DeclaringType,
                        func.IsStatic);

                    functions.Add(qualifiedFunc);
                }

                // Add static properties
                foreach (PropertyInfo property in registry.GetStaticProperties(type))
                {
                    string funcName = $"{type.Name}.{property.Name}";
                    DotNetFunctionSymbol func = DotNetFunctionSymbol.FromStaticProperty(property);

                    DotNetFunctionSymbol qualifiedFunc = new DotNetFunctionSymbol(
                        funcName,
                        func.Parameters,
                        func.Type,
                        func.MethodInfo,
                        func.ConstructorInfo,
                        func.DeclaringType,
                        func.IsStatic);

                    functions.Add(qualifiedFunc);
                }

                // Add static fields (constants, etc.)
                foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    string funcName = $"{type.Name}.{field.Name}";
                    DotNetFunctionSymbol func = DotNetFunctionSymbol.FromStaticField(field);

                    DotNetFunctionSymbol qualifiedFunc = new DotNetFunctionSymbol(
                        funcName,
                        func.Parameters,
                        func.Type,
                        func.MethodInfo,
                        func.ConstructorInfo,
                        func.DeclaringType,
                        func.IsStatic);

                    functions.Add(qualifiedFunc);
                }

                // Add constructors as "new TypeName"
                foreach (ConstructorInfo constructor in DotNetAssemblyRegistry.GetConstructors(type))
                {
                    string funcName = $"{type.Name}.new";
                    DotNetFunctionSymbol func = DotNetFunctionSymbol.FromConstructor(constructor);

                    DotNetFunctionSymbol qualifiedFunc = new DotNetFunctionSymbol(
                        funcName,
                        func.Parameters,
                        func.Type,
                        func.MethodInfo,
                        func.ConstructorInfo,
                        func.DeclaringType,
                        func.IsStatic);

                    functions.Add(qualifiedFunc);
                }
            }

            return functions;
        }

        private IReadOnlyList<TypeSymbol> LoadTypes()
        {
            List<TypeSymbol> types = new List<TypeSymbol>();

            foreach (Type type in GetDotNetTypes())
            {
                if (type.IsPublic)
                {
                    types.Add(new TypeSymbol(type.Name));
                }
            }

            return types;
        }

        #endregion

    }
}
