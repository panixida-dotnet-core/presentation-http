using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Endpoint authorization matches its mapped group by policy value or stable field identity")]
    [InlineData("Policies.Read", "global::Policies.Read", true)]
    [InlineData("Read", "Read", false)]
    [InlineData("Policies.Read", "Policies.Write", false)]
    [InlineData("Policies.Read", "\"Read\"", false)]
    [InlineData("Policies.Read", "OtherPolicies.Read", false)]
    [InlineData("Policies.Rule", "Policies.Rule", true)]
    [InlineData("Policies.Rule", "Policies.OtherRule", false)]
    [InlineData("Policies.Constant", "\"Read\"", true)]
    [InlineData("Policies.Constant", "\"read\"", false)]
    [InlineData("Policies.Read, Policies.Write", "[Policies.Read, Policies.Write]", true)]
    [InlineData("Policies.Read, Policies.Write", "Policies.Write, Policies.Read", false)]
    [InlineData("Policies.Read, Policies.Get()", "Policies.Read, Policies.Get()", false)]
    [InlineData("Policies.PerThread", "Policies.PerThread", false)]
    [InlineData("Policies<int>.Read", "Policies<string>.Read", false)]
    [InlineData("Policies<int>.Read", "Policies<int>.Read", true)]
    [InlineData("Policies.Mutable", "Policies.Mutable", false)]
    [InlineData("Policies.Current", "Policies.Current", false)]
    [InlineData("Policies.Names", "Policies.Names", false)]
    [InlineData("Policies.Configure", "Policies.Configure", false)]
    [InlineData("new Policies().Instance", "new Policies().Instance", false)]
    public async Task GroupPolicyReferences(string groupPolicy, string endpointPolicy, bool duplicate)
    {
        using var workspace = new HttpWorkspace();
        workspace.Add("Policies.cs", """
            using Microsoft.AspNetCore.Authorization;

            internal sealed class Policies
            {
                internal const string Constant = "Read";
                internal static readonly string Read = "Read";
                internal static readonly string Write = "Write";
                internal static readonly AuthorizationPolicy Rule = new AuthorizationPolicyBuilder().RequireClaim("read").Build();
                internal static readonly AuthorizationPolicy OtherRule = new AuthorizationPolicyBuilder().RequireClaim("write").Build();
                [ThreadStatic] internal static readonly string PerThread = "Read";
                internal static string Mutable = "Read";
                internal static string Current => Get();
                internal static string Get() => Environment.MachineName;
                internal static readonly string[] Names = [Read];
                internal static readonly Action<AuthorizationPolicyBuilder> Configure = builder => builder.RequireClaim(Get());
                internal readonly string Instance = Get();
            }

            internal static class Policies<T>
            {
                internal static readonly string Read = typeof(T).Name;
            }

            internal static class OtherPolicies
            {
                internal static readonly string Read = "Read";
            }
            """);
        workspace.AddGroup($$"""
            EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints).RequireAuthorization({{groupPolicy}});
            """, metadata: """
                public string Name => "Widgets";
                private static readonly string Read = "Group";
                """);
        workspace.AddEndpoint("ListEndpoint", $$"""
            private static readonly string Read = "Endpoint";
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, TypedResults.NoContent).RequireAuthorization({{endpointPolicy}});
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(duplicate ? ["PHTTP016"] : []);
    }

    [Theory(DisplayName = "Only the group used by the registration contributes duplicate authorization")]
    [InlineData("MapGet", "AllowAnonymous()")]
    [InlineData("MapPost", "RequireAuthorization()")]
    [InlineData("MapPatch", "RequireAuthorization(Policies.Read)")]
    [InlineData("MapDelete", "RequireAuthorization(new Microsoft.AspNetCore.Authorization.AuthorizeAttribute(Policies.Read))")]
    [InlineData("MapPut", "RequireAuthorization(new Microsoft.AspNetCore.Authorization.AuthorizeAttribute { Policy = Policies.Read })")]
    [InlineData("MapMethods", "RequireAuthorization(new Microsoft.AspNetCore.Authorization.AuthorizeAttribute { AuthenticationSchemes = Policies.Scheme })")]
    public async Task CustomGroupPolicyReferences(string method, string authorization)
    {
        using var workspace = new HttpWorkspace();
        workspace.Add("Policies.cs", """
            internal static class Policies
            {
                internal static readonly string Read = "Read";
                internal static readonly string Scheme = "Bearer";
            }
            """);
        workspace.AddGroup($$"""
            var group = endpoints.MapGroup($"/{Route}").WithTags(Name).{{authorization}};
            endpoints.MapGroup("/other").RequireAuthorization("Other");
            EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(group, endpoints.ServiceProvider);
            """);
        var methods = method == "MapMethods" ? "httpMethods: [HttpMethods.Get, HttpMethods.Post], " : string.Empty;
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                builder.{{method}}(pattern: builder.Route, {{methods}}handler: TypedResults.NoContent)
                    .{{authorization}}
                    .Produces(StatusCodes.Status204NoContent);
                builder.MapGet("/other", TypedResults.NoContent).RequireAuthorization("Other");
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PHTTP016");
        var source = diagnostic.Location.SourceTree!.GetText(HttpWorkspace.Token);
        source.Lines.GetLineFromPosition(diagnostic.Location.SourceSpan.Start).ToString().Trim().ShouldBe("." + authorization);
    }
}
