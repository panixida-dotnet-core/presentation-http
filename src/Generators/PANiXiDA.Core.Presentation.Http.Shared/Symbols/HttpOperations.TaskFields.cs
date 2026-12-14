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

        return StableTaskFieldInitializer(reference.Field.OriginalDefinition, compilation, cancellationToken) is { } initializer
            ? (initializer, fieldObservation) : null;
    }

    private static IOperation? StableTaskFieldInitializer(IFieldSymbol field, Compilation compilation, CancellationToken cancellationToken)
    {
        var declaration = HttpSymbols.SingleOrDefaultIfUnique(field.DeclaringSyntaxReferences);
        if (declaration is null || !compilation.ContainsSyntaxTree(declaration.SyntaxTree)
            || declaration.GetSyntax(cancellationToken) is not VariableDeclaratorSyntax { Initializer.Value: { } value })
        {
            return null;
        }

        var constructors = field.IsStatic ? field.ContainingType.StaticConstructors : field.ContainingType.InstanceConstructors;
        var initializer = compilation.GetSemanticModel(declaration.SyntaxTree).GetOperation(value, cancellationToken);
        return initializer is not null && !initializer.DescendantsAndSelf().OfType<IParameterReferenceOperation>().Any()
            && !constructors.Where(constructor => !constructor.IsImplicitlyDeclared)
                .SelectMany(constructor => ImplementationDeclarations(constructor)).Any(site => WritesTaskField(site, field, compilation, cancellationToken))
            ? initializer : null;
    }

    private static bool WritesTaskField(SyntaxReference declaration, IFieldSymbol field, Compilation compilation, CancellationToken cancellationToken)
    {
        var constructor = declaration.GetSyntax(cancellationToken);
        var model = compilation.GetSemanticModel(constructor.SyntaxTree);
        return ExecutableNodes(constructor).OfType<ExpressionSyntax>()
            .Select(expression => model.GetOperation(expression, cancellationToken)).OfType<IFieldReferenceOperation>()
            .Any(reference => HttpSymbols.Same(reference.Field.OriginalDefinition, field) && IsWriteReference(reference, reference.Syntax, constructor));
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
