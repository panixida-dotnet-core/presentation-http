using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private ITypeSymbol BindType(ITypeSymbol type, IReadOnlyList<IMethodSymbol> path)
    {
        return Substitute(type, symbols.Compilation, path, path.Count - 1);
    }

    private static ITypeSymbol Substitute(ITypeSymbol type, Compilation compilation, IReadOnlyList<IMethodSymbol> path, int scope)
    {
        if (type is ITypeParameterSymbol parameter)
        {
            return SubstituteParameter(parameter, compilation, path, scope);
        }

        if (type is IArrayTypeSymbol array)
        {
            var element = Substitute(array.ElementType, compilation, path, scope);
            return HttpSymbols.Same(element, array.ElementType) ? type : compilation.CreateArrayTypeSymbol(element, array.Rank);
        }

        if (type is not INamedTypeSymbol named || scope < 0)
        {
            return type;
        }

        var definition = named.ConstructedFrom;
        if (named.ContainingType is { } container)
        {
            var bound = (INamedTypeSymbol)Substitute(container, compilation, path, scope);
            if (!HttpSymbols.Same(container, bound))
            {
                definition = bound.GetTypeMembers(named.Name, named.Arity)
                    .Single(member => HttpSymbols.Same(member.OriginalDefinition, named.OriginalDefinition));
            }
        }

        if (named.Arity == 0)
        {
            return definition;
        }

        var arguments = named.TypeArguments.Select(argument => Substitute(argument, compilation, path, scope)).ToArray();
        return HttpSymbols.Same(definition, named.ConstructedFrom) && arguments.SequenceEqual(named.TypeArguments, SymbolEqualityComparer.Default)
            ? named : definition.Construct(arguments);
    }

    private static ITypeSymbol SubstituteParameter(ITypeParameterSymbol parameter, Compilation compilation,
        IReadOnlyList<IMethodSymbol> path, int scope)
    {
        for (var index = scope; index >= 0; index--)
        {
            if (FindTypeArgument(parameter, path[index]) is { } argument)
            {
                return Substitute(argument, compilation, path, index - 1);
            }
        }

        return parameter;
    }

    internal static ITypeSymbol? FindTypeArgument(ITypeParameterSymbol parameter, IMethodSymbol method)
    {
        if (parameter.DeclaringMethod is { } declaringMethod)
        {
            return HttpSymbols.Same(HttpSymbols.MethodDefinition(method), HttpSymbols.MethodDefinition(declaringMethod))
                ? method.TypeArguments[parameter.Ordinal]
                : null;
        }

        for (var owner = method.ContainingType; owner is not null; owner = owner.ContainingType)
        {
            if (HttpSymbols.Same(owner.OriginalDefinition, parameter.DeclaringType!.OriginalDefinition))
            {
                return owner.TypeArguments[parameter.Ordinal];
            }
        }

        return null;
    }

    internal readonly struct Payload(ITypeSymbol? type, bool isHttpOk, bool isTypedOk)
    {
        internal ITypeSymbol? Type { get; } = type;
        internal bool IsHttpOk { get; } = isHttpOk;
        internal bool IsTypedOk { get; } = isTypedOk;
    }
}
