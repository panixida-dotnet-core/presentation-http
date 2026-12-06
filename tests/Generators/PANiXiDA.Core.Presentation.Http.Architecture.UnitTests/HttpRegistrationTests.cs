namespace PANiXiDA.Core.Presentation.Http.Architecture.UnitTests;

public sealed class HttpRegistrationTests
{
    [Fact(DisplayName = "Each route requires its own authorization or inherits the actual group decision")]
    public async Task AuthorizationIsScopedToBuilderAndRegistration()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("""
            var group = endpoints.MapGroup("/widgets");
            endpoints.MapGroup("/unrelated").RequireAuthorization();
            EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(group, endpoints.ServiceProvider);
            """);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                var anonymous = builder.ApplyMetadata(builder.MapGet(builder.Route, Get));
                anonymous.AllowAnonymous();
                anonymous.AllowAnonymous();
                EndpointRouteBuilderExtensions.MapPost(handler: Get, endpoints: builder, pattern: builder.Route);
            }
            private static NoContent Get() => TypedResults.NoContent();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PANHTTP015", "PANHTTP016"]);
    }

    [Fact(DisplayName = "Group metadata is associated with the custom route group passed to EndpointMapper")]
    public async Task CustomGroupOverload()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("""
            var group = endpoints.MapGroup("/widgets");
            EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(group, endpoints.ServiceProvider);
            group.RequireAuthorization("Members");
            """);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, Get).RequireAuthorization("Members");
                builder.MapPost(builder.Route, Get).AllowAnonymous();
                builder.MapPatch(builder.Route, Get).RequireAuthorization("Admin");
            }
            private static NoContent Get() => TypedResults.NoContent();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.ShouldHaveSingleItem().Id.ShouldBe("PANHTTP016");
    }

    [Theory(DisplayName = "Endpoint registration inherits authorization from its parent route groups")]
    [InlineData("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(parent);")]
    [InlineData("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(parent.MapGroup(\"/widgets\"), endpoints.ServiceProvider);")]
    public async Task NestedGroupAuthorization(string registration)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup($$"""
            var root = endpoints.MapGroup("/api").RequireAuthorization();
            var parent = root.MapGroup("/version");
            {{registration}}
            """);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, TypedResults.NoContent);
                builder.MapPost(builder.Route, TypedResults.NoContent).RequireAuthorization();
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP016");
    }

    [Theory(DisplayName = "Registrations mapped through the builder group retain authorization and pagination checks")]
    [InlineData("", "PANHTTP015")]
    [InlineData("group.RequireAuthorization();", "PANHTTP016")]
    public async Task RegistrationThroughBuilderGroup(string authorization, string expected)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var group = builder.Group;
                {{authorization}}
                builder.ApplyMetadata(group.MapGet(builder.Route, Handle)).Produces<PaginationResult<ItemResponse>>();
                builder.ApplyMetadata(builder.Group.MapPost(builder.Route, Handle)).RequireAuthorization();
            }
            private static IResult Handle([AsParameters] PaginationParameters parameters) => TypedResults.Ok(Page());
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe([expected, "PANHTTP017"]);
    }

    [Theory(DisplayName = "Registrations through nested endpoint subgroups retain the originating builder")]
    [InlineData("", false, true)]
    [InlineData("parent.RequireAuthorization();", false, false)]
    [InlineData("parent.RequireAuthorization();", true, false)]
    [InlineData("if (Environment.TickCount > 0) { parent.RequireAuthorization(); }", true, true)]
    public async Task NestedEndpointRegistration(string authorization, bool nestedBlock, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        const string mapping = "leaf.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();";
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var parent = builder.MapGroup("/nested");
                var leaf = parent.MapGroup("/leaf");
                builder.MapGroup("/unrelated").RequireAuthorization();
                {{authorization}}
                {{(nestedBlock ? "{ " + mapping + " }" : mapping)}}
            }
            private static IResult Handle([AsParameters] PaginationParameters parameters) => TypedResults.Ok(Page());
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? ["PANHTTP015"] : []);
    }

    [Fact(DisplayName = "A conditional authorization declaration cannot cover an earlier route")]
    public async Task ConditionalAuthorization()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                var handler = Handle;
                var get = builder.MapGet(builder.Route, handler);
                if (Environment.TickCount > 0)
                {
                    get.AllowAnonymous();
                }

                var post = builder.MapPost(builder.Route, handler);
                if (Environment.TickCount > 0)
                {
                    return;
                }

                post.AllowAnonymous();

                var put = builder.MapPut(builder.Route, handler);
                _ = Environment.TickCount > 0 ? put.AllowAnonymous() : put;

                var patch = builder.MapPatch(builder.Route, handler);
                _ = Environment.TickCount switch
                {
                    0 when patch.AllowAnonymous() is not null => true,
                    _ => false
                };
            }
            private static NoContent Handle() => TypedResults.NoContent();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Length.ShouldBe(4);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Id == "PANHTTP015");
    }

    [Theory(DisplayName = "Fallback RequestDelegate registrations require authorization intent")]
    [InlineData("builder.MapFallback((HttpContext context) => Task.CompletedTask);", true)]
    [InlineData("builder.MapFallback(builder.Route, (HttpContext context) => Task.CompletedTask);", true)]
    [InlineData("builder.MapFallback((HttpContext context) => Task.CompletedTask).AllowAnonymous();", false)]
    public async Task FallbackAuthorization(string registration, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) { {{registration}} }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? ["PANHTTP015"] : []);
    }

    [Theory(DisplayName = "Authorization and pagination metadata stay attached after adding an endpoint filter")]
    [InlineData(".AddEndpointFilter<PassThroughFilter>()")]
    [InlineData(".AddEndpointFilter((context, next) => next(context))")]
    [InlineData(".AddEndpointFilterFactory((_, next) => next)")]
    public async Task FilteredRouteConventions(string filter)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle)
                {{filter}}.RequireAuthorization().Produces<PaginationResult<ItemResponse>>();
            private static IResult Handle([AsParameters] PaginationParameters parameters) => TypedResults.Ok(Page());
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            private sealed class PassThroughFilter : IEndpointFilter
            {
                public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next) => next(context);
            }
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Authorization intent is declared on the route registration or its group")]
    [InlineData("Authorize")]
    [InlineData("AllowAnonymous")]
    public async Task HandlerAttributesDoNotDeclareRegistrationIntent(string attribute)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            [Microsoft.AspNetCore.Authorization.{{attribute}}]
            private static NoContent Handle() => TypedResults.NoContent();
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP015");
    }

    [Fact(DisplayName = "An inferred service and a FromServices parameter are excluded from request contracts")]
    public async Task ServiceParameters()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add("Services.cs", """
            using Microsoft.Extensions.DependencyInjection;
            namespace Sample.Presentation;
            internal sealed class ImplicitService;
            internal sealed class ExplicitService;
            internal static class Modules
            {
                internal static void Add(IServiceCollection services) => services.AddScoped<ImplicitService>();
            }
            """);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static NoContent Handle(ImplicitService one,
                [Microsoft.AspNetCore.Mvc.FromServices] ExplicitService two) => TypedResults.NoContent();
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "Open-generic service registrations cover closed handler parameters")]
    public async Task OpenGenericServiceRegistration()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add("Services.cs", """
            using Microsoft.Extensions.DependencyInjection;
            namespace Sample.Presentation;
            internal sealed class OpenRepository<T>;
            internal sealed class ClosedRepository<T>;
            internal sealed class Item;
            internal static class Modules
            {
                internal static void Add(IServiceCollection services)
                {
                    services.AddScoped(typeof(OpenRepository<>));
                    services.AddScoped<ClosedRepository<string>>();
                }
            }
            """);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, Handle);
                builder.MapPost(builder.Route, HandleRequest);
            }
            private static NoContent Handle(OpenRepository<Item> service) => TypedResults.NoContent();
            private static NoContent HandleRequest(ClosedRepository<int> input) => TypedResults.NoContent();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PANHTTP009", "PANHTTP011"]);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.GetMessage().Contains("ClosedRepository"));
    }

    [Fact(DisplayName = "A non-null service key does not suppress diagnostics for implicitly bound requests")]
    public async Task KeyedServiceBinding()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add("Services.cs", """
            using Microsoft.Extensions.DependencyInjection;
            namespace Sample.Presentation;
            internal sealed class KeyedWidget;
            internal sealed class DefaultWidget;
            internal static class Modules
            {
                internal static void Add(IServiceCollection services)
                {
                    services.AddKeyedScoped<KeyedWidget>("special");
                    services.AddKeyedScoped<DefaultWidget>(null);
                }
            }
            """);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, HandleServices);
                builder.MapPost(builder.Route, HandleRequest);
            }
            private static NoContent HandleServices(
                [Microsoft.Extensions.DependencyInjection.FromKeyedServices("special")] KeyedWidget service,
                DefaultWidget defaultService) => TypedResults.NoContent();
            private static NoContent HandleRequest(KeyedWidget body) => TypedResults.NoContent();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PANHTTP009", "PANHTTP011"]);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.GetMessage().Contains("KeyedWidget"));
    }

    [Theory(DisplayName = "The handler can take a service collection or explicitly bind a collection from the body")]
    [InlineData("")]
    [InlineData("services.AddScoped<WidgetService>();")]
    public async Task ServiceCollectionParameter(string registration)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add("Services.cs", $$"""
            using Microsoft.Extensions.DependencyInjection;
            namespace Sample.Presentation;
            internal sealed class WidgetService;
            internal sealed class BodyService;
            internal static class Modules
            {
                internal static void Add(IServiceCollection services)
                {
                    services.AddScoped<BodyService>();
                    {{registration}}
                }
            }
            """);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, Handle);
            }
            private static NoContent Handle(System.Collections.Generic.IEnumerable<WidgetService> services) => TypedResults.NoContent();
            """);
        workspace.AddEndpoint("SaveEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapPost(builder.Route, HandleBody);
            }
            private static NoContent HandleBody(
                [Microsoft.AspNetCore.Mvc.FromBody] System.Collections.Generic.IEnumerable<BodyService> body) => TypedResults.NoContent();
            """, scenario: "Save", side: "Write");

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PANHTTP009", "PANHTTP011"]);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.GetMessage().Contains("BodyService"));
    }

    [Theory(DisplayName = "Referenced generic services use DI unless explicitly bound to the request")]
    [InlineData("System.Collections.Generic.IComparer", true, "", false)]
    [InlineData("System.Collections.Generic.IComparer", true, "[Microsoft.AspNetCore.Mvc.FromBody]", true)]
    [InlineData("Microsoft.Extensions.Logging.ILogger", false, "", false)]
    [InlineData("Microsoft.Extensions.Logging.ILogger", false, "[Microsoft.AspNetCore.Mvc.FromBody]", true)]
    public async Task ExternalGenericService(string service, bool register, string binding, bool request)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var serviceType = service + "<WidgetContract>";
        var registration = register ? $"services.AddScoped<{serviceType}>();" : "";
        workspace.Add("Services.cs", $$"""
            using Microsoft.Extensions.DependencyInjection;
            namespace Sample.Presentation;
            internal sealed class WidgetContract;
            internal static class Modules
            {
                internal static void Add(IServiceCollection services) { {{registration}} }
            }
            """);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapPost(builder.Route, Handle);
            private static NoContent Handle({{binding}} {{serviceType}} value) => TypedResults.NoContent();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(request ? ["PANHTTP009", "PANHTTP011"] : []);
    }

    [Fact(DisplayName = "Explicit body binding takes precedence over an inferred service")]
    public async Task ExplicitRequestBindingBeforeServices()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add("Services.cs", """
            using Microsoft.Extensions.DependencyInjection;
            namespace Sample.Presentation;
            internal sealed record Input(string Name);
            internal static class Modules
            {
                internal static void Add(IServiceCollection services) => services.AddScoped<Input>();
            }
            """);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapPost(builder.Route, Handle);
            private static NoContent Handle([Microsoft.AspNetCore.Mvc.FromBody] Input input) => TypedResults.NoContent();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PANHTTP009", "PANHTTP011"]);
    }

    [Fact(DisplayName = "An inline handler produces one diagnostic per violating invocation")]
    public async Task InlineHandlerDiagnostics()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) =>
                builder.MapGet(builder.Route, async (IMediator bus, CancellationToken cancellationToken) =>
                {
                    await bus.QueryAsync(new ListQuery(), cancellationToken);
                    return TypedResults.CreatedAtRoute(routeName: "List");
                });
            """);
        workspace.Add("ListQuery.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ListQuery : IQuery<Result>;
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PANHTTP012", "PANHTTP013"]);
    }

    [Fact(DisplayName = "An inherited page property counts toward the single public page property")]
    public async Task InheritedPageProperty()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, Valid).Produces<InheritedResponse>();
                builder.MapPost(builder.Route, Invalid).Produces<TwoPagesResponse>();
                builder.MapPatch(builder.Route, Hidden).Produces<HidesPageResponse>();
            }
            private static IResult Valid([AsParameters] PaginationParameters paging) => TypedResults.Ok(new InheritedResponse());
            private static IResult Invalid([AsParameters] PaginationParameters paging) => TypedResults.Ok(new TwoPagesResponse());
            private static IResult Hidden([AsParameters] PaginationParameters paging) => TypedResults.Ok(new HidesPageResponse());
            """);
        workspace.Add("Features/Widgets/Read/List/Contracts.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal record BaseResponse
            {
                public PaginationResult<string> Page { get; } = null!;
            }
            internal sealed record InheritedResponse : BaseResponse;
            internal sealed record TwoPagesResponse : BaseResponse
            {
                public PaginationResult<string> AnotherPage { get; } = null!;
            }
            internal sealed record HidesPageResponse : BaseResponse
            {
                public new PaginationResult<string> Page { get; } = null!;
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP017");
        diagnostic.GetMessage().ShouldContain("Invalid");
    }

    [Fact(DisplayName = "Struct groups and endpoints follow the same registration and layout rules")]
    public async Task StructEndpointsAndGroups()
    {
        using var workspace = new HttpWorkspace();
        workspace.Add("Features/Widgets/WidgetsEndpoints.cs", """
            namespace Sample.Presentation.Features.Widgets;
            internal readonly struct WidgetsEndpoints : IEndpointGroup
            {
                public string Route => "widgets";
                public string Name => "Widgets";
                public ApiVersion ApiVersion => new(1, 0);
                public void Map(IEndpointRouteBuilder endpoints) => EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);
            }
            """);
        workspace.Add("Features/Widgets/Read/List/ListEndpoint.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal readonly struct ListEndpoint : IEndpoint<WidgetsEndpoints>
            {
                public string Route => "/";
                public string Name => "List";
                public string Summary => "List widgets";
                public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, TypedResults.NoContent);
            }
            """);
        workspace.AddEndpoint("CreateEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapPost(builder.Route, Handle).AllowAnonymous();
            private static IResult Handle() => TypedResults.CreatedAtRoute(routeName: new Sample.Presentation.Features.Widgets.Read.List.ListEndpoint().Name);
            """, scenario: "Create", side: "Write");

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem().Id.ShouldBe("PANHTTP015");
    }

    [Theory(DisplayName = "IResult handlers enforce response conventions on their returned payloads")]
    [InlineData("TypedResults.Ok(new Payload())")]
    [InlineData("Results.Ok(new Payload())")]
    [InlineData("Read().ToHttpResult(onSuccess: _ => TypedResults.CreatedAtRoute(routeName: new ListEndpoint().Name, value: new Payload()))")]
    [InlineData("Read().ToHttpResult(onSuccess: CreateResult)")]
    public async Task ResponsePayloadFromMappedHandler(string result)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add("Payload.cs", """
            namespace Sample.Presentation;
            internal sealed record Payload;
            """);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static IResult Handle() => {{result}};
            private static Result<int> Read() => throw new NotImplementedException();
            private static IResult CreateResult(int value) => TypedResults.Ok(new Payload());
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PANHTTP010", "PANHTTP011"]);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.GetMessage().Contains("Payload"));
    }

    [Fact(DisplayName = "Pagination follows the mapped handler and matches returned 200 response types")]
    public async Task PaginationChecksEachRegistration()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, Valid).Produces<WrappedResponse>();
                builder.MapPost(builder.Route, Valid).Produces<PaginationResult<ItemResponse>>();
                builder.MapPatch(builder.Route, UnrelatedOk).Produces<WrappedResponse>();
                builder.MapPut(builder.Route, InvalidWrapper).Produces<InvalidResponse>();
                builder.MapDelete(builder.Route, () => TypedResults.Ok(Page())).Produces<WrappedResponse>();
            }

            private static IResult Valid(PaginationParameters parameters) =>
                TypedResults.Ok(new WrappedResponse(Page(), 7));

            private static IResult UnrelatedOk(PaginationParameters parameters)
            {
                _ = TypedResults.Ok(new WrappedResponse(Page(), 7));
                return TypedResults.Ok(0);
            }

            private static IResult InvalidWrapper(PaginationParameters parameters) =>
                TypedResults.Ok(new InvalidResponse(Page(), Page()));

            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/Contracts.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            internal sealed record WrappedResponse(PaginationResult<ItemResponse> Page, int Count);
            internal sealed record InvalidResponse(PaginationResult<ItemResponse> First, PaginationResult<ItemResponse> Second);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Length.ShouldBe(4);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Id == "PANHTTP017");
    }

    [Theory(DisplayName = "Pagination resolves unchanged callback aliases and checks reassigned ones conservatively")]
    [InlineData("", false)]
    [InlineData("map = _ => TypedResults.Ok(0);", true)]
    public async Task LocalSuccessCallback(string reassignment, bool hasDiagnostic)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();

            private static IResult Handle([AsParameters] PaginationParameters parameters)
            {
                Func<PaginationResult<ItemResponse>, IResult> map = page => TypedResults.Ok(page);
                {{reassignment}}
                var success = map;
                return ReadPage().ToHttpResult(onSuccess: success);
            }

            private static Result<PaginationResult<ItemResponse>> ReadPage() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        if (hasDiagnostic)
        {
            diagnostics.ShouldHaveSingleItem().Id.ShouldBe("PANHTTP017");
        }
        else
        {
            diagnostics.ShouldBeEmpty();
        }
    }

    [Fact(DisplayName = "Generic success callbacks use the payload types bound at the call site")]
    public async Task ConstructedGenericSuccessCallback()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();
                builder.MapPost(builder.Route, Wrap).Produces<WrappedResponse<ItemResponse>>();
            }

            private static IResult Handle([AsParameters] PaginationParameters parameters) =>
                ReadPage().ToHttpResult(onSuccess: PassThrough);

            private static IResult Wrap([AsParameters] PaginationParameters parameters) =>
                ReadPage().ToHttpResult(onSuccess: PageMapper<ItemResponse>.Wrap);

            private static IResult PassThrough<T>(T value) => TypedResults.Ok(value);

            private static Result<PaginationResult<ItemResponse>> ReadPage() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/Contracts.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            internal sealed record WrappedResponse<T>(PaginationResult<T> Page);
            internal static class PageMapper<T>
            {
                internal static IResult Wrap(PaginationResult<T> page) => TypedResults.Ok(new WrappedResponse<T>(page));
            }
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Pagination pairs the declared page with results through local and conditional returns")]
    [InlineData("TypedResults.Ok(Page())", "(IResult)TypedResults.NotFound()")]
    [InlineData("(IResult)TypedResults.Ok(Page())", "TypedResults.NotFound()")]
    public async Task PaginationThroughReturnExpressions(string onSuccess, string onError)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, Handle).Produces(200, typeof(PaginationResult<ItemResponse>));
                builder.MapPost(builder.Route, HandleEmpty).Produces(201, typeof(PaginationResult<ItemResponse>));
            }

            private static async Task<IResult> Handle([AsParameters] PaginationParameters parameters, bool usePage)
            {
                var result = usePage ? {{onSuccess}} : {{onError}};
                return await Task.FromResult(result);
            }

            private static IResult HandleEmpty([AsParameters] PaginationParameters parameters, int mode) => mode switch
            {
                0 => TypedResults.Ok(),
                _ => TypedResults.Ok(Page())
            };

            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP017");
        diagnostic.GetMessage().ShouldContain("HandleEmpty");
    }

    [Theory(DisplayName = "Pagination follows results through configured framework awaitables")]
    [InlineData("Task")]
    [InlineData("ValueTask")]
    public async Task PaginationThroughConfiguredAwaitable(string task)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();
            private static async Task<IResult> Handle([AsParameters] PaginationParameters parameters)
            {
                var configured = {{task}}.FromResult(TypedResults.Ok(Page())).ConfigureAwait(false);
                return await configured;
            }
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "An untyped HTTP 200 branch violates the typed pagination contract")]
    [InlineData("Results.Ok(\"not a page\")")]
    [InlineData("Results.Ok(Page())")]
    [InlineData("ReadPage().ToHttpResult(onSuccess: Results.Ok)")]
    public async Task PaginationWithUntypedSuccess(string untyped)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();
            private static IResult Handle([AsParameters] PaginationParameters parameters, bool useTyped) =>
                useTyped ? TypedResults.Ok(Page()) : {{untyped}};
            private static Result<PaginationResult<ItemResponse>> ReadPage() => throw new NotImplementedException();
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP017");
    }

    [Theory(DisplayName = "Pagination checks alternate HTTP 200 results and excludes other statuses")]
    [InlineData("TypedResults.Json(\"other\")", true)]
    [InlineData("TypedResults.Json(\"other\", statusCode: 200)", true)]
    [InlineData("Results.Json(\"other\", statusCode: null)", true)]
    [InlineData("Results.Json(\"other\", statusCode: 400)", false)]
    [InlineData("TypedResults.Text(\"other\")", true)]
    [InlineData("TypedResults.StatusCode(200)", true)]
    [InlineData("TypedResults.StatusCode(404)", false)]
    public async Task PaginationChecksAlternateStatus(string alternate, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();
            private static IResult Handle([AsParameters] PaginationParameters parameters, bool usePage) =>
                usePage ? TypedResults.Ok(Page()) : {{alternate}};
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? ["PANHTTP017"] : []);
    }

    [Theory(DisplayName = "Pagination inspects typed result values and both sides of null coalescing")]
    [InlineData("CachedPage ?? TypedResults.Ok(Page())", false)]
    [InlineData("CachedOther() ?? TypedResults.Ok(Page())", true)]
    [InlineData("(IResult?)CachedProperty ?? TypedResults.Ok(Page())", true)]
    [InlineData("(IResult?)CachedField ?? TypedResults.Ok(Page())", true)]
    [InlineData("StoredPage", false)]
    public async Task PaginationThroughCoalescing(string response, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();
            private static Ok<PaginationResult<ItemResponse>>? CachedPage => null;
            private static Ok<string>? CachedProperty => TypedResults.Ok("other");
            private static readonly Ok<string>? CachedField = TypedResults.Ok("other");
            private static Ok<PaginationResult<ItemResponse>> StoredPage => TypedResults.Ok(Page());
            private static IResult? CachedOther() => Environment.TickCount > 0 ? null : TypedResults.Ok("other");
            private static IResult Handle([AsParameters] PaginationParameters parameters) => {{response}};
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? ["PANHTTP017"] : []);
    }

    [Fact(DisplayName = "Pagination follows generic helper results and terminates recursive traversal")]
    public async Task PaginationThroughResultHelpers()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();
            private static Task<IResult> Handle([AsParameters] PaginationParameters parameters) => Read(Page());
            private static Task<IResult> Read<T>(T page) => Task.FromResult<IResult>(Create(page));
            private static IResult Create<T>(T page) => Environment.TickCount > 0 ? TypedResults.Ok(page) : Forward(page);
            private static IResult Forward<T>(T page) => Create(page);
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Pagination reads payload types through framework awaitables")]
    [InlineData("Task<Ok<PaginationResult<ItemResponse>>>", "Task.Run(() => TypedResults.Ok(Page()))")]
    [InlineData("ValueTask<Ok<PaginationResult<ItemResponse>>>", "Cached")]
    [InlineData("ValueTask<Ok<PaginationResult<ItemResponse>>>", "new(Task.FromResult(TypedResults.Ok(Page())))")]
    public async Task PaginationThroughTypedAwaitables(string resultType, string result)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();
            private static {{resultType}} Handle([AsParameters] PaginationParameters parameters) => {{result}};
            private static ValueTask<Ok<PaginationResult<ItemResponse>>> Cached => ValueTask.FromResult(TypedResults.Ok(Page()));
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Pagination resolves typed result unions returned through properties")]
    [InlineData("NotFound", "TypedResults.NotFound()", false)]
    [InlineData("Ok<string>", "TypedResults.Ok(\"other\")", true)]
    public async Task PaginationThroughTypedUnion(string alternative, string result, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();
            private static Results<Ok<PaginationResult<ItemResponse>>, {{alternative}}> Cached =>
                Environment.TickCount > 0 ? TypedResults.Ok(Page()) : {{result}};
            private static Results<Ok<PaginationResult<ItemResponse>>, {{alternative}}> Handle([AsParameters] PaginationParameters parameters) => Cached;
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? ["PANHTTP017"] : []);
    }

    [Theory(DisplayName = "Authorization and response conventions stay with their route in conditional expressions")]
    [InlineData("Environment.TickCount > 0 ? {0} : {1}")]
    [InlineData("Environment.TickCount switch {{ 0 => {0}, _ => {1} }}")]
    public async Task ConditionalRouteConventions(string expression)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        var mapping = string.Format(System.Globalization.CultureInfo.InvariantCulture, expression,
            "builder.MapGet(builder.Route, Handle).RequireAuthorization().Produces<PaginationResult<ItemResponse>>()",
            "builder.MapPost(builder.Route, Handle).AllowAnonymous().Produces<PaginationResult<ItemResponse>>()");
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) { _ = {{mapping}}; }
            private static IResult Handle([AsParameters] PaginationParameters parameters) => TypedResults.Ok(Page());
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Framework conventions keep authorization and response metadata on the same route")]
    [InlineData("MapToApiVersion(new ApiVersion(1, 0))", false)]
    [InlineData("IsApiVersionNeutral()", false)]
    [InlineData("RequireCors(\"Browser\")", false)]
    [InlineData("RequireRateLimiting(\"Browser\")", false)]
    [InlineData("CacheOutput()", false)]
    [InlineData("WithRequestTimeout(TimeSpan.FromSeconds(1))", true)]
    public async Task FluentRouteConventions(string convention, bool producesFirst)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        workspace.Add("DependencyInjection.cs", "global using Microsoft.Extensions.DependencyInjection;");
        const string produces = ".Produces<PaginationResult<ItemResponse>>()";
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle)
                {{(producesFirst ? produces : "")}}.{{convention}}.RequireAuthorization(){{(producesFirst ? "" : produces)}};
            private static IResult Handle([AsParameters] PaginationParameters parameters) => TypedResults.Ok(Page());
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "An endpoint group declaration applies to registrations through the same builder alias")]
    public async Task AuthorizationOnBuilderGroup()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                var alias = builder;
                alias.Group.AllowAnonymous();
                alias.MapGet(alias.Route, TypedResults.NoContent).AllowAnonymous();
                builder.MapPost(builder.Route, TypedResults.NoContent);
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP016");
    }

    [Theory(DisplayName = "Authorization compares known attributes and leaves policy expressions to the author")]
    [InlineData("new Microsoft.AspNetCore.Authorization.AuthorizeAttribute(\"work\") { Roles = \"Editor\" }", true)]
    [InlineData("new Microsoft.AspNetCore.Authorization.AuthorizeAttribute(\"work\") { Roles = \"Publisher\" }", false)]
    [InlineData("new Microsoft.AspNetCore.Authorization.AuthorizeAttribute(Environment.MachineName)", false)]
    public async Task AuthorizationAttributePolicies(string policy, bool duplicates)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("""
            EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints)
                .RequireAuthorization(new Microsoft.AspNetCore.Authorization.AuthorizeAttribute("work") { Roles = "Editor" });
            """);
        var document = workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, TypedResults.NoContent)
                .RequireAuthorization({{policy}});
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        if (duplicates)
        {
            var diagnostic = diagnostics.ShouldHaveSingleItem();
            diagnostic.Id.ShouldBe("PANHTTP016");
            (await HttpWorkspace.ActionsAsync(document, diagnostic)).ShouldBeEmpty();
        }
        else
        {
            diagnostics.ShouldBeEmpty();
        }
    }

    [Fact(DisplayName = "Typed unions and the HTTP success callback expose the paginated response")]
    public async Task SuccessCallbackAndTypedUnion()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();
                builder.MapPost(builder.Route, HandleUnion).Produces<PaginationResult<ItemResponse>>();
                builder.MapPatch(builder.Route, HandleMethodGroup).Produces<PaginationResult<ItemResponse>>();
                builder.MapPut(builder.Route, HandleValueTask).Produces<PaginationResult<ItemResponse>>();
                builder.MapDelete(builder.Route, HandleValueTaskConstructor).Produces<PaginationResult<ItemResponse>>();
            }

            private static IResult Handle([AsParameters] PaginationParameters parameters) =>
                ReadPage().ToHttpResult(onSuccess: page => TypedResults.Ok(page));

            private static IResult HandleMethodGroup([AsParameters] PaginationParameters parameters) =>
                ReadPage().ToHttpResult(onSuccess: TypedResults.Ok);

            private static Results<Ok<PaginationResult<ItemResponse>>, NotFound> HandleUnion([AsParameters] PaginationParameters parameters) =>
                TypedResults.Ok(ReadPage().Value);

            private static ValueTask<Ok<PaginationResult<ItemResponse>>> HandleValueTask([AsParameters] PaginationParameters parameters) =>
                ValueTask.FromResult(TypedResults.Ok(ReadPage().Value));

            private static ValueTask<Ok<PaginationResult<ItemResponse>>> HandleValueTaskConstructor([AsParameters] PaginationParameters parameters) =>
                new(TypedResults.Ok(ReadPage().Value));

            private static Result<PaginationResult<ItemResponse>> ReadPage() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }
}
