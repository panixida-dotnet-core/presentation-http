using System.Runtime.CompilerServices;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static (IOperation? Task, FaultType? WaitFault) ObservedTask(IOperation operation, Compilation compilation,
        Func<IOperation, IOperation> resolve, CancellationToken cancellationToken) => operation switch
        {
            IAwaitOperation awaited => (AwaitedValue(awaited.Operation, compilation, resolve, requireSynchronousContinuation: false, cancellationToken), null),
            IInvocationOperation wait when IsFrameworkTaskWait(wait, compilation) => ObserveFrameworkWait(wait, compilation, resolve, cancellationToken),
            _ => (BlockingTaskValue(operation, compilation, resolve, cancellationToken), null)
        };

    internal static FaultType TaskObservationFault(IOperation observation, FaultType fault, Compilation compilation) =>
        observation is IInvocationOperation { TargetMethod.Name: nameof(Task.Wait) or nameof(Task.WaitAll) }
        || observation is IPropertyReferenceOperation property && IsTaskResultProperty(property, compilation)
            ? new FaultType(compilation.GetTypeByMetadataName(HttpMetadataNames.AggregateException), isExact: true) : fault;

    internal static IOperation? BlockingTask(IOperation? observation, Compilation compilation, Func<IOperation, IOperation> resolve,
        CancellationToken cancellationToken)
    {
        if (observation is IInvocationOperation wait && IsFrameworkTaskWait(wait, compilation))
        {
            return WaitTimeout(wait, compilation, resolve) == Timeout.Infinite && WaitCancellation(wait, compilation, resolve) is false
                ? FrameworkWaitTask(wait, cancellationToken) : null;
        }

        return BlockingTaskValue(observation, compilation, resolve, cancellationToken);
    }

    private static IOperation? BlockingTaskValue(IOperation? observation, Compilation compilation, Func<IOperation, IOperation> resolve,
        CancellationToken cancellationToken) => observation switch
        {
            IInvocationOperation call => BlockingInvocationTask(call, compilation, resolve, cancellationToken),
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

    private static IOperation? BlockingInvocationTask(IInvocationOperation call, Compilation compilation, Func<IOperation, IOperation> resolve,
        CancellationToken cancellationToken)
    {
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

        return operand is IInvocationOperation configure && HasCompatibleAwaitConfiguration(configure, compilation, resolve)
            ? ResolveLocalValue(configure.Instance, cancellationToken) : null;
    }
}
