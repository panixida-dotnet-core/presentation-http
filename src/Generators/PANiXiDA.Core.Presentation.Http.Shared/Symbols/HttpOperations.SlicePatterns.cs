using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private const string LengthPropertyName = "Length";
    private const string CountPropertyName = "Count";
    private const string IndexMetadataName = "System.Index";

    private static IEnumerable<IMethodSymbol> ListSliceAccessors(IListPatternOperation pattern) =>
        pattern.Patterns.OfType<ISlicePatternOperation>()
            .Where(slice => RequiresSliceValue(slice.Pattern))
            .Select(slice => slice.SliceSymbol is IPropertySymbol property ? property.GetMethod : slice.SliceSymbol as IMethodSymbol)
            .OfType<IMethodSymbol>();

    private static bool RequiresSliceValue(IPatternOperation? pattern) => pattern switch
    {
        null or IDiscardPatternOperation => false,
        IDeclarationPatternOperation declaration => declaration.DeclaredSymbol is not null || RequiresSliceTypeTest(declaration),
        ITypePatternOperation type => RequiresSliceTypeTest(type),
        IRecursivePatternOperation recursive => RequiresRecursiveSliceValue(recursive),
        IListPatternOperation list => list.Patterns.Any(element => element is ISlicePatternOperation nested
            ? RequiresSliceValue(nested.Pattern) : ReadsListElement(element)),
        INegatedPatternOperation negation => RequiresSliceValue(negation.Pattern),
        IBinaryPatternOperation binary => RequiresSliceValue(binary.LeftPattern) || RequiresSliceValue(binary.RightPattern),
        _ => true
    };

    private static bool RequiresSliceTypeTest(IPatternOperation pattern) =>
        !pattern.SemanticModel!.Compilation.ClassifyCommonConversion(pattern.InputType, pattern.NarrowedType).IsImplicit;

    private static bool RequiresRecursiveSliceValue(IRecursivePatternOperation pattern) =>
        pattern.DeclaredSymbol is not null || RequiresSliceTypeTest(pattern)
        || pattern.DeconstructSymbol is IMethodSymbol || pattern.DeconstructionSubpatterns.Any(RequiresSliceValue)
        || pattern.PropertySubpatterns.Any(property => property.Pattern is not IDiscardPatternOperation && !OnlyReadsSliceLength(property));

    private static bool OnlyReadsSliceLength(IPropertySubpatternOperation subpattern)
    {
        if (subpattern.Member is not IPropertyReferenceOperation { Instance: IInstanceReferenceOperation instance, Property.Type.SpecialType: SpecialType.System_Int32 } member)
        {
            return false;
        }

        return instance.Type is IArrayTypeSymbol
            ? member.Property.Name == LengthPropertyName
            : HttpSymbols.Same(member.Property, SliceLengthProperty(instance));
    }

    private static IPropertySymbol? SliceLengthProperty(IInstanceReferenceOperation instance)
    {
        var model = instance.SemanticModel!;
        var position = instance.Syntax.SpanStart;
        var indexType = model.Compilation.GetTypeByMetadataName(IndexMetadataName);
        var indexers = SliceMemberTypes(instance.Type!).SelectMany(type => type.GetMembers()).OfType<IPropertySymbol>();
        if (!indexers.Any(property => SupportsSliceIndex(property, indexType, model, position)))
        {
            return null;
        }

        var lengths = model.LookupSymbols(position, instance.Type).OfType<IPropertySymbol>()
            .Where(property => property.Type.SpecialType == SpecialType.System_Int32 && property.GetMethod is { IsStatic: false } getter
                && model.IsAccessible(position, getter));
        return lengths.FirstOrDefault(property => property.Name == LengthPropertyName) ?? lengths.FirstOrDefault(property => property.Name == CountPropertyName);
    }

    private static IEnumerable<ITypeSymbol> SliceMemberTypes(ITypeSymbol receiver)
    {
        for (ITypeSymbol? type = receiver; type is not null; type = type.BaseType)
        {
            yield return type;
        }

        if (receiver.TypeKind == TypeKind.Interface)
        {
            foreach (var contract in receiver.AllInterfaces)
            {
                yield return contract;
            }
        }
    }

    private static bool SupportsSliceIndex(IPropertySymbol property, INamedTypeSymbol? indexType, SemanticModel model, int position) =>
        property.IsIndexer && property.GetMethod is { } getter && model.IsAccessible(position, getter) && property.Parameters.Length == 1
        && (property.Parameters[0].Type.SpecialType == SpecialType.System_Int32 || HttpSymbols.Same(property.Parameters[0].Type, indexType));
}
