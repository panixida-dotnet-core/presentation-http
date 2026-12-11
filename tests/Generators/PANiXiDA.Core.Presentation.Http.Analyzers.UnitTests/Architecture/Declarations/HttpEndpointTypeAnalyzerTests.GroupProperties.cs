using System.Reflection;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Endpoints;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Declarations;

public sealed partial class HttpEndpointTypeAnalyzerTests
{
    private static readonly string[] s_groupProperties = [nameof(IEndpointGroup.ApiVersion), nameof(IEndpointGroup.Name), nameof(IEndpointGroup.Route)];

    [Theory(DisplayName = "Group metadata resolves the same public instance properties as reflection")]
    [InlineData(SourceExtension, false)]
    [InlineData(GeneratedExtension, false)]
    [InlineData(SourceExtension, true)]
    public async Task GroupPropertiesMatchReflection(string extension, bool useGenerator)
    {
        using var workspace = new HttpWorkspace();
        var compilation = await CompileAsync(workspace, useGenerator, (WidgetsGroup + extension, """
            namespace Sample.Presentation.Features.Widgets;

            internal abstract class GroupBase : IEndpointGroup
            {
                public string Route { get; private set; } = "/widgets";
                public string Name { get; protected init; } = "Widgets";
                public ApiVersion ApiVersion => new(1, 0);
                public void Map(IEndpointRouteBuilder endpoints) { }
            }

            internal sealed class Inherited : GroupBase;
            internal sealed class StaticShadow : GroupBase { public new static string Name => "Widgets"; }
            internal sealed class Hidden : GroupBase { public new string Name => "Widgets"; }
            internal sealed class PrivateShadow : GroupBase { private new string Name => "Widgets"; }
            internal sealed class SetterOnly : GroupBase { public new string Name { set { } } }
            internal sealed class PublicSetter : GroupBase { public new string Name { private get; set; } = "Widgets"; }
            internal sealed class Ambiguous : GroupBase { public new int Name => 1; }
            internal abstract class Intermediate : GroupBase { private new string Name => "Widget"; }
            internal sealed class InheritsThroughPrivate : Intermediate;

            internal sealed class ExplicitWithPublic : GroupBase, IEndpointGroup
            {
                string IEndpointGroup.Name => "Other";
                public new string Name => "Widgets";
            }

            internal sealed class ExplicitOnly : GroupBase, IEndpointGroup
            {
                string IEndpointGroup.Name => "Widgets";
                private new string Name => "Widgets";
            }

            internal sealed class OwnSetters : GroupBase
            {
                public new string Name => "Widgets";
                public new string Route { get; private init; } = "/widgets";
                public new ApiVersion ApiVersion { get; set; } = new(1, 0);
            }

            internal abstract class GenericBase<T> : GroupBase { public new virtual T? Name => default; }
            internal sealed class GenericOverride : GenericBase<string> { public override string Name => "Widgets"; }
            internal abstract class MiddleOverride<T> : GenericBase<T> { public override T? Name => default; }
            internal sealed class DeepOverride : MiddleOverride<string> { public override string Name => "Widgets"; }
            internal abstract class FixedMiddleOverride : GenericBase<string> { public override string Name => "Widgets"; }
            internal sealed class HiddenOverride : FixedMiddleOverride { public new string Name => "Widgets"; }
            internal sealed class GenericShadow : GenericBase<string> { public new string Name => "Widgets"; }
            internal abstract class GenericContainer<T> : GroupBase { public new T? Name => default; }
            internal sealed class GenericSameSlot<T> : GenericContainer<T> { public new T? Name => default; }
            internal sealed class GenericOuter<TOuter>
            {
                internal sealed class NestedGroup<TInner> : GenericContainer<TInner> { public new TInner? Name => default; }
            }

            internal abstract class IndexBase : GroupBase
            {
                [System.Runtime.CompilerServices.IndexerName("Name")]
                public string this[int value] => "Widgets";
            }

            internal sealed class IndexShadow : IndexBase
            {
                [System.Runtime.CompilerServices.IndexerName("Name")]
                public new string this[int value] => "Widgets";
            }

            internal sealed class OtherIndex : IndexBase
            {
                [System.Runtime.CompilerServices.IndexerName("Name")]
                public string this[string value] => "Widgets";
            }

            internal abstract class ObjectBase : GroupBase { public new virtual object Name => "Widgets"; }
            internal sealed class DynamicShadow : ObjectBase { public new dynamic Name => "Widgets"; }
            internal sealed class CovariantOverride : ObjectBase { public override string Name => "Widgets"; }

            internal abstract class RefBase : GroupBase
            {
                private string value = "Widgets";
                public new ref string Name => ref value;
            }

            internal sealed class RefShadow : RefBase
            {
                private string value = "Widgets";
                public new ref readonly string Name => ref value;
            }

            internal sealed partial class PartialGroup : GroupBase { public new partial string Name { get; } }
            internal sealed partial class PartialGroup { public new partial string Name => "Widgets"; }
            """));
        var diagnostics = await HttpWorkspace.AnalyzeAsync(compilation, workspace.Project.AnalyzerOptions);
        using var output = new MemoryStream();
        compilation.Emit(output, cancellationToken: HttpWorkspace.Token).Success.ShouldBeTrue();
        var reflected = Assembly.Load(output.ToArray()).GetTypes().Where(type => type.IsClass && !type.IsAbstract
            && typeof(IEndpointGroup).IsAssignableFrom(type));
        var expected = reflected.SelectMany(type => s_groupProperties.Where(name => !HasPublicGetterOnly(type, name))
            .Select(name => (Type: type.Name.Split('`')[0], Name: name))).Order().ToArray();

        diagnostics.Where(diagnostic => diagnostic.Id == HttpDiagnosticIds.GroupProperty)
            .Select(diagnostic => expected.Single(item => diagnostic.GetMessage().Contains($"'{item.Type}.{item.Name}'", StringComparison.Ordinal)))
            .Order().ShouldBe(expected);
    }

    private static bool HasPublicGetterOnly(Type type, string name)
    {
        try
        {
            return type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public) is { CanRead: true, SetMethod: null };
        }
        catch (AmbiguousMatchException)
        {
            return false;
        }
    }
}
