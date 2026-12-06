using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Presentation.Http.Shared;

namespace PANiXiDA.Core.Presentation.Http.Analyzers;

internal sealed partial class HttpResultPayloads
{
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
        if (named.ContainingType is { } container && Substitute(container, compilation, path, scope) is INamedTypeSymbol bound
            && !HttpSymbols.Same(container, bound))
        {
            definition = bound.GetTypeMembers(named.Name, named.Arity)
                .FirstOrDefault(member => HttpSymbols.Same(member.OriginalDefinition, named.OriginalDefinition)) ?? definition;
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

    private static ITypeSymbol? FindTypeArgument(ITypeParameterSymbol parameter, IMethodSymbol method)
    {
        if (HttpSymbols.Same(method.OriginalDefinition, parameter.DeclaringMethod?.OriginalDefinition))
        {
            return method.TypeArguments[parameter.Ordinal];
        }

        for (var owner = method.ContainingType; owner is not null; owner = owner.ContainingType)
        {
            if (HttpSymbols.Same(owner.OriginalDefinition, parameter.DeclaringType?.OriginalDefinition))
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
