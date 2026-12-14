using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static ImmutableArray<SyntaxReference> ImplementationDeclarations(IMethodSymbol method) =>
        IsImplicitDefaultConstructor(method) || method is { MethodKind: MethodKind.StaticConstructor, IsImplicitlyDeclared: true }
        ? method.ContainingType.DeclaringSyntaxReferences : HttpSymbols.MethodImplementation(method).DeclaringSyntaxReferences;

    private static bool IsImplicitDefaultConstructor(IMethodSymbol? method) =>
        method is { MethodKind: MethodKind.Constructor, IsImplicitlyDeclared: true, Parameters.IsEmpty: true };

    private static IEnumerable<IMethodSymbol> ExecutedMethods(IMethodSymbol method, Compilation compilation)
    {
        for (IMethodSymbol? current = method; current is not null; current = ImplicitBaseConstructor(current, compilation))
        {
            yield return current;
            if (InvokesTypeInitializer(current))
            {
                foreach (var initializer in current.ContainingType.StaticConstructors.Where(initializer => !initializer.IsImplicitlyDeclared))
                {
                    yield return initializer;
                }
            }
        }
    }

    private static bool InvokesTypeInitializer(IMethodSymbol method) =>
        method.MethodKind is not (MethodKind.StaticConstructor or MethodKind.LocalFunction or MethodKind.AnonymousFunction)
        && (method.IsStatic || method.MethodKind == MethodKind.Constructor || method.ContainingType.IsValueType);

    internal static bool SuppressesTypeInitializer(IMethodSymbol initializer, IMethodSymbol active) =>
        initializer.MethodKind == MethodKind.StaticConstructor && HttpSymbols.Same(initializer.ContainingType, active.ContainingType)
        && (active.MethodKind == MethodKind.StaticConstructor || !initializer.IsImplicitlyDeclared && InvokesTypeInitializer(active));

    internal static IMethodSymbol? ImplicitBaseConstructor(IMethodSymbol method, Compilation compilation)
    {
        if (!IsImplicitDefaultConstructor(method) || method.ContainingType is not { TypeKind: TypeKind.Class, BaseType: { } baseType })
        {
            return null;
        }

        var applicable = baseType.InstanceConstructors.Where(constructor => compilation.IsSymbolAccessibleWithin(constructor, method.ContainingType)
            && constructor.Parameters.All(parameter => parameter.IsOptional || parameter.IsParams)).ToArray();
        var parameterless = applicable.FirstOrDefault(constructor => constructor.Parameters.IsEmpty);
        var normalForm = applicable.Where(constructor => constructor.Parameters.All(parameter => !parameter.IsParams)).ToArray();
        return parameterless ?? HttpSymbols.SingleOrDefaultIfUnique(normalForm.Length > 0 ? normalForm : applicable);
    }

    private static IEnumerable<IOperation> OmittedParameterValue(IOperation call, IParameterSymbol parameter, CancellationToken cancellationToken)
    {
        var compilation = call.SemanticModel!.Compilation;
        return parameter.DeclaringSyntaxReferences.Select(reference => Initializer(reference.GetSyntax(cancellationToken)))
            .OfType<EqualsValueClauseSyntax>()
            .Select(initializer => compilation.GetSemanticModel(initializer.SyntaxTree).GetOperation(initializer.Value, cancellationToken))
            .OfType<IOperation>();
    }

    internal static IEnumerable<IOperation> ConstructorInitializers(IMethodSymbol method, Compilation compilation, CancellationToken cancellationToken)
    {
        if (method.MethodKind is not (MethodKind.Constructor or MethodKind.StaticConstructor) || IsRecordCopyConstructor(method)
            || method.DeclaringSyntaxReferences.Any(reference =>
            reference.GetSyntax(cancellationToken) is ConstructorDeclarationSyntax { Initializer.ThisOrBaseKeyword.RawKind: (int)SyntaxKind.ThisKeyword }))
        {
            return [];
        }

        var isStatic = method.MethodKind == MethodKind.StaticConstructor;
        return method.ContainingType.GetMembers().Where(member => member.IsStatic == isStatic)
            .SelectMany(member => member.DeclaringSyntaxReferences)
            .Select(reference => Initializer(reference.GetSyntax(cancellationToken))).OfType<EqualsValueClauseSyntax>()
            .Select(initializer => compilation.GetSemanticModel(initializer.SyntaxTree).GetOperation(initializer, cancellationToken))
            .OfType<IOperation>();
    }

    private static EqualsValueClauseSyntax? Initializer(SyntaxNode syntax) => syntax switch
    {
        VariableDeclaratorSyntax variable => variable.Initializer,
        PropertyDeclarationSyntax property => property.Initializer,
        ParameterSyntax parameter => parameter.Default,
        _ => null
    };
}
