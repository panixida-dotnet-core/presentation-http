using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Authorization follows a delegate passed to and invoked by a mapping helper")]
    [InlineData(true, "", true)]
    [InlineData(true, ".AllowAnonymous()", false)]
    [InlineData(false, "", true)]
    [InlineData(false, ".AllowAnonymous()", false)]
    public async Task PassedMappingDelegate(bool local, string authorization, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        var declaration = "static void Register(Action action) => action();";
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                Register(() => builder.MapGet(builder.Route, TypedResults.NoContent){{authorization}});
                {{(local ? declaration : string.Empty)}}
            }

            {{(local ? string.Empty : declaration)}}
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "Nested mapping helpers distinguish the callbacks supplied at each invocation")]
    [InlineData("Invoke", "", true)]
    [InlineData("Invoke", ".AllowAnonymous()", false)]
    [InlineData("Forward", "", true)]
    [InlineData("Forward", ".AllowAnonymous()", false)]
    [InlineData("invokeDelegate", "", true)]
    [InlineData("invokeDelegate", ".AllowAnonymous()", false)]
    public async Task AuthorizationInNestedForwarders(string helper, string authorization, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                Action<Action> invokeDelegate = action => action();
                {{helper}}(() => {{helper}}(() => builder.MapGet(builder.Route, TypedResults.NoContent){{authorization}}));
            }

            private static void Invoke(Action action) => action();
            private static void Forward(Action action) => Invoke(action);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "Nested mapping closures retain their individual captured callbacks")]
    [InlineData("Wrap", "", true)]
    [InlineData("Wrap", ".AllowAnonymous()", false)]
    [InlineData("Forward", "", true)]
    [InlineData("Forward", ".AllowAnonymous()", false)]
    public async Task AuthorizationInNestedClosures(string helper, string authorization, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) =>
                {{helper}}({{helper}}({{helper}}({{helper}}(() => builder.MapGet(builder.Route, TypedResults.NoContent){{authorization}}))))();

            private static Action Wrap(Action callback) => () => callback();
            private static Action Forward(Action callback) => Wrap(callback);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "Invoking combined delegates checks every registration independently")]
    [InlineData("first + second", "", "", 2)]
    [InlineData("first + second", ".AllowAnonymous()", "", 1)]
    [InlineData("first + second", ".AllowAnonymous()", ".RequireAuthorization()", 0)]
    [InlineData("(Action)Delegate.Combine(first, second)!", "", "", 2)]
    [InlineData("(Action)Delegate.Combine(new Delegate?[] { first, second })!", ".AllowAnonymous()", "", 1)]
    [InlineData("(Action)Delegate.Combine((ReadOnlySpan<Delegate?>)[first, second])!", "", "", 2)]
    [InlineData("(Action)Delegate.Combine((ReadOnlySpan<Delegate?>)[.. new Delegate?[] { first, second }])!", "", "", 2)]
    [InlineData("(Action)Delegate.Combine((ReadOnlySpan<Delegate?>)[.. callbacks, second])!", ".AllowAnonymous()", "", 1)]
    [InlineData("(Action)Delegate.Combine((ReadOnlySpan<Delegate?>)[first, .. ReadCallbacks(), second])!", "", ".AllowAnonymous()", 1)]
    public async Task AuthorizationForCombinedMappingDelegates(string combined, string firstPolicy, string secondPolicy, int missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                Action first = () => builder.MapGet("/first", TypedResults.NoContent){{firstPolicy}};
                Action second = () => builder.MapGet("/second", TypedResults.NoContent){{secondPolicy}};
                Delegate?[] callbacks = [.. new Delegate?[] { first }];
                Action register = {{combined}};
                register();
            }

            private static extern Delegate?[] ReadCallbacks();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Length.ShouldBe(missing);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Id == HttpDiagnosticIds.Authorization);
        if (missing == 1)
        {
            var diagnostic = diagnostics.ShouldHaveSingleItem();
            diagnostic.Location.SourceTree!.GetText(HttpWorkspace.Token).ToString(diagnostic.Location.SourceSpan)
                .ShouldContain(firstPolicy.Length == 0 ? "/first" : "/second");
        }
    }

    [Theory(DisplayName = "A delegate invocation uses the assignments that reached that call")]
    [InlineData("+=", "", 2)]
    [InlineData("+=", ".AllowAnonymous()", 1)]
    [InlineData("=", "", 1)]
    [InlineData("=", ".AllowAnonymous()", 1)]
    public async Task AuthorizationForAssignedMappingDelegates(string assignment, string firstPolicy, int missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                Action register = () => ((IEndpointRouteBuilder)builder).MapGet("/first", TypedResults.NoContent){{firstPolicy}};
                register {{assignment}} () => ((IEndpointRouteBuilder)builder).MapGet("/second", TypedResults.NoContent);
                register();
                register += () => ((IEndpointRouteBuilder)builder).MapGet("/unused", TypedResults.NoContent);
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Length.ShouldBe(missing);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Id == HttpDiagnosticIds.Authorization
            && !diagnostic.Location.SourceTree!.GetText(HttpWorkspace.Token).ToString(diagnostic.Location.SourceSpan)
                .Contains("/unused", StringComparison.Ordinal));
        if (missing == 1)
        {
            var diagnostic = diagnostics.ShouldHaveSingleItem();
            diagnostic.Location.SourceTree!.GetText(HttpWorkspace.Token).ToString(diagnostic.Location.SourceSpan).ShouldContain("/second");
        }
    }

    [Theory(DisplayName = "Removing a mapping callback leaves the remaining registrations subject to authorization")]
    [InlineData("var register = first + second; register -= second;")]
    [InlineData("var register = (first + second) - second;")]
    [InlineData("var register = (Action?)Delegate.Remove(first + second, second);")]
    [InlineData("var register = (Action?)Delegate.RemoveAll(second + first + second, second);")]
    [InlineData("var register = first + second + (Action)Ignore; register -= (Action)Ignore; register -= second;")]
    [InlineData("var register = first + second + (Action)Ignore; register -= (Action)IgnoreOther; register -= second;")]
    [InlineData("var register = first + second; register -= null; register -= second;")]
    [InlineData("var register = Without(first, second);")]
    [InlineData("var register = RemoveFrom(first + second, second);")]
    [InlineData("Action ignored = IgnoreInstance; var register = first + ignored; register -= ignored;")]
    public async Task AuthorizationAfterRemovingMappingDelegate(string composition)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                Action first = () => ((IEndpointRouteBuilder)builder).MapGet("/first", TypedResults.NoContent);
                Action second = () => ((IEndpointRouteBuilder)builder).MapGet("/second", TypedResults.NoContent);
                {{composition}}
                register?.Invoke();
            }

            private static void Ignore() { }
            private static void IgnoreOther() { }
            private void IgnoreInstance() { }
            private static Action? Without(Action first, Action second) => (first + second) - second;
            private static Action? RemoveFrom(Action source, Action removal) => source - removal;
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe(HttpDiagnosticIds.Authorization);
        diagnostic.Location.SourceTree!.GetText(HttpWorkspace.Token).ToString(diagnostic.Location.SourceSpan).ShouldContain("/first");
    }

    [Fact(DisplayName = "Delegate removal discards the last matching occurrence before selecting returned route metadata")]
    public async Task MetadataAfterRemovingRepeatedMappingDelegate()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                Func<RouteHandlerBuilder> first = () => builder.MapGet("/first", TypedResults.NoContent);
                Func<RouteHandlerBuilder> second = () => builder.MapGet("/second", TypedResults.NoContent);
                var register = first + second + first;
                register -= first;
                register!().AllowAnonymous();
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe(HttpDiagnosticIds.Authorization);
        diagnostic.Location.SourceTree!.GetText(HttpWorkspace.Token).ToString(diagnostic.Location.SourceSpan).ShouldContain("/first");
    }

    [Fact(DisplayName = "A delegate can be assigned and then combined with its previous value")]
    public async Task AuthorizationForSelfReferencedDelegateAssignment()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                Action register;
                register = () => builder.MapGet("/first", TypedResults.NoContent).AllowAnonymous();
                register = register + (Action)(() => builder.MapGet("/second", TypedResults.NoContent));
                register();
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe(HttpDiagnosticIds.Authorization);
        diagnostic.Location.SourceTree!.GetText(HttpWorkspace.Token).ToString(diagnostic.Location.SourceSpan).ShouldContain("/second");
    }

    [Theory(DisplayName = "Opaque assignment paths do not establish additional executed mapping callbacks")]
    [InlineData("""if (false) register += () => ((IEndpointRouteBuilder)builder).MapGet("/skipped", TypedResults.NoContent); register();""")]
    [InlineData("""goto invoke; register += () => ((IEndpointRouteBuilder)builder).MapGet("/skipped", TypedResults.NoContent); invoke: register();""")]
    [InlineData("""Action ignore = () => { register += () => ((IEndpointRouteBuilder)builder).MapGet("/unused", TypedResults.NoContent); }; register();""")]
    [InlineData("""void InvokeCaptured() => register(); InvokeCaptured(); register += () => ((IEndpointRouteBuilder)builder).MapGet("/unused", TypedResults.NoContent);""")]
    [InlineData("IgnoreRef(ref register); register();")]
    [InlineData("""Ignore(register = () => ((IEndpointRouteBuilder)builder).MapGet("/known", TypedResults.NoContent).AllowAnonymous()); register();""")]
    [InlineData("""if (Environment.TickCount > 0) { register += () => ((IEndpointRouteBuilder)builder).MapGet("/known", TypedResults.NoContent).AllowAnonymous(); register(); }""")]
    [InlineData("register -= () => { }; register();")]
    [InlineData("register -= ReadCallback(); register += () => { }; register!();")]
    [InlineData("register += new DelegateAdapter(); register();")]
    [InlineData("register -= new DelegateAdapter(); register();")]
    [InlineData("register *= new DelegateAdapter(); register();")]
    [InlineData("register = register + new DelegateAdapter(); register();")]
    [InlineData("register = register - new DelegateAdapter(); register();")]
    [InlineData("object slot = register; slot = (Action)(() => { }); ((Action)slot)();")]
    [InlineData("foreach (var callback in Array.Empty<Action>()) callback();")]
    [InlineData("foreach (var callback in new[] { register }) callback();")]
    [InlineData("""Other(); register += () => ((IEndpointRouteBuilder)builder).MapGet("/known", TypedResults.NoContent).AllowAnonymous(); register(); static void Other() { Action register = () => { }; register(); }""")]
    public async Task AuthorizationForOpaqueDelegateChanges(string changes)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                Action register = () => ((IEndpointRouteBuilder)builder).MapGet("/safe", TypedResults.NoContent).AllowAnonymous();
                {{changes}}
            }

            private static void IgnoreRef(ref Action callback) { }
            private static void Ignore(Action callback) { }
            private static extern Action ReadCallback();

            private sealed class DelegateAdapter
            {
                public static Action operator +(Action callback, DelegateAdapter adapter) => callback;
                public static Action operator -(Action callback, DelegateAdapter adapter) => callback;
                public static Action operator *(Action callback, DelegateAdapter adapter) => callback;
            }
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "A null or opaque delegate list does not establish a mapping callback")]
    [InlineData("(Delegate?[]?)null")]
    [InlineData("new Delegate?[1]")]
    [InlineData("(ReadOnlySpan<Delegate?>)new EmptyList()")]
    public async Task AuthorizationForUnresolvedDelegateList(string delegates)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                Action unused = () => ((IEndpointRouteBuilder)builder).MapGet("/unused", TypedResults.NoContent);
                var register = (Action?)Delegate.Combine({{delegates}});
                register?.Invoke();
            }

            private readonly struct EmptyList
            {
                public static explicit operator ReadOnlySpan<Delegate?>(EmptyList list) => [];
            }
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "A combined delegate returns only the last registration's builder")]
    [InlineData("first + second", "null", false)]
    [InlineData("first + second", "absent ?? absent", false)]
    [InlineData("first + second", "first - first", false)]
    [InlineData("first + second", """((Func<RouteHandlerBuilder>?)(() => builder.MapGet("/second", Read))) ?? absent""", true)]
    [InlineData("first + second", "Environment.TickCount > 0 ? absent : absent", false)]
    [InlineData("first + second", "true ? absent : () => throw new InvalidOperationException()", false)]
    [InlineData("first + second", "false ? () => throw new InvalidOperationException() : absent", false)]
    [InlineData("first + second", "Environment.TickCount switch { 0 => absent, _ => absent }", false)]
    [InlineData("first + second", """Environment.TickCount switch { 0 => absent, _ => () => builder.MapGet("/second", Read) }""", true)]
    [InlineData("first + second", """() => builder.MapGet("/second", Read)""", true)]
    [InlineData("first + second", """Environment.TickCount > 0 ? () => builder.MapGet("/second", Read) : () => builder.MapGet("/third", Read)""", true)]
    [InlineData("(Func<RouteHandlerBuilder>)Delegate.Combine(b: second, a: first)!", """() => builder.MapGet("/second", Read)""", true)]
    public async Task MetadataForCombinedMappingDelegates(string combined, string second, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                Func<RouteHandlerBuilder> first = () => builder.MapGet("/first", Read);
                Func<RouteHandlerBuilder>? absent = null;
                Func<RouteHandlerBuilder>? second = {{second}};
                var register = {{combined}};
                register!().AllowAnonymous().Produces<PaginationResult<string>>();
            }

            private static IResult Read(PaginationParameters paginationParameters, SortingParameters sorting) =>
                TypedResults.Ok((PaginationResult<string>)null!);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        string[] expected = missing ? [HttpDiagnosticIds.Authorization, HttpDiagnosticIds.Pagination] : [];
        diagnostics.Select(diagnostic => diagnostic.Id).OrderBy(id => id, StringComparer.Ordinal).ShouldBe(expected);
        diagnostics.ShouldAllBe(diagnostic =>
            diagnostic.Location.SourceTree!.GetText(HttpWorkspace.Token).ToString(diagnostic.Location.SourceSpan).Contains("/first", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "A bound mapping condition limits authorization to the selected callback")]
    [InlineData("true", false)]
    [InlineData("false", true)]
    [InlineData("Environment.TickCount > 0", true)]
    public async Task AuthorizationForBoundDelegateChoice(string condition, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => Select(
                second: () => ((IEndpointRouteBuilder)builder).MapGet("/second", TypedResults.NoContent),
                select: {{condition}},
                first: () => ((IEndpointRouteBuilder)builder).MapGet("/first", TypedResults.NoContent).AllowAnonymous());

            private static void Select(bool select, Action first, Action second) => (select ? first : second)();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Location.SourceTree!.GetText(HttpWorkspace.Token)
            .ToString(diagnostic.Location.SourceSpan).Contains("/second", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "Caller metadata applies to routes returned by forwarded delegate parameters")]
    public async Task MetadataOnForwardedDelegateResult()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                Register(() => builder.MapGet(builder.Route, Handle))
                    .AllowAnonymous().Produces<PaginationResult<string>>();
            }

            private static RouteHandlerBuilder Register(Func<RouteHandlerBuilder> create) => Invoke(create);
            private static RouteHandlerBuilder Invoke(Func<RouteHandlerBuilder> create) => create();
            private static IResult Handle(PaginationParameters paging, SortingParameters sorting) => TypedResults.Ok((PaginationResult<string>)null!);
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "Recursive delegate expansion terminates and checks the known registration once")]
    public async Task RecursiveMappingDelegate()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", """
            private delegate void Recur(Recur self, int depth);

            public void Map(EndpointMapBuilder builder)
            {
                Recur run = (self, depth) =>
                {
                    if (depth > 0) self(self, depth - 1);
                    builder.MapGet(builder.Route, TypedResults.NoContent);
                };
                run(run, 1);
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.ShouldHaveSingleItem().Id.ShouldBe(HttpDiagnosticIds.Authorization);
    }

    [Theory(DisplayName = "An outer arrow body cannot establish that a lambda always applies authorization")]
    [InlineData("if (Environment.TickCount > 0)", true)]
    [InlineData("", false)]
    public async Task AuthorizationInNestedBlockLambda(string condition, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                Protect();

                void Protect() => Invoke(() => { {{condition}} route.RequireAuthorization(); });
            }

            private static void Invoke(Action action) => action();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "A factory-returned mapping delegate retains the route builder it captured")]
    [InlineData("Create(builder)", "builder.Group.RequireAuthorization();", false)]
    [InlineData("Create(builder)", "", true)]
    [InlineData("Wrap(Wrap(Create(builder)))", "builder.Group.RequireAuthorization();", false)]
    public async Task AuthorizationFromFactoryReturnedDelegate(string factory, string policy, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                {{policy}}
                var register = {{factory}};
                register();
            }

            private static Action Create(EndpointMapBuilder routes) =>
                () => routes.MapGet(routes.Route, TypedResults.NoContent);

            private static Action Wrap(Action next) => () => next();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Fact(DisplayName = "Recursive delegate factories terminate even when the lexical scope changes at each call")]
    public async Task RecursiveMappingDelegateFactory()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                var register = Create(builder, 1);
                register();
            }

            private static Action Create(EndpointMapBuilder builder, int depth) =>
                () =>
                {
                    builder.MapGet(builder.Route, TypedResults.NoContent);
                    if (depth > 0)
                    {
                        var next = Create(builder, depth - 1);
                        next();
                    }
                };
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem().Id.ShouldBe(HttpDiagnosticIds.Authorization);
    }

    [Theory(DisplayName = "Immediately invoked mapping factories check all of their returned delegates")]
    [InlineData("", "return () => routes.MapGet(routes.Route, TypedResults.NoContent);", 1)]
    [InlineData("builder.Group.RequireAuthorization();", "return () => routes.MapGet(routes.Route, TypedResults.NoContent);", 0)]
    [InlineData("", "if (Environment.TickCount > 0) return () => routes.MapGet(routes.Route, TypedResults.NoContent); throw new InvalidOperationException();", 1)]
    [InlineData("", "if (Environment.TickCount > 0) return () => routes.MapGet(\"/first\", TypedResults.NoContent); return () => routes.MapGet(\"/second\", TypedResults.NoContent);", 2)]
    public async Task DirectFactoryInvocation(string policy, string body, int expected)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                {{policy}}
                Create(builder)();
            }

            private static Action Create(EndpointMapBuilder routes)
            {
                {{body}}
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Length.ShouldBe(expected);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Id == HttpDiagnosticIds.Authorization);
    }

    [Theory(DisplayName = "An external or mutable spread is not attributed to its source initializer")]
    [InlineData("Delegate?[] callbacks = [unused]; callbacks[0] = null; Invoke(callbacks);", false)]
    [InlineData("Delegate?[] callbacks = [unused]; callbacks[0] = null; ((Action?)Delegate.Combine((ReadOnlySpan<Delegate?>)[.. callbacks]))?.Invoke();", false)]
    [InlineData("Delegate?[] callbacks = [unused]; callbacks[0] = null; ((Action?)Delegate.Combine(callbacks))?.Invoke();", false)]
    [InlineData("Delegate?[] callbacks = [unused]; ((Action?)Delegate.Combine(callbacks))?.Invoke();", true)]
    [InlineData("Delegate?[] callbacks = [unused]; Clear(callbacks); ((Action?)Delegate.Combine(callbacks))?.Invoke();", false)]
    [InlineData("Delegate?[] callbacks = [unused]; Combine(callbacks); ((Action?)Delegate.Combine(callbacks))?.Invoke();", false)]
    [InlineData("Delegate?[] callbacks = [unused]; ClearAndInvoke(builder, callbacks);", false)]
    [InlineData("Delegate?[] callbacks = [unused]; ((Action?)Delegate.Combine((Delegate?[])(object)callbacks))?.Invoke();", true)]
    [InlineData("Delegate?[] callbacks = [unused]; _ = new CallbackConsumer(callbacks); ((Action?)Delegate.Combine(callbacks))?.Invoke();", false)]
    [InlineData("foreach (var callbacks in new Delegate?[][] { [unused] }) ((Action?)Delegate.Combine((ReadOnlySpan<Delegate?>)[.. callbacks]))?.Invoke();", false)]
    [InlineData("Delegate?[] callbacks = [unused]; ((Action?)Delegate.Combine((ReadOnlySpan<Delegate?>)[.. callbacks]))?.Invoke();", true)]
    public async Task AuthorizationUsesStaticallyKnownSpreadContents(string statements, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                Action unused = () => ((IEndpointRouteBuilder)builder).MapGet("/unused", TypedResults.NoContent);
                {{statements}}
            }

            private static void Invoke(Delegate?[] callbacks) =>
                ((Action?)Delegate.Combine((ReadOnlySpan<Delegate?>)[.. callbacks]))?.Invoke();

            private static void Clear(Delegate?[] callbacks) => callbacks[0] = null;

            private static void Combine(Delegate?[] callbacks) => callbacks[0] = null;

            private static void ClearAndInvoke(EndpointMapBuilder builder, Delegate?[] callbacks)
            {
                callbacks[0] = null;
                ((Action?)Delegate.Combine(callbacks))?.Invoke();
            }

            private sealed class CallbackConsumer
            {
                internal CallbackConsumer(Delegate?[] callbacks) => callbacks[0] = null;
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
