using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;

namespace PANiXiDA.Core.Presentation.Http.Architecture.UnitTests;

public sealed class HttpCodeFixTests
{
    private const string SimpleMap = """
        public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handler);
        private static NoContent Handler() => TypedResults.NoContent();
        """;

    [Theory(DisplayName = "The endpoint declaration fix updates references and is stable on a second pass")]
    [InlineData("PANHTTP006", "internal sealed", "List", "internal sealed class ListEndpoint")]
    [InlineData("PANHTTP007", "internal", "ListEndpoint", "internal sealed class ListEndpoint")]
    public async Task DeclarationFix(string id, string modifiers, string name, string expected)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint(name, SimpleMap, modifiers: modifiers);
        var reference = workspace.Add("Uses.cs", $$"""
            using Sample.Presentation.Features.Widgets.Read.List;
            internal static class Uses
            {
                internal static string Name => new {{name}}().Name;
            }
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe(id);
        var fixedSolution = await ApplyAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic);

        (await TextAsync(fixedSolution, endpoint)).ShouldContain(expected);
        (await TextAsync(fixedSolution, reference)).ShouldContain("new ListEndpoint().Name");
        (await TextAsync(fixedSolution, endpoint)).ShouldContain("""public string Name => "List";""");
        (await HttpWorkspace.AnalyzeAsync(fixedSolution.GetProject(endpoint.Project.Id)!)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "A type rename is withheld when the type name contributes to route metadata")]
    [InlineData("nameof(List)")]
    [InlineData("\"/\" + typeof(List).Name.ToLowerInvariant()")]
    [InlineData("\"/\" + GetType().Name.ToLowerInvariant()")]
    public async Task TypeNamePreservesContract(string route)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("List", SimpleMap, metadata: $"public string Route => {route};");
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).Single(item => item.Id == "PANHTTP006");

        (await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "A namespace-only mismatch preserves qualified and imported references")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NamespaceFix(bool namespaceStillUsed)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.Add("Features/Widgets/Read/List/ListEndpoint.cs", $$"""
            using Sample.Presentation.Features.Widgets;
            namespace Sample.Presentation.Legacy;
            internal sealed class ListEndpoint : IEndpoint<WidgetsEndpoints>
            {
                public string Name => "List";
                public string Route => "/";
                public string Summary => "List widgets";
                {{SimpleMap}}
            }
            """);
        if (namespaceStillUsed)
        {
            workspace.Add("LegacyMarker.cs", """
                namespace Sample.Presentation.Legacy;
                internal sealed class LegacyMarker;
                """);
        }

        var markerReference = namespaceStillUsed ? "internal static LegacyMarker Other => new();" : string.Empty;
        var consumer = workspace.Add("Uses.cs", $$"""
            using Sample.Presentation.Legacy;
            internal static class Uses
            {
                internal static string Name => new ListEndpoint().Name;
                internal static string Route => new Sample.Presentation.Legacy.ListEndpoint().Route;
                {{markerReference}}
            }
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("PANHTTP005");

        var solution = await ApplyAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic);

        (await TextAsync(solution, endpoint)).ShouldContain("namespace Sample.Presentation.Features.Widgets.Read.List;");
        var consumerText = await TextAsync(solution, consumer);
        consumerText.Contains("using Sample.Presentation.Legacy;", StringComparison.Ordinal).ShouldBe(namespaceStillUsed);
        consumerText.ShouldNotContain("new Sample.Presentation.Legacy.ListEndpoint()");
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(endpoint.Project.Id)!)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "Only unreferenced private metadata setters can be removed")]
    public async Task GetOnlyFix()
    {
        using var workspace = new HttpWorkspace();
        var group = workspace.AddGroup(metadata: """public string Name { get; private set; } = "Widgets";""");
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        var solution = await ApplyAsync(group, diagnostic);

        (await TextAsync(solution, group)).ShouldContain("""public string Name { get; } = "Widgets";""");
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(group.Project.Id)!)).ShouldBeEmpty();

        using var writable = new HttpWorkspace();
        var writableGroup = writable.AddGroup(metadata: """public string Name { get; set; } = "Widgets";""");
        var violation = (await HttpWorkspace.AnalyzeAsync(writable.Project)).ShouldHaveSingleItem();
        (await HttpWorkspace.ActionsAsync(writableGroup, violation)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "The get-only fix preserves explicit assignments to group metadata")]
    public async Task GetOnlyFixPreservesWrites()
    {
        using var workspace = new HttpWorkspace();
        var group = workspace.AddGroup(metadata: """
            public string Name { get; private init; } = "Widgets";
            public WidgetsEndpoints() => Name = "Widgets";
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP004");
        (await HttpWorkspace.ActionsAsync(group, diagnostic)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "Renaming a group preserves its metadata and updates its registrations")]
    public async Task RenameGroupKeepsReferences()
    {
        using var workspace = new HttpWorkspace();
        var group = workspace.Add("Features/Widgets/WidgetGroup.cs", """
            namespace Sample.Presentation.Features.Widgets;
            internal sealed class WidgetGroup : IEndpointGroup
            {
                public string Route => "/widgets";
                public string Name => "Widgets";
                public ApiVersion ApiVersion => new(1, 0);
                public void Map(IEndpointRouteBuilder endpoints) =>
                    EndpointMapper.MapGroupEndpoints<WidgetGroup>(endpoints).RequireAuthorization();
            }
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP002");
        var solution = await ApplyAsync(group, diagnostic);

        (await TextAsync(solution, group)).ShouldContain("MapGroupEndpoints<WidgetsEndpoints>");
        (await TextAsync(solution, group)).ShouldContain("Name => \"Widgets\";");
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(group.Project.Id)!)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "A misplaced endpoint needs a file move before its namespace can be fixed")]
    public async Task FolderFixRequiresMatchingPhysicalLocation()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("ListEndpoint", SimpleMap, side: "Common");
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP005");
        (await HttpWorkspace.ActionsAsync(endpoint, diagnostic)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "CreatedAtRoute uses a typed name only for a unique destination that can be constructed safely")]
    [InlineData(false, "")]
    [InlineData(true, "")]
    [InlineData(false, "static ListEndpoint() => throw new InvalidOperationException();")]
    [InlineData(false, "private State Value { get; } = 1; private sealed class State { public static implicit operator State(int value) => throw new InvalidOperationException(); }")]
    public async Task TypedRouteFix(bool duplicate, string initializer)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", SimpleMap + "\n" + initializer);
        if (duplicate)
        {
            workspace.AddEndpoint("ListEndpoint", SimpleMap, scenario: "Second");
        }

        var creator = workspace.AddEndpoint("CreateEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapPost(builder.Route, Handle);
            private static IResult Handle() => TypedResults.CreatedAtRoute(routeName: "List");
            """, scenario: "Create", side: "Write");
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();
        var actions = await HttpWorkspace.ActionsAsync(creator, diagnostic);

        diagnostic.Id.ShouldBe("PANHTTP012");
        if (duplicate || initializer.Length != 0)
        {
            actions.ShouldBeEmpty();
            return;
        }

        var solution = await HttpWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
        (await TextAsync(solution, creator)).ShouldContain("Endpoint().Name");
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(creator.Project.Id)!)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "The route fix preserves the effective registration name")]
    [InlineData(".WithName(\"List\")", true)]
    [InlineData(".WithName(\"Other\")", false)]
    [InlineData(".WithName(\"List\").WithName(\"List\")", false)]
    [InlineData(".WithName(Environment.GetEnvironmentVariable(\"ROUTE\")!)", false)]
    public async Task TypedRouteWithExplicitName(string conventions, bool canFix)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", SimpleMap.Replace("Handler);", $"Handler){conventions};", StringComparison.Ordinal));
        var creator = workspace.AddEndpoint("CreateEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapPost(builder.Route, Handle);
            private static IResult Handle() => TypedResults.CreatedAtRoute(0, "List");
            """, scenario: "Create", side: "Write");
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP012");
        var actions = await HttpWorkspace.ActionsAsync(creator, diagnostic);

        if (canFix)
        {
            var solution = await HttpWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
            var updated = await TextAsync(solution, creator);
            updated.ShouldContain("routeName: new ");
            updated.ShouldContain("ListEndpoint().Name");
            (await HttpWorkspace.AnalyzeAsync(solution.GetProject(creator.Project.Id)!)).ShouldBeEmpty();
        }
        else
        {
            actions.ShouldBeEmpty();
        }
    }

    [Theory(DisplayName = "The route fix is withheld when destination construction or naming cannot be proven safe")]
    [InlineData("public ListEndpoint() { }", ".WithName(\"List\")")]
    [InlineData("private readonly string name = Environment.MachineName;", "")]
    [InlineData("", ".WithName(\"Create\")")]
    public async Task UnknownOrEffectfulRouteDestination(string member, string conventions)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint",
            member + "\n" + SimpleMap.Replace("Handler);", $"Handler){conventions};", StringComparison.Ordinal));
        var routeName = conventions.Contains("Create", StringComparison.Ordinal) ? "Create" : "List";
        var creator = workspace.AddEndpoint("CreateEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) { }
            private static IResult Handle() => TypedResults.CreatedAtRoute(routeName: "{{routeName}}");
            """, scenario: "Create", side: "Write");
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP012");
        (await HttpWorkspace.ActionsAsync(creator, diagnostic)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Visibility and inheritance prevent unsafe sealing")]
    [InlineData("public", false)]
    [InlineData("internal", true)]
    public async Task SealRequiresSafeAccessibility(string accessibility, bool addDerivedType)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(accessibility: accessibility);
        var endpoint = workspace.AddEndpoint("ListEndpoint", SimpleMap, modifiers: accessibility);
        if (addDerivedType)
        {
            workspace.Add("Derived.cs", """
                using Sample.Presentation.Features.Widgets.Read.List;
                internal abstract class Derived : ListEndpoint;
                """);
        }

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP007");
        (await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "The mediator fix reuses a proven mapper and preserves mediator argument binding")]
    [InlineData("var query = ListMapper.ToQuery(name: name);", "query", true)]
    [InlineData("", "new ListQuery(name)", true)]
    [InlineData("var query = ListMapper.ToQuery(name: name); _ = query;", "query", false)]
    [InlineData("var query = ListMapper.ToQuery(name: name); query = new ListQuery(name);", "query", false)]
    [InlineData("", "new ListQuery(name) { Name = name }", false)]
    public async Task MediatorFix(string before, string argument, bool canFix)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static async Task<IResult> Handle(string name, IMediator bus, CancellationToken cancellationToken)
            {
                {{before}}
                await bus.QueryAsync(query: {{argument}}, cancellationToken: cancellationToken);
                return TypedResults.NoContent();
            }
            """);
        workspace.Add("Features/Widgets/Read/List/ListMapper.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ListQuery(string Name) : IQuery<Result>;
            internal static class ListMapper
            {
                internal static ListQuery ToQuery(string name) => new(name);
            }
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP013");
        var actions = await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic);
        if (!canFix)
        {
            actions.ShouldBeEmpty();
            return;
        }

        var solution = await HttpWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
        (await TextAsync(solution, endpoint)).ShouldContain("query: ListMapper.ToQuery(name: name)");
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(endpoint.Project.Id)!)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "The mapper fix preserves evaluation order for a mutable mediator receiver")]
    [InlineData("", "ListMapper.ToQuery(ref bus)")]
    [InlineData("Action replace = () => bus = null!;", "ListMapper.ToQuery(replace)")]
    [InlineData("ref var alias = ref bus;", "ListMapper.ToQuery(ref alias)")]
    public async Task MapperFixPreservesMediatorReceiver(string before, string mapper)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static async Task<IResult> Handle(IMediator bus, CancellationToken cancellationToken)
            {
                {{before}}
                var query = {{mapper}};
                await bus.QueryAsync(query, cancellationToken);
                return TypedResults.NoContent();
            }
            """);
        workspace.Add("Features/Widgets/Read/List/ListMapper.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ListQuery : IQuery<Result>;
            internal static class ListMapper
            {
                internal static ListQuery ToQuery(ref IMediator bus) { bus = null!; return new(); }
                internal static ListQuery ToQuery(Action replace) { replace(); return new(); }
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP013");
        (await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Direct mapper calls preserve the original arithmetic overflow context")]
    [InlineData("checked", false)]
    [InlineData("unchecked", false)]
    [InlineData("checked", true)]
    [InlineData("unchecked", true)]
    public async Task MediatorFixPreservesCheckedContext(string keyword, bool local)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var before = local ? $"var query = {keyword}(ListMapper.ToQuery(page: page + 1));" : "";
        var input = local ? "query" : $"{keyword}(new ListQuery(page + 1))";
        var endpoint = workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static async Task<IResult> Handle(int page, IMediator bus, CancellationToken cancellationToken)
            {
                {{before}}
                await bus.QueryAsync(query: {{input}}, cancellationToken: cancellationToken);
                return TypedResults.NoContent();
            }
            """);
        workspace.Add("Features/Widgets/Read/List/ListMapper.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ListQuery(int Page) : IQuery<Result>;
            internal static class ListMapper
            {
                internal static ListQuery ToQuery(int page) => new(page);
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();
        var solution = await ApplyAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic);

        diagnostic.Id.ShouldBe("PANHTTP013");
        (await TextAsync(solution, endpoint)).ShouldContain($"query: {keyword}(ListMapper.ToQuery(page: page + 1))");
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(endpoint.Project.Id)!)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "The mapper fix preserves disposal of message locals")]
    [InlineData("using")]
    [InlineData("await using")]
    public async Task MapperFixPreservesDisposal(string disposal)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static async Task<IResult> Handle(IMediator bus, CancellationToken cancellationToken)
            {
                {{disposal}} var query = ListMapper.ToQuery();
                await bus.QueryAsync(query: query, cancellationToken: cancellationToken);
                return TypedResults.NoContent();
            }
            """);
        workspace.Add("Features/Widgets/Read/List/ListMapper.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed class ListQuery : IQuery<Result>, IDisposable, IAsyncDisposable
            {
                public void Dispose() { }
                public ValueTask DisposeAsync() => ValueTask.CompletedTask;
            }
            internal static class ListMapper
            {
                internal static ListQuery ToQuery() => new();
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP013");
        (await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "A mapper that disposes its result cannot replace a message constructor")]
    public async Task MapperFixRejectsDisposingMapper()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static async Task<IResult> Handle(string name, IMediator bus, CancellationToken cancellationToken)
            {
                await bus.QueryAsync(query: new ListQuery(name), cancellationToken: cancellationToken);
                return TypedResults.NoContent();
            }
            """);
        workspace.Add("Features/Widgets/Read/List/ListMapper.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ListQuery(string Name) : IQuery<Result>, IDisposable
            {
                public void Dispose() { }
            }
            internal static class ListMapper
            {
                internal static ListQuery ToQuery(string name)
                {
                    using var query = new ListQuery(name);
                    return query;
                }
            }
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP013");
        (await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "The mapper fix does not introduce initialization or synchronization side effects")]
    [InlineData("static ListMapper() => throw new InvalidOperationException();")]
    [InlineData("private static readonly string State = Environment.MachineName;")]
    [InlineData("[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)]")]
    public async Task MapperFixPreservesTypeInitialization(string declaration)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static async Task<IResult> Handle(string name, IMediator bus, CancellationToken cancellationToken)
            {
                await bus.QueryAsync(query: new ListQuery(name), cancellationToken: cancellationToken);
                return TypedResults.NoContent();
            }
            """);
        workspace.Add("Features/Widgets/Read/List/ListMapper.cs", $$"""
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ListQuery(string Name) : IQuery<Result>;
            internal static class ListMapper
            {
                {{declaration}}
                internal static ListQuery ToQuery(string name) => new(name);
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP013");
        (await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "The mapper fix preserves conversions through differently typed message locals")]
    public async Task MapperFixRejectsConvertedLocal()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static async Task<IResult> Handle(string name, IMediator bus, CancellationToken cancellationToken)
            {
                await bus.QueryAsync(query: new ListQuery(name), cancellationToken: cancellationToken);
                return TypedResults.NoContent();
            }
            """);
        workspace.Add("Features/Widgets/Read/List/ListMapper.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ListQuery(string Name) : IQuery<Result>;
            internal sealed record WrappedQuery(string Name)
            {
                public static implicit operator WrappedQuery(ListQuery query) => new(query.Name);
                public static implicit operator ListQuery(WrappedQuery query) => new(query.Name.ToUpperInvariant());
            }
            internal static class ListMapper
            {
                internal static ListQuery ToQuery(string name)
                {
                    WrappedQuery query = new ListQuery(name);
                    return query;
                }
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP013");
        (await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "The mediator fix recognizes equivalent property mapping in an existing mapper")]
    public async Task EquivalentRequestProperties()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static async Task<IResult> Handle([AsParameters] ListRequest request, IMediator bus, CancellationToken cancellationToken)
            {
                await bus.QueryAsync(query: new ListQuery(request.Name, request.Page), cancellationToken: cancellationToken);
                return TypedResults.NoContent();
            }
            """);
        workspace.Add("Features/Widgets/Read/List/ListMapper.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ListRequest(string Name, int Page);
            internal sealed record ListQuery(string Name, int Page) : IQuery<Result>;
            internal static class ListMapper
            {
                internal static ListQuery ToQuery(ListRequest request)
                {
                    var target = new ListQuery(request.Name, request.Page);
                    return target;
                }
            }
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        var solution = await ApplyAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic);

        (await TextAsync(solution, endpoint)).ShouldContain("query: ListMapper.ToQuery(request: request)");
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(endpoint.Project.Id)!)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Fix All removes only duplicate authorization and converges")]
    [InlineData(FixAllScope.Document)]
    [InlineData(FixAllScope.Project)]
    [InlineData(FixAllScope.Solution)]
    public async Task RedundantAuthorizationFixAll(FixAllScope scope)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, Handle).RequireAuthorization().RequireAuthorization();
                var existing = builder.MapPost(builder.Route, Handle);
                existing.RequireAuthorization();
                existing.AllowAnonymous();
            }
            private static NoContent Handle() => TypedResults.NoContent();
            """, modifiers: "internal");
        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);
        var authorization = diagnostics.Where(diagnostic => diagnostic.Id == "PANHTTP016").ToArray();
        authorization.Length.ShouldBe(3);
        var sealing = diagnostics.Where(diagnostic => diagnostic.Id == "PANHTTP007").ShouldHaveSingleItem();

        var single = (await HttpWorkspace.ActionsAsync(endpoint, authorization[0])).ShouldHaveSingleItem();
        var other = (await HttpWorkspace.ActionsAsync(endpoint, sealing)).ShouldHaveSingleItem();
        string[] ids = ["PANHTTP007", "PANHTTP016"];
        var action = await HttpWorkspace.FixAllAsync(endpoint, ids, single.EquivalenceKey!, scope);
        var unkeyed = await HttpWorkspace.FixAllAsync(endpoint, ["PANHTTP016"], null, scope);
        var scoped = await HttpWorkspace.FixAllAsync(endpoint, ["PANHTTP016"], other.EquivalenceKey, scope);
        var solution = await HttpWorkspace.ApplyAsync(action!);

        (await HttpWorkspace.FixAllAsync(endpoint, ids, null, scope)).ShouldBeNull();
        single.EquivalenceKey.ShouldNotBe(other.EquivalenceKey);
        var text = await TextAsync(solution, endpoint);
        (await TextAsync(await HttpWorkspace.ApplyAsync(unkeyed.ShouldNotBeNull()), endpoint)).ShouldBe(text);
        (await TextAsync(await HttpWorkspace.ApplyAsync(scoped.ShouldNotBeNull()), endpoint)).ShouldBe(text);
        text.ShouldNotContain("RequireAuthorization");
        text.ShouldContain("existing.AllowAnonymous();");
        var fixedEndpoint = solution.GetDocument(endpoint.Id)!;
        (await HttpWorkspace.AnalyzeAsync(fixedEndpoint.Project)).ShouldHaveSingleItem().Id.ShouldBe("PANHTTP007");
        (await HttpWorkspace.FixAllAsync(fixedEndpoint, ids, single.EquivalenceKey!, scope)).ShouldBeNull();
    }

    private static async Task<Solution> ApplyAsync(Document document, Diagnostic diagnostic)
    {
        var action = (await HttpWorkspace.ActionsAsync(document, diagnostic)).ShouldHaveSingleItem();
        return await HttpWorkspace.ApplyAsync(action);
    }

    private static async Task<string> TextAsync(Solution solution, Document document)
    {
        return (await solution.GetDocument(document.Id)!.GetTextAsync(HttpWorkspace.Token)).ToString();
    }
}
