using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes;

internal static partial class HttpEdits
{
    private static ArgumentSyntax[]? ForwardedArguments(IMethodSymbol mapper, IObjectCreationOperation actual, IObjectCreationOperation mapped)
    {
        if (mapper.Parameters.Length != actual.Arguments.Length
            || actual.Arguments.Any(argument => argument.Value.DescendantsAndSelf().OfType<IInterpolatedStringHandlerCreationOperation>().Any())
            || mapped.Arguments.Any(argument => argument.Value is not IParameterReferenceOperation parameter
                || parameter.Parameter.Ordinal != argument.Parameter!.Ordinal || parameter.Parameter.RefKind != RefKind.None
                || !HttpSymbols.Same(parameter.Type, argument.Parameter.Type)))
        {
            return null;
        }

        return [.. actual.Arguments.OrderBy(argument => argument.Syntax.SpanStart).Select(argument => ((ArgumentSyntax)argument.Syntax)
            .WithNameColon(SyntaxFactory.NameColon(mapper.Parameters[argument.Parameter!.Ordinal].Name)))];
    }

    private static ArgumentSyntax[]? MemberArguments(IMethodSymbol mapper, IObjectCreationOperation actual, IObjectCreationOperation mapped)
    {
        if (mapper.Parameters.Length != 1 || mapper.Parameters[0] is not { RefKind: RefKind.None, Type.IsReferenceType: true } parameter
            || actual.Arguments.Length == 0)
        {
            return null;
        }

        var originalArguments = actual.Arguments.OrderBy(argument => argument.Syntax.SpanStart).ToArray();
        var mappedArguments = mapped.Arguments.OrderBy(argument => argument.Syntax.SpanStart).ToArray();
        ISymbol? source = null;
        ExpressionSyntax? receiver = null;
        for (var index = 0; index < originalArguments.Length; index++)
        {
            if (originalArguments[index].Parameter!.Ordinal != mappedArguments[index].Parameter!.Ordinal
                || originalArguments[index].Value is not IPropertyReferenceOperation { Instance: { } instance } original
                || mappedArguments[index].Value is not IPropertyReferenceOperation { Instance: IParameterReferenceOperation root } forwarded
                || !HttpSymbols.Same(root.Parameter, parameter) || !HttpSymbols.Same(original.Property, forwarded.Property)
                || !IsAutoProperty(original.Property)
                || original.Arguments.Length != 0 || forwarded.Arguments.Length != 0
                || !HttpSymbols.Same(instance.Type, parameter.Type) || instance.Syntax is not IdentifierNameSyntax syntax)
            {
                return null;
            }

            var symbol = instance switch
            {
                IParameterReferenceOperation reference when reference.Parameter.RefKind == RefKind.None => (ISymbol)reference.Parameter,
                ILocalReferenceOperation reference when reference.Local.RefKind == RefKind.None => reference.Local,
                _ => null
            };
            if (symbol is null || source is not null && !HttpSymbols.Same(source, symbol))
            {
                return null;
            }

            source = symbol;
            receiver = syntax;
        }

        return [SyntaxFactory.Argument(receiver!.WithoutTrivia())
            .WithNameColon(SyntaxFactory.NameColon(parameter.Name))];
    }

    private static bool IsAutoProperty(IPropertySymbol property)
    {
        return !property.IsVirtual && !property.IsOverride && property.DeclaringSyntaxReferences.Any(reference =>
            reference.GetSyntax() switch
            {
                ParameterSyntax => true,
                PropertyDeclarationSyntax { AccessorList: { } accessors } =>
                    accessors.Accessors.Any(accessor => accessor.IsKind(SyntaxKind.GetAccessorDeclaration)
                        && accessor.Body is null && accessor.ExpressionBody is null),
                _ => false
            });
    }

    private sealed class MapperCall(IMethodSymbol method, ArgumentSyntax[] arguments)
    {
        internal IMethodSymbol Method { get; } = method;
        internal ArgumentSyntax[] Arguments { get; } = arguments;
    }
}
