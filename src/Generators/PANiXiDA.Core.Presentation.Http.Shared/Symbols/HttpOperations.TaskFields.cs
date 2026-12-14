using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static (IOperation Value, TaskObservation Observation)? ObservedTaskField(IOperation operation, Compilation compilation,
        TaskObservation observation, CancellationToken cancellationToken)
    {
        if (operation is not IFieldReferenceOperation { Field.IsReadOnly: true } reference
            || observation.FollowingField(reference.Field) is not { } fieldObservation)
        {
            return null;
        }

        return StableReadonlyFieldInitializer(reference.Field.OriginalDefinition, compilation, cancellationToken) is { } initializer
            ? (initializer, fieldObservation) : null;
    }

    private static IOperation? StableReadonlyFieldInitializer(IFieldSymbol field, Compilation compilation, CancellationToken cancellationToken)
    {
        var declaration = HttpSymbols.SingleOrDefaultIfUnique(field.DeclaringSyntaxReferences);
        if (declaration is null || !compilation.ContainsSyntaxTree(declaration.SyntaxTree)
            || declaration.GetSyntax(cancellationToken) is not VariableDeclaratorSyntax { Initializer.Value: { } value })
        {
            return null;
        }

        var initializer = compilation.GetSemanticModel(declaration.SyntaxTree).GetOperation(value, cancellationToken);
        return initializer is not null && !initializer.DescendantsAndSelf().OfType<IParameterReferenceOperation>().Any()
            && !ReadonlyFieldWriters(field).Where(method => !method.IsImplicitlyDeclared)
                .SelectMany(method => ImplementationDeclarations(method)).Any(site => WritesReadonlyField(site, field, compilation, cancellationToken))
            ? initializer : null;
    }

    private static IEnumerable<IMethodSymbol> ReadonlyFieldWriters(IFieldSymbol field)
    {
        var type = field.ContainingType;
        return field.IsStatic ? type.StaticConstructors : type.InstanceConstructors.Concat(type.GetMembers().OfType<IPropertySymbol>()
            .Select(property => property.SetMethod).OfType<IMethodSymbol>().Where(setter => setter.IsInitOnly));
    }

    private static bool WritesReadonlyField(SyntaxReference declaration, IFieldSymbol field, Compilation compilation, CancellationToken cancellationToken)
    {
        var body = declaration.GetSyntax(cancellationToken);
        var model = compilation.GetSemanticModel(body.SyntaxTree);
        return ExecutableNodes(body).OfType<ExpressionSyntax>()
            .Select(expression => model.GetOperation(expression, cancellationToken)).OfType<IFieldReferenceOperation>()
            .Any(reference => HttpSymbols.Same(reference.Field.OriginalDefinition, field) && IsWriteReference(reference, reference.Syntax, body));
    }

    internal readonly struct TaskObservation
    {
        private readonly ImmutableHashSet<IFieldSymbol>? fields;

        private TaskObservation(int resultDepth, ImmutableHashSet<IFieldSymbol>? fields)
        {
            ResultDepth = resultDepth;
            this.fields = fields;
        }

        internal int ResultDepth { get; }

        internal TaskObservation WithResultDepth(int depth) => new(depth, fields);

        internal TaskObservation? FollowingField(IFieldSymbol field)
        {
            var active = fields ?? ImmutableHashSet.Create<IFieldSymbol>(SymbolEqualityComparer.Default);
            var next = active.Add(field);
            return ReferenceEquals(active, next) ? null : new TaskObservation(ResultDepth, next);
        }
    }
}
