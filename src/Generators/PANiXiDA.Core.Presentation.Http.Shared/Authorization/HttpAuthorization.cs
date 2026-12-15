using System.Globalization;
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Authorization;

internal static class HttpAuthorization
{
    private const string AttributePrefix = "attribute";
    private const string ArrayPrefix = "array";
    private const string FieldPrefix = "field";
    private const string PartSeparator = ":";

    internal static string? Declaration(IInvocationOperation call, PolicyFields? policyFields = null)
    {
        var receiver = HttpOperations.ReceiverArgument(call);
        var arguments = call.Arguments.Where(argument => argument != receiver).ToArray();
        if (arguments.Length == 0)
        {
            return call.TargetMethod.Name;
        }

        return EncodeParts(call.TargetMethod.Name + PartSeparator, arguments.Select(argument => Value(argument.Value, policyFields)));
    }

    internal static bool CanRemove(IInvocationOperation call)
    {
        return Declaration(call) is HttpMemberNames.RequireAuthorization or HttpMemberNames.AllowAnonymous;
    }

    private static string? Value(IOperation operation, PolicyFields? policyFields)
    {
        var value = HttpOperations.Unwrap(operation)!;
        if (value.ConstantValue.HasValue && value.ConstantValue.Value is string text)
        {
            return Encode(text);
        }

        if (policyFields is not null && value is IFieldReferenceOperation reference)
        {
            return policyFields.Key(reference.Field);
        }

        if (value is IObjectCreationOperation creation
            && creation.Type!.ToDisplayString() == HttpMetadataNames.AuthorizeAttribute)
        {
            var arguments = creation.Arguments.Select(argument => Value(argument.Value, policyFields));
            var properties = creation.Initializer?.Initializers.OfType<ISimpleAssignmentOperation>()
                .Where(assignment => assignment.Target is IPropertyReferenceOperation)
                .OrderBy(assignment => ((IPropertyReferenceOperation)assignment.Target).Property.Name, StringComparer.Ordinal)
                .Select(assignment => Value(assignment.Value, policyFields) is { } propertyValue
                    ? ((IPropertyReferenceOperation)assignment.Target).Property.Name + propertyValue : null) ?? [];
            return EncodeParts(AttributePrefix, arguments.Concat(properties));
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

        return EncodeParts(ArrayPrefix, items.Select(item => Value(item, policyFields)));
    }

    private static string? EncodeParts(string prefix, IEnumerable<string?> parts)
    {
        var encoded = new StringBuilder(prefix);
        foreach (var part in parts)
        {
            if (part is null)
            {
                return null;
            }

            encoded.Append(Encode(part));
        }

        return encoded.ToString();
    }

    private static string Encode(string value)
    {
        return value.Length.ToString(CultureInfo.InvariantCulture) + PartSeparator + value;
    }

    // Scope field identities to one comparison. Code fixes use only declarations known without a field lookup.
    internal sealed class PolicyFields(Compilation compilation)
    {
        private readonly Dictionary<IFieldSymbol, int> ids = new(SymbolEqualityComparer.Default);

        internal string? Key(IFieldSymbol field)
        {
            if (!field.IsStatic || !field.IsReadOnly
                || field.Type.SpecialType != SpecialType.System_String
                    && !HttpSymbols.Same(field.Type, compilation.GetTypeByMetadataName(HttpMetadataNames.AuthorizationPolicy))
                || field.GetAttributes().Any(attribute =>
                    HttpSymbols.Same(attribute.AttributeClass, compilation.GetTypeByMetadataName(HttpMetadataNames.ThreadStaticAttribute))))
            {
                return null;
            }

            if (!ids.TryGetValue(field, out var id))
            {
                id = ids.Count;
                ids.Add(field, id);
            }

            return FieldPrefix + id.ToString(CultureInfo.InvariantCulture);
        }
    }
}
