using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private const string ExceptionArgument = "exception";

    internal static bool IsFilterEvaluation(SyntaxNode site) => site.Ancestors()
        .TakeWhile(ancestor => ancestor is not (BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax))
        .Any(ancestor => ancestor is CatchFilterClauseSyntax);

    internal static FaultType ThrownType(IThrowOperation thrown, Compilation compilation, Func<IOperation, IOperation> resolve)
    {
        if (Unwrap(thrown.Exception) is not { } exception)
        {
            return default;
        }

        var value = resolve(exception);
        return value.ConstantValue is { HasValue: true, Value: null }
            ? new FaultType(compilation.GetTypeByMetadataName(HttpMetadataNames.NullReferenceException), isExact: true)
            : new FaultType(value.Type, value is IObjectCreationOperation);
    }

    internal static FaultType? FrameworkTaskFault(IInvocationOperation call, Compilation compilation, Func<IOperation, IOperation> resolve)
    {
        if (!IsFrameworkAwaitable(call.TargetMethod.ContainingType, compilation))
        {
            return null;
        }

        return call.TargetMethod.Name switch
        {
            nameof(Task.FromCanceled) when MayBeCanceled(resolve(Unwrap(call.Arguments[0].Value)!), compilation, resolve) =>
                CanceledTaskFault(compilation),
            nameof(Task.FromException) => FrameworkTaskException(call, resolve),
            nameof(Task.Delay) when IsCanceledDelay(call, compilation, resolve) => CanceledTaskFault(compilation),
            _ => null
        };
    }

    internal static FaultType CanceledTaskFault(Compilation compilation) =>
        new(compilation.GetTypeByMetadataName(HttpMetadataNames.TaskCanceledException), isExact: true);

    private static FaultType? FrameworkTaskException(IInvocationOperation call, Func<IOperation, IOperation> resolve)
    {
        var exception = resolve(Unwrap(Argument(call, ExceptionArgument)!.Value)!);
        return exception.ConstantValue is { HasValue: true, Value: null }
            ? null : new FaultType(exception.Type, exception is IObjectCreationOperation);
    }

    private static bool MayBeCanceled(IOperation token, Compilation compilation, Func<IOperation, IOperation> resolve) => token switch
    {
        IDefaultValueOperation => false,
        IObjectCreationOperation creation => creation.Arguments.Any(argument => BoundBoolean(argument.Value, resolve) != false),
        IPropertyReferenceOperation property when property.Property.Name == nameof(CancellationToken.None)
            && HttpSymbols.Same(property.Property.ContainingType, compilation.GetTypeByMetadataName(HttpMetadataNames.CancellationToken)) => false,
        _ => true
    };

    internal static bool? CatchFilterValue(CatchClauseSyntax clause, SemanticModel model, Func<IOperation, IOperation> resolve,
        CancellationToken cancellationToken)
    {
        if (clause.Filter is not { } filter)
        {
            return true;
        }

        var condition = model.GetOperation(filter.FilterExpression, cancellationToken);
        var value = BoundBoolean(condition, resolve);
        return value is true ? BoundBoolean(condition, resolve, requireKnownEvaluation: true) : value;
    }

    internal static bool CatchMatchesFault(CatchClauseSyntax clause, SemanticModel model, FaultType fault, CancellationToken cancellationToken,
        bool possible = false)
    {
        if (clause.Declaration is null)
        {
            return true;
        }

        if (fault.Type is not { } faultType)
        {
            return possible;
        }

        var catchType = model.GetTypeInfo(clause.Declaration.Type, cancellationToken).Type!;
        return CanCatch(faultType, catchType) || possible && !fault.IsExact && CanCatch(catchType, faultType);

        bool CanCatch(ITypeSymbol source, ITypeSymbol target) => model.Compilation.ClassifyCommonConversion(source, target)
            is { IsImplicit: true, IsReference: true } or { IsIdentity: true };
    }

    internal static FaultType PropagatedFault(IMethodSymbol method, FaultType fault, Compilation compilation) =>
        method.MethodKind == MethodKind.StaticConstructor
            ? new FaultType(compilation.GetTypeByMetadataName(HttpMetadataNames.TypeInitializationException), isExact: true) : fault;

    internal readonly struct FaultType(ITypeSymbol? type, bool isExact)
    {
        internal ITypeSymbol? Type { get; } = type;
        internal bool IsExact { get; } = isExact;
    }
}
