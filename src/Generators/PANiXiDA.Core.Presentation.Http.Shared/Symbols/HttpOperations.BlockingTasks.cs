using System.Runtime.CompilerServices;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static IOperation? ObservedTask(IOperation operation, Compilation compilation, CancellationToken cancellationToken) =>
        operation is IAwaitOperation awaited ? AwaitedValue(awaited.Operation, compilation, cancellationToken)
            : BlockingTask(operation, compilation, cancellationToken);

    internal static FaultType TaskObservationFault(IOperation observation, FaultType fault, Compilation compilation) =>
        observation is IInvocationOperation { TargetMethod.Name: nameof(Task.Wait) or nameof(Task.WaitAll) }
        || observation is IPropertyReferenceOperation property && IsTaskResultProperty(property, compilation)
            ? new FaultType(compilation.GetTypeByMetadataName(HttpMetadataNames.AggregateException), isExact: true) : fault;

    internal static IOperation? BlockingTask(IOperation? observation, Compilation compilation, CancellationToken cancellationToken) => observation switch
    {
        IInvocationOperation call => BlockingInvocationTask(call, compilation, cancellationToken),
        IPropertyReferenceOperation property when IsAwaitableResultRead(property, compilation) => ResolveLocalValue(property.Instance, cancellationToken),
        _ => null
    };

    private static bool IsAwaitableResultRead(IPropertyReferenceOperation access, Compilation compilation) =>
        access.Property.Name == nameof(Task<>.Result)
        && (IsTaskResultProperty(access, compilation)
            || HttpSymbols.Same(access.Property.ContainingType.OriginalDefinition, compilation.GetTypeByMetadataName(HttpMetadataNames.ValueTaskOfValue)))
        && !IsNameOfArgument(access);

    private static bool IsTaskResultProperty(IPropertyReferenceOperation access, Compilation compilation) =>
        HttpSymbols.Same(access.Property.ContainingType.OriginalDefinition, compilation.GetTypeByMetadataName(HttpMetadataNames.TaskOfValue));

    private static bool IsNameOfArgument(IOperation operation)
    {
        for (var parent = operation.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is INameOfOperation)
            {
                return true;
            }
        }

        return false;
    }

    private static IOperation? BlockingInvocationTask(IInvocationOperation call, Compilation compilation, CancellationToken cancellationToken)
    {
        if (IsBlockingTaskJoin(call, compilation))
        {
            return call;
        }

        if (call.TargetMethod.Name == nameof(Task.Wait) && call.TargetMethod.Parameters.IsEmpty
            && IsDeclaredBy(call, compilation.GetTypeByMetadataName(HttpMetadataNames.Task)))
        {
            return ResolveLocalValue(call.Instance, cancellationToken);
        }

        if (call.TargetMethod.Name != nameof(TaskAwaiter.GetResult)
            || ResolveLocalValue(call.Instance, cancellationToken) is not IInvocationOperation awaiter
            || awaiter.TargetMethod.Name != nameof(Task.GetAwaiter))
        {
            return null;
        }

        var operand = ResolveLocalValue(awaiter.Instance, cancellationToken);
        if (IsFrameworkAwaitable(awaiter.TargetMethod.ContainingType, compilation))
        {
            return operand;
        }

        return operand is IInvocationOperation configure && HasCompatibleAwaitConfiguration(configure, compilation, cancellationToken)
            ? ResolveLocalValue(configure.Instance, cancellationToken) : null;
    }

    private static bool IsBlockingTaskJoin(IInvocationOperation call, Compilation compilation) =>
        call.TargetMethod.Name == nameof(Task.WaitAll) && call.TargetMethod.Parameters.Length == 1
        && IsDeclaredBy(call, compilation.GetTypeByMetadataName(HttpMetadataNames.Task));
}
