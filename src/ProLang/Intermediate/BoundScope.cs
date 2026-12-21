using System.Collections.Immutable;

using ProLang.Symbols;

namespace ProLang.Intermediate
{
    internal sealed class BoundScope
    {

        #region Fields

        private Dictionary<string, AttributeSymbol>? _attributes;

        private Dictionary<string, EnumSymbol>? _enumTypes;

        private Dictionary<string, FunctionSymbol>? _functions;

        private Dictionary<string, TypeSymbol>? _typeSymbols;

        private Dictionary<string, StructSymbol>? _types;

        private Dictionary<string, VariableSymbol>? _variables;

        #endregion

        #region Properties

        public BoundScope? Parent { get; }

        #endregion

        #region Constructors

        public BoundScope(BoundScope? parent)
        {
            Parent = parent;
        }

        #endregion

        #region Public Methods

        // Declares a type alias: alias name → concrete TypeSymbol (used for generic instantiation).
        public void DeclareTypeBinding(string alias, TypeSymbol concrete)
        {
            if (_typeSymbols is null)
            {
                _typeSymbols = new Dictionary<string, TypeSymbol>(StringComparer.Ordinal);
            }
            _typeSymbols[alias] = concrete;
        }

        public ImmutableArray<AttributeSymbol> GetDeclaredAttributes()
        {
            if (_attributes is null)
            {
                return ImmutableArray<AttributeSymbol>.Empty;
            }

            return [.. _attributes.Values];
        }

        public ImmutableArray<EnumSymbol> GetDeclaredEnumTypes()
        {
            if (_enumTypes is null)
            {
                return [];
            }

            return [.. _enumTypes.Values];
        }

        public ImmutableArray<FunctionSymbol> GetDeclaredFunctions()
        {
            if (_functions is null)
            {
                return ImmutableArray<FunctionSymbol>.Empty;
            }

            return _functions.Values.ToImmutableArray();
        }

        public ImmutableArray<StructSymbol> GetDeclaredTypes()
        {
            if (_types is null)
            {
                return ImmutableArray<StructSymbol>.Empty;
            }

            return _types.Values.ToImmutableArray();
        }

        public ImmutableArray<VariableSymbol> GetDeclaredVariables()
        {
            if (_variables is null)
            {
                return ImmutableArray<VariableSymbol>.Empty;
            }

            return _variables.Values.ToImmutableArray();
        }

        public bool TryDeclareAttribute(AttributeSymbol attribute)
        {
            ArgumentNullException.ThrowIfNull(attribute);

            _attributes ??= new Dictionary<string, AttributeSymbol>(StringComparer.Ordinal);

            if (_attributes.ContainsKey(attribute.Name))
            {
                return false;
            }

            _attributes.Add(attribute.Name, attribute);

            return true;
        }

        public bool TryDeclareEnumType(EnumSymbol enumType)
        {
            _enumTypes ??= new Dictionary<string, EnumSymbol>(StringComparer.Ordinal);

            if (_enumTypes.ContainsKey(enumType.Name))
            {
                return false;
            }

            _enumTypes.Add(enumType.Name, enumType);

            return true;
        }

        public bool TryDeclareFunction(FunctionSymbol function)
        {
            if (_functions is null)
            {
                _functions = new Dictionary<string, FunctionSymbol>(StringComparer.Ordinal);
            }

            if (_functions.ContainsKey(function.Name))
            {
                return false;
            }

            _functions.Add(function.Name, function);

            return true;
        }

        public bool TryDeclareType(StructSymbol type)
        {
            if (_types is null)
            {
                _types = new Dictionary<string, StructSymbol>(StringComparer.Ordinal);
            }

            if (_types.ContainsKey(type.Name))
            {
                return false;
            }

            _types.Add(type.Name, type);

            return true;
        }

        public bool TryDeclareTypeSymbol(TypeSymbol typeSymbol)
        {
            if (_typeSymbols is null)
            {
                _typeSymbols = new Dictionary<string, TypeSymbol>(StringComparer.Ordinal);
            }

            if (_typeSymbols.ContainsKey(typeSymbol.Name))
            {
                return false;
            }

            _typeSymbols.Add(typeSymbol.Name, typeSymbol);

            return true;
        }

        public bool TryDeclareVariable(VariableSymbol variable)
        {
            if (_variables is null)
            {
                _variables = new Dictionary<string, VariableSymbol>(StringComparer.Ordinal);
            }

            if (_variables.ContainsKey(variable.Name))
            {
                return false;
            }
            _variables.Add(variable.Name, variable);

            return true;
        }

        public bool TryLookupAttribute(string name, out AttributeSymbol? attribute)
        {
            attribute = null;

            if (_attributes is not null && _attributes.TryGetValue(name, out attribute))
            {
                return true;
            }

            if (Parent is null)
            {
                return false;
            }

            return Parent.TryLookupAttribute(name, out attribute);
        }

        public bool TryLookupEnumType(string name, out EnumSymbol? enumType)
        {
            enumType = null;

            if (_enumTypes is not null && _enumTypes.TryGetValue(name, out enumType))
            {
                return true;
            }

            if (Parent is null)
            {
                return false;
            }

            return Parent.TryLookupEnumType(name, out enumType);
        }

        public bool TryLookupFunction(string name, out FunctionSymbol? function)
        {
            function = null;

            if (_functions is not null && _functions.TryGetValue(name, out function))
            {
                return true;
            }

            if (Parent is null)
            {
                return false;
            }

            return Parent.TryLookupFunction(name, out function);
        }

        public bool TryLookupType(string name, out StructSymbol? type)
        {
            type = null;

            if (_types is not null && _types.TryGetValue(name, out type))
            {
                return true;
            }

            if (Parent is null)
            {
                return false;
            }

            return Parent.TryLookupType(name, out type);
        }

        public bool TryLookupTypeSymbol(string name, out TypeSymbol? typeSymbol)
        {
            typeSymbol = null;

            if (_typeSymbols is not null && _typeSymbols.TryGetValue(name, out typeSymbol))
            {
                return true;
            }

            if (Parent is null)
            {
                return false;
            }

            return Parent.TryLookupTypeSymbol(name, out typeSymbol);
        }

        public bool TryLookupVariable(string name, out VariableSymbol? variable)
        {
            variable = null;

            if (_variables is not null && _variables.TryGetValue(name, out variable))
            {
                return true;
            }

            if (Parent is null)
            {
                return false;
            }

            return Parent.TryLookupVariable(name, out variable);
        }

        #endregion

    }
}
