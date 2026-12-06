using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared;

internal static class HttpAuthorization
{
    private const string AttributePrefix = "attribute";
    private const string ArrayPrefix = "array";
    private const string PartSeparator = ":";

    internal static string? Declaration(IInvocationOperation call)
    {
        var receiver = HttpOperations.ReceiverArgument(call);
        var arguments = call.Arguments.Where(argument => argument != receiver).ToArray();
        if (arguments.Length == 0)
        {
            return call.TargetMethod.Name;
        }

        var parts = arguments.Select(argument => Value(argument.Value)).ToArray();
        return parts.Any(part => part is null)
            ? null
            : call.TargetMethod.Name + PartSeparator + string.Concat(parts.Select(Encode));
    }

    internal static bool CanRemove(IInvocationOperation call)
    {
        return Declaration(call) is HttpMemberNames.RequireAuthorization or HttpMemberNames.AllowAnonymous;
    }

    private static string? Value(Microsoft.CodeAnalysis.IOperation operation)
    {
        var value = HttpOperations.Unwrap(operation);
        if (value is null)
        {
            return null;
        }

        if (value.ConstantValue.HasValue && value.ConstantValue.Value is string text)
        {
            return Encode(text);
        }

        if (value is IObjectCreationOperation creation
            && creation.Type?.ToDisplayString() == HttpMetadataNames.AuthorizeAttribute)
        {
            var arguments = creation.Arguments.Select(argument => Value(argument.Value));
            var properties = creation.Initializer?.Initializers.OfType<ISimpleAssignmentOperation>()
                .Where(assignment => assignment.Target is IPropertyReferenceOperation)
                .OrderBy(assignment => ((IPropertyReferenceOperation)assignment.Target).Property.Name, StringComparer.Ordinal)
                .Select(assignment => Value(assignment.Value) is { } propertyValue
                    ? ((IPropertyReferenceOperation)assignment.Target).Property.Name + propertyValue : null) ?? [];
            var parts = arguments.Concat(properties).ToArray();
            return parts.Any(part => part is null) ? null : AttributePrefix + string.Concat(parts.Select(Encode));
        }

        var items = value switch
        {
            IArrayCreationOperation { Initializer: { } array } => array.ElementValues,
            ICollectionExpressionOperation collection => collection.Elements,
            _ => default
        };
        if (items.IsDefault)
        {
            return null;
        }

        var elements = items.Select(Value).ToArray();
        return elements.Any(element => element is null) ? null : ArrayPrefix + string.Concat(elements.Select(Encode));
    }

    private static string Encode(string? value)
    {
        return (value?.Length ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture) + PartSeparator + value;
    }
}
