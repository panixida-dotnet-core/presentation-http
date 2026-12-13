using System.Runtime.CompilerServices;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static IOperation? BlockingTask(IOperation? observation, Compilation compilation, CancellationToken cancellationToken) => observation switch
    {
        IInvocationOperation call => BlockingInvocationTask(call, compilation, cancellationToken),
        IPropertyReferenceOperation property when IsTaskResultRead(property, compilation) => ResolveLocalValue(property.Instance, cancellationToken),
        _ => null
    };

    private static bool IsTaskResultRead(IPropertyReferenceOperation access, Compilation compilation) =>
        access.Property.Name == nameof(Task<int>.Result)
        && HttpSymbols.Same(access.Property.ContainingType.OriginalDefinition, compilation.GetTypeByMetadataName(HttpMetadataNames.TaskOfValue))
        && !IsNameOfArgument(access);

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
