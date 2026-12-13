using System.Collections.Immutable;
using System.Reflection;

using ProLang.Symbols;

namespace ProLang.Interop
{
    /// <summary>
    /// Represents a .NET method as a ProLang function symbol.
    /// Can wrap static methods, instance methods, or constructors.
    /// </summary>
    public sealed class DotNetFunctionSymbol : FunctionSymbol
    {

        #region Properties

        public ConstructorInfo? ConstructorInfo { get; }

        public Type DeclaringType { get; }

        public bool IsStatic { get; }

        public MethodInfo? MethodInfo { get; }

        public TypeSymbol? OwnerTypeSymbol { get; }

        #endregion

        #region Constructors

        public DotNetFunctionSymbol(
            string name,
            ImmutableArray<ParameterSymbol> parameters,
            TypeSymbol type,
            MethodInfo? methodInfo,
            ConstructorInfo? constructorInfo,
            Type declaringType,
            bool isStatic,
            TypeSymbol? ownerTypeSymbol = null)
            : base(name, parameters, type, null)
        {
            MethodInfo = methodInfo;
            ConstructorInfo = constructorInfo;
            DeclaringType = declaringType;
            IsStatic = isStatic;
            OwnerTypeSymbol = ownerTypeSymbol;
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Creates a DotNetFunctionSymbol from a .NET constructor.
        /// </summary>
        public static DotNetFunctionSymbol FromConstructor(ConstructorInfo constructor)
        {
            ImmutableArray<ParameterSymbol> parameters = CreateParameters(constructor.GetParameters());
            TypeSymbol returnType = DotNetTypeMapper.MapToProLangType(constructor.DeclaringType!);

            return new DotNetFunctionSymbol(
                $"new {constructor.DeclaringType!.Name}",
                parameters,
                returnType,
                null,
                constructor,
                constructor.DeclaringType!,
                isStatic: false);
        }

        /// <summary>
        /// Creates a DotNetFunctionSymbol from a static .NET method.
        /// </summary>
        /// <summary>
        /// Creates a symbol for an instance method or property getter.
        /// </summary>
        /// <remarks>
        /// The receiver is not a parameter — it is pushed by the caller before the arguments, the
        /// same shape a <c>callvirt</c> expects.
        /// </remarks>
        public static DotNetFunctionSymbol FromInstanceMethod(MethodInfo method)
        {
            ImmutableArray<ParameterSymbol> parameters = CreateParameters(method.GetParameters());
            TypeSymbol returnType = DotNetTypeMapper.MapToProLangType(method.ReturnType);

            return new DotNetFunctionSymbol(
                method.Name,
                parameters,
                returnType,
                method,
                null,
                method.DeclaringType!,
                isStatic: false);
        }

        /// <summary>
        /// Creates a DotNetFunctionSymbol from a static field.
        /// </summary>
        public static DotNetFunctionSymbol FromStaticField(FieldInfo field)
        {
            TypeSymbol returnType = DotNetTypeMapper.MapToProLangType(field.FieldType);

            // We'll treat static fields as zero-argument functions that return the field value
            return new DotNetFunctionSymbol(
                field.Name,
                ImmutableArray<ParameterSymbol>.Empty,
                returnType,
                null,
                null,
                field.DeclaringType!,
                isStatic: true);
        }

        public static DotNetFunctionSymbol FromStaticMethod(MethodInfo method)
        {
            ImmutableArray<ParameterSymbol> parameters = CreateParameters(method.GetParameters());
            TypeSymbol returnType = DotNetTypeMapper.MapToProLangType(method.ReturnType);

            return new DotNetFunctionSymbol(
                method.Name,
                parameters,
                returnType,
                method,
                null,
                method.DeclaringType!,
                isStatic: true);
        }

        /// <summary>
        /// Creates a DotNetFunctionSymbol from a static property getter.
        /// </summary>
        public static DotNetFunctionSymbol FromStaticProperty(PropertyInfo property)
        {
            TypeSymbol returnType = DotNetTypeMapper.MapToProLangType(property.PropertyType);

            return new DotNetFunctionSymbol(
                property.Name,
                ImmutableArray<ParameterSymbol>.Empty,
                returnType,
                property.GetMethod!,
                null,
                property.DeclaringType!,
                isStatic: true);
        }

        /// <summary>
        /// Invokes this function at runtime.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Interop members are discovered through a <see cref="MetadataLoadContext"/>, so the
        /// <see cref="MethodInfo"/> and <see cref="ConstructorInfo"/> here are metadata-only: they
        /// describe signatures but cannot execute. That is correct for a compiler, which only ever
        /// needs signatures to bind against — the emitted IL calls the real method in the compiled
        /// program's own process.
        /// </para>
        /// <para>
        /// This used to reflection-invoke for the REPL's benefit. Under metadata-only discovery that
        /// is no longer possible, and evaluating an interop call inside the compiler was always the
        /// wrong place for it anyway — the REPL now tells the caller to compile and run instead.
        /// </para>
        /// </remarks>
        public object? Invoke(object?[] arguments, object? instance = null)
        {
            throw new NotSupportedException(
                $"'{Name}' comes from a .NET assembly, which the compiler reads as metadata only. " +
                "Compile and run the program to call it.");
        }

        public override string ToString()
        {
            string paramList = string.Join(", ", Parameters.Select(p => $"{p.Name}: {p.Type}"));

            return $"dotnet {DeclaringType.Name}.{Name}({paramList}): {Type}";
        }

        #endregion

        #region Private Methods

        private static ImmutableArray<ParameterSymbol> CreateParameters(ParameterInfo[] paramInfos)
        {
            ImmutableArray<ParameterSymbol>.Builder builder = ImmutableArray.CreateBuilder<ParameterSymbol>();

            for (int i = 0; i < paramInfos.Length; i++)
            {
                ParameterInfo p = paramInfos[i];
                TypeSymbol typeSymbol = DotNetTypeMapper.MapToProLangType(p.ParameterType);
                builder.Add(new ParameterSymbol(p.Name ?? $"arg{i}", typeSymbol, i));
            }

            return builder.ToImmutable();
        }

        #endregion

    }
}
