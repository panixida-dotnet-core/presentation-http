using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "A bound mapping helper checks only registrations that can execute")]
    [InlineData("false", "if (enabled) Forward(builder);", false)]
    [InlineData("true", "if (enabled) Forward(builder);", true)]
    [InlineData("Environment.TickCount > 0", "if (enabled) Forward(builder);", true)]
    [InlineData("Environment.TickCount > 0", "if (!enabled) Forward(builder);", true)]
    [InlineData("false", "if (enabled) { Forward(builder); } else { return; }", false)]
    [InlineData("false", "if (!enabled) return; Forward(builder);", false)]
    [InlineData("true", "if (!enabled) return; Forward(builder);", true)]
    [InlineData("true", "if (enabled) { if (enabled) return; } Forward(builder);", false)]
    [InlineData("Environment.TickCount > 0", "if (enabled) { return; } else { return; } Forward(builder);", false)]
    [InlineData("false", "while (enabled) { Forward(builder); break; }", false)]
    [InlineData("true", "while (enabled) { Forward(builder); break; }", true)]
    [InlineData("false", "for (; enabled;) { Forward(builder); break; }", false)]
    [InlineData("true", "for (; enabled;) { Forward(builder); break; }", true)]
    [InlineData("false", "do { Forward(builder); } while (enabled);", true)]
    [InlineData("false", "switch (enabled) { case true: Forward(builder); break; }", false)]
    [InlineData("true", "switch (enabled) { case true: Forward(builder); break; }", true)]
    [InlineData("Environment.TickCount > 0", "switch (enabled) { case true: Forward(builder); break; }", true)]
    [InlineData("false", "switch (enabled) { default: Forward(builder); break; case false: break; }", false)]
    [InlineData("false", "switch (enabled) { case true: break; default: Forward(builder); break; }", true)]
    [InlineData("false", "switch (true) { case true when enabled: Forward(builder); break; default: break; }", false)]
    [InlineData("true", "switch (true) { case true when enabled: Forward(builder); break; default: break; }", true)]
    [InlineData("false", "switch (enabled) { case true when Record(): break; default: break; }", false)]
    [InlineData("true", "switch (enabled) { case true when Record(): break; default: break; }", true)]
    [InlineData("true", "switch (enabled) { case true when Environment.TickCount > 0: case true: Forward(builder); break; }", true)]
    [InlineData("true", "switch (enabled) { case var value when Environment.TickCount > 0: Forward(builder); break; }", true)]
    [InlineData("true", "switch (enabled) { case true: goto default; default: Forward(builder); break; }", true)]
    [InlineData("false", "if (!new RuntimeChoice()) Forward(builder);", true)]
    [InlineData("false", "if (new RuntimeChoice()) Forward(builder);", true)]
    [InlineData("true", "if (enabled) goto Register; return; Register: Forward(builder);", true)]
    [InlineData("Environment.TickCount > 0", "switch (enabled) { case true: var route = ((IEndpointRouteBuilder)builder).MapGet(builder.Route, TypedResults.NoContent); route.RequireAuthorization(); break; }", false)]
    [InlineData("Environment.TickCount > 0", "switch (enabled) { case true: var route = ((IEndpointRouteBuilder)builder).MapGet(builder.Route, TypedResults.NoContent); if (Environment.TickCount > 0) break; route.RequireAuthorization(); break; }", true)]
    public async Task BoundMappingHelperCalls(string argument, string mapping, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => Register(builder, {{argument}});

            private static void Register(EndpointMapBuilder builder, bool enabled)
            {
                {{mapping}}

                bool Record()
                {
                    Forward(builder);
                    return false;
                }
            }

            private static void Forward(EndpointMapBuilder builder) => ((IEndpointRouteBuilder)builder).MapGet(builder.Route, TypedResults.NoContent);

            private sealed class RuntimeChoice
            {
                public static bool operator !(RuntimeChoice choice) => Environment.TickCount > 0;
                public static bool operator true(RuntimeChoice choice) => Environment.TickCount > 0;
                public static bool operator false(RuntimeChoice choice) => Environment.TickCount <= 0;
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "A helper declaring authorization must receive and consistently authorize the actual route")]
    [InlineData("route", "=> route.AllowAnonymous();", false)]
    [InlineData("route", "{ route.AllowAnonymous(); }", false)]
    [InlineData("route", "{ var authorized = route.AllowAnonymous(); }", false)]
    [InlineData("route", "{ _ = Environment.TickCount; route.AllowAnonymous(); }", false)]
    [InlineData("route", "{ if (Environment.TickCount > 0) return; route.AllowAnonymous(); }", true)]
    [InlineData("route", "{ if (Environment.TickCount > 0) route.AllowAnonymous(); }", true)]
    [InlineData("route", "{ if (Environment.TickCount > 0) { route.AllowAnonymous(); } }", true)]
    [InlineData("route", "{ for (; false; route.AllowAnonymous()) { } }", true)]
    [InlineData("route", "{ for (; Environment.TickCount > 0; route.AllowAnonymous()) { } }", true)]
    [InlineData("route", "=> _ = Environment.TickCount > 0 ? route.AllowAnonymous() : route;", true)]
    [InlineData("other", "=> route.AllowAnonymous();", true)]
    [InlineData("route", "{ route = Changed; route.AllowAnonymous(); }", true)]
    public async Task AuthorizationHelper(string argument, string policy, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            private static RouteHandlerBuilder Changed => throw new NotImplementedException();

            public void Map(EndpointMapBuilder builder)
            {
                var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                var other = builder.MapPost("/another", TypedResults.NoContent).RequireAuthorization();
                Authorize({{argument}});
            }

            private static void Authorize(RouteHandlerBuilder route) {{policy}}
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "Bound conditions can guarantee authorization in a helper")]
    [InlineData("true", "if (enabled) route.RequireAuthorization();", false)]
    [InlineData("true", "if (enabled) { route.RequireAuthorization(); }", false)]
    [InlineData("false", "if (enabled) route.RequireAuthorization();", true)]
    [InlineData("Environment.TickCount > 0", "if (enabled) route.RequireAuthorization();", true)]
    [InlineData("false", "if (enabled) { } else route.RequireAuthorization();", false)]
    [InlineData("false", "if (enabled) { } else { route.RequireAuthorization(); }", false)]
    [InlineData("Environment.TickCount > 0", "if (enabled) { } else route.RequireAuthorization();", true)]
    [InlineData("false", "if (enabled) route.RequireAuthorization(); goto Finished; Finished: _ = 0;", true)]
    [InlineData("true", "if (enabled) { } else route.RequireAuthorization(); goto Finished; Finished: _ = 0;", true)]
    [InlineData("true", "while (Environment.TickCount > 0) { route.RequireAuthorization(); break; }", true)]
    [InlineData("true", "if (enabled) { if (enabled) route.RequireAuthorization(); }", false)]
    [InlineData("true", "if (!enabled) return; if (enabled) route.RequireAuthorization();", false)]
    [InlineData("true", "if (enabled) { if (Environment.TickCount > 0) return; route.RequireAuthorization(); }", true)]
    [InlineData("true", "switch (enabled) { case true: route.RequireAuthorization(); break; }", false)]
    [InlineData("false", "switch (enabled) { case true: route.RequireAuthorization(); break; }", true)]
    [InlineData("Environment.TickCount > 0", "switch (enabled) { case true: route.RequireAuthorization(); break; }", true)]
    [InlineData("false", "switch (enabled) { case true: break; default: { route.RequireAuthorization(); } break; }", false)]
    [InlineData("true", "switch (enabled) { case true when Environment.TickCount > 0: route.RequireAuthorization(); break; default: break; }", true)]
    [InlineData("true", "switch (enabled) { case true when !enabled: break; case true: route.RequireAuthorization(); break; }", false)]
    [InlineData("true", "switch (enabled) { case true when Environment.TickCount > 0: case true: route.RequireAuthorization(); break; }", false)]
    [InlineData("true", "switch (enabled) { case true: if (enabled) break; route.RequireAuthorization(); break; }", true)]
    [InlineData("true", "switch (enabled) { case true: if (!enabled) return; route.RequireAuthorization(); break; }", false)]
    [InlineData("true", "do { route.RequireAuthorization(); } while (false);", false)]
    [InlineData("true", "do route.RequireAuthorization(); while (false);", false)]
    [InlineData("true", "do { if (enabled) break; route.RequireAuthorization(); } while (false);", true)]
    [InlineData("true", "do { if (!enabled) continue; route.RequireAuthorization(); } while (false);", false)]
    [InlineData("Environment.TickCount > 0", "do { if (enabled) continue; route.RequireAuthorization(); } while (false);", true)]
    [InlineData("true", "try { } finally { route.RequireAuthorization(); }", false)]
    [InlineData("true", "try { route.RequireAuthorization(); } finally { }", false)]
    [InlineData("true", "try { route.RequireAuthorization(); } catch (InvalidOperationException) { }", false)]
    [InlineData("true", "try { if (enabled) return; route.RequireAuthorization(); } finally { }", true)]
    [InlineData("true", "try { if (enabled) throw new InvalidOperationException(); route.RequireAuthorization(); } catch (InvalidOperationException) { }", true)]
    [InlineData("true", "try { } catch (InvalidOperationException) { route.RequireAuthorization(); }", true)]
    [InlineData("true", "using (var stream = new System.IO.MemoryStream()) { route.RequireAuthorization(); }", false)]
    [InlineData("true", "using (new System.IO.MemoryStream()) route.RequireAuthorization();", false)]
    [InlineData("true", "using (new System.IO.MemoryStream()) { if (enabled) return; route.RequireAuthorization(); }", true)]
    [InlineData("true", "lock (LockGate) { route.RequireAuthorization(); }", false)]
    [InlineData("true", "lock (LockGateAlias) route.RequireAuthorization();", false)]
    [InlineData("true", "var gate = new object(); lock (gate) route.RequireAuthorization();", false)]
    [InlineData("true", "lock (new object[1]) route.RequireAuthorization();", false)]
    [InlineData("true", "lock (nameof(LockGate)) route.RequireAuthorization();", false)]
    [InlineData("true", "lock (this) route.RequireAuthorization();", false)]
    [InlineData("true", "lock (LockGate) { if (enabled) return; route.RequireAuthorization(); }", true)]
    [InlineData("true", "lock (NullGate!) route.RequireAuthorization();", true)]
    [InlineData("true", "lock (RecursiveGate!) route.RequireAuthorization();", true)]
    [InlineData("true", "checked { route.RequireAuthorization(); }", false)]
    [InlineData("true", "unchecked { route.RequireAuthorization(); }", false)]
    [InlineData("true", "checked { if (enabled) return; route.RequireAuthorization(); }", true)]
    [InlineData("true", "AuthorizeRoute: route.RequireAuthorization();", false)]
    [InlineData("true", "try { if (enabled) return; } finally { route.RequireAuthorization(); }", false)]
    [InlineData("true", "try { } finally { if (enabled) throw new InvalidOperationException(); route.RequireAuthorization(); }", true)]
    [InlineData("false", "try { } finally { if (enabled) throw new InvalidOperationException(); route.RequireAuthorization(); }", false)]
    [InlineData("true", "while (enabled) { route.RequireAuthorization(); break; }", false)]
    [InlineData("false", "while (enabled) { route.RequireAuthorization(); break; }", true)]
    [InlineData("Environment.TickCount > 0", "while (enabled) { route.RequireAuthorization(); break; }", true)]
    [InlineData("true", "while (enabled) { if (enabled) break; route.RequireAuthorization(); break; }", true)]
    [InlineData("true", "for (; enabled;) { route.RequireAuthorization(); break; }", false)]
    [InlineData("false", "for (; enabled;) { route.RequireAuthorization(); break; }", true)]
    [InlineData("Environment.TickCount > 0", "for (; enabled;) { route.RequireAuthorization(); break; }", true)]
    [InlineData("true", "for (;;) { route.RequireAuthorization(); break; }", false)]
    [InlineData("true", "for (; enabled;) { if (enabled) break; route.RequireAuthorization(); break; }", true)]
    [InlineData("true", "foreach (var item in new[] { 0 }) { route.RequireAuthorization(); }", false)]
    [InlineData("true", "foreach (var item in new int[1]) route.RequireAuthorization();", false)]
    [InlineData("false", "foreach (var item in new int[0]) route.RequireAuthorization();", true)]
    [InlineData("true", "foreach (var item in new int[Environment.TickCount]) route.RequireAuthorization();", true)]
    [InlineData("true", "foreach (var item in new[] { 0 }) { if (enabled) continue; route.RequireAuthorization(); }", true)]
    [InlineData("true", "foreach (var (left, right) in new[] { (0, 0) }) route.RequireAuthorization();", false)]
    [InlineData("true", "int[] values = [0]; foreach (var item in values) route.RequireAuthorization();", false)]
    [InlineData("true", "int[] values = []; foreach (var item in values) route.RequireAuthorization();", true)]
    [InlineData("true", "int[] values = [.. Array.Empty<int>()]; foreach (var item in values) route.RequireAuthorization();", true)]
    [InlineData("true", "System.Collections.Generic.List<int> values = []; foreach (var item in values) route.RequireAuthorization();", true)]
    [InlineData("true", "foreach (var item in Array.Empty<int>()) route.RequireAuthorization();", true)]
    public async Task BoundAuthorizationHelperEntry(string argument, string policy, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                Authorize(route, {{argument}});
            }

            private static readonly object LockGate = new();
            private static readonly object LockGateAlias = LockGate;
            private static readonly object? NullGate = null;
            private static readonly object? RecursiveGate = RecursiveGate;

            private void Authorize(RouteHandlerBuilder route, bool enabled)
            {
                {{policy}}
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "Registrations and authorization in one helper use the same bound branches")]
    [InlineData("true", "if (enabled) route.RequireAuthorization();", false)]
    [InlineData("true", "if (enabled) { route.RequireAuthorization(); }", false)]
    [InlineData("false", "if (enabled) route.RequireAuthorization();", true)]
    [InlineData("Environment.TickCount > 0", "if (enabled) route.RequireAuthorization();", true)]
    [InlineData("false", "if (enabled) { } else { route.RequireAuthorization(); }", false)]
    [InlineData("true", "if (enabled) { if (Environment.TickCount > 0) return; route.RequireAuthorization(); }", true)]
    [InlineData("true", "_ = Environment.TickCount > 0 ? route.RequireAuthorization() : route;", true)]
    public async Task BoundAuthorizationInRegistrationHelper(string argument, string policy, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => Register(builder, {{argument}});

            private static void Register(EndpointMapBuilder builder, bool enabled)
            {
                var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                {{policy}}
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Fact(DisplayName = "Registration and authorization can share an enclosing bound branch")]
    public async Task AuthorizationInNestedBoundRegistrationBranch()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => Register(builder, true);

            private static void Register(EndpointMapBuilder builder, bool enabled)
            {
                if (enabled)
                {
                    var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                    if (enabled) route.RequireAuthorization();
                }
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.ShouldBeEmpty();
    }

    [Theory(DisplayName = "Calling but not enumerating an iterator cannot declare authorization")]
    [InlineData("_ = Authorize(route);", true)]
    [InlineData("_ = Authorize(route); route.AllowAnonymous();", false)]
    [InlineData("Func<RouteHandlerBuilder, System.Collections.Generic.IEnumerable<int>> authorize = Authorize; _ = authorize(route);", true)]
    public async Task UnenumeratedAuthorizationIterator(string invocation, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                {{invocation}}
            }

            private static System.Collections.Generic.IEnumerable<int> Authorize(RouteHandlerBuilder route)
            {
                route.RequireAuthorization();
                yield break;
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "Fluent authorization stays with the route actually returned by a mapping helper")]
    [InlineData("private static RouteHandlerBuilder Register(EndpointMapBuilder builder) => builder.MapGet(builder.Route, TypedResults.NoContent);", 0)]
    [InlineData("private static RouteHandlerBuilder Register(EndpointMapBuilder builder) { return builder.MapGet(builder.Route, TypedResults.NoContent); }", 0)]
    [InlineData("private static RouteHandlerBuilder Register(EndpointMapBuilder builder) { builder.MapGet(builder.Route, TypedResults.NoContent); return builder.MapPost(\"/other\", TypedResults.NoContent); }", 1)]
    [InlineData("private static RouteHandlerBuilder Register(EndpointMapBuilder builder) { if (Environment.TickCount > 0) return builder.MapGet(builder.Route, TypedResults.NoContent); return builder.MapPost(\"/other\", TypedResults.NoContent); }", 0)]
    [InlineData("private static RouteHandlerBuilder Register(EndpointMapBuilder builder) { static int Measure() { return 1; } _ = Measure(); return builder.MapGet(builder.Route, TypedResults.NoContent); }", 0)]
    public async Task ReturnedRegistration(string helper, int missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => Register(builder).AllowAnonymous();

            {{helper}}
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.ShouldAllBe(diagnostic => diagnostic.Id == HttpDiagnosticIds.Authorization);
        diagnostics.Length.ShouldBe(missing);
    }

    [Theory(DisplayName = "Captured endpoint builders keep their group across local calls")]
    [InlineData(IntentGroupMapping, true)]
    [InlineData("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints).RequireAuthorization();", false)]
    public async Task CapturedBuilder(string group, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(group);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                Register();

                void Register() => ((IEndpointRouteBuilder)builder).MapGet(builder.Route, TypedResults.NoContent);
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Fact(DisplayName = "Authorization can follow the route returned by a local function")]
    public async Task LocalRegistrationAndAuthorization()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                var route = Register();
                _ = Authorize(route: route, label: "widgets");

                RouteHandlerBuilder Register() => builder.MapGet(builder.Route, TypedResults.NoContent);
                static RouteHandlerBuilder Authorize(string label, RouteHandlerBuilder route)
                {
                    return route.AllowAnonymous();
                }
            }
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "The endpoint group does not authorize a route on an opaque builder")]
    public async Task GroupIntentRequiresKnownBuilder()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints).RequireAuthorization();");
        workspace.AddEndpoint("ListEndpoint", """
            private static EndpointMapBuilder other = null!;

            public void Map(EndpointMapBuilder builder)
            {
                AuthorizeOther(builder).Group.AllowAnonymous();
                UnknownGroup(builder).AllowAnonymous();
                ReadOther().MapGet("/other", TypedResults.NoContent);
            }

            private static EndpointMapBuilder AuthorizeOther(EndpointMapBuilder unused) => other;
            private static EndpointMapBuilder ReadOther() => other;
            private static extern RouteGroupBuilder UnknownGroup(EndpointMapBuilder builder);
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem().Id.ShouldBe(HttpDiagnosticIds.Authorization);
    }

    [Fact(DisplayName = "Recursive mapping helpers terminate and do not duplicate diagnostics")]
    public async Task RecursiveMappingHelper()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                Register(builder);
                Register(builder);
            }

            private static void Register(EndpointMapBuilder builder)
            {
                if (Environment.TickCount > 0) Forward(builder);
                builder.MapGet(builder.Route, TypedResults.NoContent);
            }

            private static void Forward(EndpointMapBuilder builder) => Register(builder);
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem().Id.ShouldBe(HttpDiagnosticIds.Authorization);
    }

    [Fact(DisplayName = "A group keeps its explicit policy when a later route is conditional")]
    public async Task GroupHelperWithConditionalRoute()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                var group = Create(builder);
                Protect(group);
                if (Environment.TickCount > 0) return;
                group.MapGet(builder.Route, TypedResults.NoContent);
            }

            private static RouteGroupBuilder Create(EndpointMapBuilder builder) => builder.MapGroup("/widgets");
            private static void Protect(RouteGroupBuilder group) => group.RequireAuthorization();
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "A local function inherits policy from the group it captures")]
    [InlineData(".RequireAuthorization()", false)]
    [InlineData("", true)]
    public async Task CapturedGroup(string policy, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var actual = builder.MapGroup("/widgets"){{policy}};
                builder.MapGroup("/unrelated").AllowAnonymous();
                var alias = actual.WithTags("Widgets");
                Register();

                void Register() => alias.MapGet(builder.Route, TypedResults.NoContent);
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Fact(DisplayName = "A helper in a referenced compilation cannot prove authorization for a local route")]
    public async Task ReferencedAuthorizationHelper()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                Policy.Protect(route);
            }
            """);
        var compilation = (await workspace.Project.GetCompilationAsync(HttpWorkspace.Token))!;
        var external = CSharpCompilation.Create("ReferencedPolicies", [CSharpSyntaxTree.ParseText("""
            using Microsoft.AspNetCore.Builder;
            public static class Policy
            {
                public static void Protect(RouteHandlerBuilder route) => route.RequireAuthorization();
            }
            """, cancellationToken: HttpWorkspace.Token)], compilation.References, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var diagnostics = await HttpWorkspace.AnalyzeAsync(compilation.AddReferences(external.ToMetadataReference()), workspace.Project.AnalyzerOptions);

        diagnostics.ShouldHaveSingleItem().Id.ShouldBe(HttpDiagnosticIds.Authorization);
    }

    [Theory(DisplayName = "An unresolved virtual authorization decision cannot cover a registration")]
    [InlineData("Policy")]
    [InlineData("Implementation")]
    [InlineData("DefaultPolicy")]
    public async Task VirtualAuthorizationHelper(string receiverType)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                GetPolicy().Protect(route);
            }

            private static {{receiverType}} GetPolicy() => throw new NotImplementedException();

            private abstract class Policy
            {
                internal abstract void Protect(RouteHandlerBuilder route);
            }

            private class Implementation : Policy
            {
                internal override void Protect(RouteHandlerBuilder route) => route.AllowAnonymous();
            }

            private class DefaultPolicy
            {
                internal virtual void Protect(RouteHandlerBuilder route) => route.AllowAnonymous();
            }
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem().Id.ShouldBe(HttpDiagnosticIds.Authorization);
    }
}
