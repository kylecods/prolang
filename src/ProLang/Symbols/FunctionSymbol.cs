using System.Collections.Immutable;

using ProLang.Syntax;

namespace ProLang.Symbols
{
    public class FunctionSymbol : Symbol
    {

        #region Properties

        /// <summary>
        /// The type this function was declared inside an <c>imp</c> block for, or null for a free function.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Descriptive only. Identity still lives entirely in <see cref="Symbol.Name"/>, which for an imp
        /// member is the qualified <c>Type__member</c>, so the binder's flat function table, the emitter's
        /// symbol-keyed method map and both <c>BoundProgram</c> dictionaries all work untouched.
        /// </para>
        /// <para>
        /// The qualified name must never reach a user: diagnostics, hover and completion all render
        /// <c>Type-&gt;member</c> from these three properties instead.
        /// </para>
        /// </remarks>
        public string? ContainingTypeName { get; init; }

        public FunctionDeclarationSyntax? Declaration { get; }

        /// <summary>How this function should be written in a message.</summary>
        public string DisplayName =>
            ContainingTypeName is null ? Name : $"{ContainingTypeName}->{SimpleName}";

        public bool IsExtern { get; init; }

        public bool IsGeneric => TypeParameters.Length > 0;

        /// <summary>
        /// Number of leading entries in <see cref="TypeParameters"/> inherited from the enclosing generic
        /// <c>imp Type&lt;...&gt;</c> block.
        /// </summary>
        public int ImpTypeParameterCount { get; init; }

        /// <summary>
        /// Whether the first parameter is <c>self</c>, making this callable on a value.
        /// </summary>
        /// <remarks>
        /// The receiver is <c>Parameters[0]</c>, matching how array, string and .NET instance methods have
        /// always been encoded — so an instance call reuses the existing argument machinery rather than
        /// adding a receiver slot to <c>BoundCallExpression</c>.
        /// </remarks>
        public bool IsInstanceMethod { get; init; }

        public override SymbolKind Kind => SymbolKind.Function;

        // Back-reference to the generic function this was instantiated from
        public FunctionSymbol? OriginalGeneric { get; private set; }

        public ImmutableArray<ParameterSymbol> Parameters { get; }

        /// <summary>The name as written — <c>area</c>, not <c>Rect__area</c>.</summary>
        public string SimpleName { get; init; } = string.Empty;

        public TypeSymbol Type { get; }

        // The concrete type arguments used when instantiating
        public ImmutableArray<TypeSymbol> TypeArguments { get; private set; } = ImmutableArray<TypeSymbol>.Empty;

        public ImmutableArray<TypeParameterSymbol> TypeParameters { get; }

        #endregion

        #region Constructors

        public FunctionSymbol(string name, ImmutableArray<ParameterSymbol> parameters, TypeSymbol type,
            FunctionDeclarationSyntax? declaration = null,
            ImmutableArray<TypeParameterSymbol> typeParameters = default) : base(name)
        {
            Parameters = parameters;
            Type = type;
            Declaration = declaration;
            TypeParameters = typeParameters.IsDefault ? ImmutableArray<TypeParameterSymbol>.Empty : typeParameters;
        }

        #endregion

        #region Public Methods

        public FunctionSymbol InstantiateGeneric(params TypeSymbol[] args)
        {
            if (!IsGeneric)
            {
                return this;
            }

            if (args.Length != TypeParameters.Length)
            {
                throw new ArgumentException($"Expected {TypeParameters.Length} type argument(s), got {args.Length}");
            }

            Dictionary<string, TypeSymbol> substitution = new Dictionary<string, TypeSymbol>(StringComparer.Ordinal);
            for (int i = 0; i < TypeParameters.Length; i++)
            {
                substitution[TypeParameters[i].Name] = args[i];
            }

            ImmutableArray<ParameterSymbol> concreteParams = Parameters.Select(p =>
                new ParameterSymbol(p.Name, SubstituteType(p.Type, substitution), p.Ordinal, p.DefaultValue)
                {
                    Attributes = p.Attributes,
                }
            ).ToImmutableArray();

            TypeSymbol concreteReturn = SubstituteType(Type, substitution);
            string concreteName = $"{Name}<{string.Join(",", args.Select(a => a.ToString()))}>";

            FunctionSymbol instantiated = new FunctionSymbol(concreteName, concreteParams, concreteReturn, Declaration)
            {
                OriginalGeneric = this,
                TypeArguments = args.ToImmutableArray(),
                // Must be carried across, or a generic imp member loses its identity on instantiation and
                // reports itself as a free function in every message.
                ContainingTypeName = ContainingTypeName,
                SimpleName = SimpleName,
                IsInstanceMethod = IsInstanceMethod,
                IsExtern = IsExtern,
                ImpTypeParameterCount = ImpTypeParameterCount,
                Attributes = Attributes,
            };

            return instantiated;
        }

        #endregion

        #region Private Methods

        private static TypeSymbol SubstituteType(TypeSymbol type, Dictionary<string, TypeSymbol> substitution)
        {
            if (type is TypeParameterSymbol && substitution.TryGetValue(type.Name, out TypeSymbol? concrete))
            {
                return concrete;
            }

            // Struct that was instantiated from a generic template: substitute its type args
            if (type is StructSymbol structSym && structSym.OriginalGeneric is not null)
            {
                TypeSymbol[] substitutedArgs = structSym.TypeArgs.Select(a => SubstituteType(a, substitution)).ToArray();
                return structSym.OriginalGeneric.InstantiateGeneric(substitutedArgs);
            }

            if (type is FunctionTypeSymbol funcType)
            {
                ImmutableArray<TypeSymbol> paramTypes = funcType.ParameterTypes
                    .Select(p => SubstituteType(p, substitution))
                    .ToImmutableArray();
                TypeSymbol retType = SubstituteType(funcType.ReturnType, substitution);

                return new FunctionTypeSymbol(paramTypes, retType);
            }

            if (type.TypeArguments.Length > 0)
            {
                TypeSymbol[] substituted = type.TypeArguments.Select(a => SubstituteType(a, substitution)).ToArray();
                return type.WithArgs(substituted);
            }

            return type;
        }

        #endregion

    }
}
