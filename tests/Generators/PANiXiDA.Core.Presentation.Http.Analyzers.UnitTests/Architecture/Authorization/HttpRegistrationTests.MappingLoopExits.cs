using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "A loop exit stops registrations only within the statements it skips")]
    [InlineData("true", "do { if (skip) break; Record(builder); } while (false);", false)]
    [InlineData("false", "do { if (skip) break; Record(builder); } while (false);", true)]
    [InlineData("Enabled", "do { if (skip) break; Record(builder); } while (false);", true)]
    [InlineData("true", "do { if (skip) continue; Record(builder); } while (false);", false)]
    [InlineData("false", "do { if (skip) continue; Record(builder); } while (false);", true)]
    [InlineData("Enabled", "do { if (skip) continue; Record(builder); } while (false);", true)]
    [InlineData("true", "do { if (skip) { break; } Record(builder); } while (false); Record(builder);", true)]
    [InlineData("true", "do { if (skip) { continue; } Record(builder); } while (false); Record(builder);", true)]
    [InlineData("true", "for (var index = 0; index < 1; index++, Record(builder)) { if (skip) continue; }", true)]
    [InlineData("true", "do { if (skip) break; } while (Test(builder));", false)]
    [InlineData("false", "do { if (skip) break; } while (Test(builder));", true)]
    [InlineData("Enabled", "do { if (skip) break; } while (Test(builder));", true)]
    [InlineData("true", "do { if (skip) continue; break; } while (Test(builder));", true)]
    [InlineData("false", "do { if (skip) continue; break; } while (Test(builder));", false)]
    [InlineData("Enabled", "do { if (skip) continue; break; } while (Test(builder));", true)]
    [InlineData("true", "do { while (Enabled) { continue; } if (skip) break; } while (Test(builder));", false)]
    [InlineData("true", "do { System.Action action = () => { }; void Local() { } if (skip) break; } while (Test(builder));", false)]
    [InlineData("true", "do { if (skip) return; } while (Test(builder));", false)]
    [InlineData("true", "for (var index = 0; index < 1; index++, Record(builder)) { if (skip) break; }", false)]
    [InlineData("false", "for (var index = 0; index < 1; index++, Record(builder)) { if (skip) break; }", true)]
    [InlineData("true", "for (var index = 0; Test(builder); index++) { if (skip) break; }", true)]
    [InlineData("true", "for (;; Record(builder)) { if (skip) break; }", false)]
    [InlineData("true", "while (Test(builder)) { if (skip) break; }", true)]
    [InlineData("true", "do { do { if (skip) break; Record(builder); } while (false); Record(builder); } while (false);", true)]
    [InlineData("true", "switch (skip) { case true: { if (skip) break; Record(builder); } break; }", false)]
    [InlineData("true", "switch (skip) { case true: { if (skip) break; Record(builder); } break; } Record(builder);", true)]
    [InlineData("false", "switch (skip) { case false: return; } Record(builder);", false)]
    [InlineData("true", "switch (skip) { case false: return; } Record(builder);", true)]
    [InlineData("Enabled", "switch (skip) { case false: return; } Record(builder);", true)]
    [InlineData("false", "switch (skip) { case true: break; default: throw new NotImplementedException(); } Record(builder);", false)]
    [InlineData("true", "switch (skip) { case true: break; default: throw new NotImplementedException(); } Record(builder);", true)]
    [InlineData("true", "switch (skip) { case true: if (Enabled) break; return; } Record(builder);", true)]
    [InlineData("true", "switch (skip) { case true: if (Enabled) throw new NotImplementedException(); return; } Record(builder);", false)]
    [InlineData("true", "switch (skip) { case true when Enabled: return; default: break; } Record(builder);", true)]
    [InlineData("true", "switch (skip) { case true when Enabled: return; default: throw new NotImplementedException(); } Record(builder);", false)]
    [InlineData("true", "switch (skip) { case true: switch (skip) { case true: break; } return; } Record(builder);", false)]
    [InlineData("true", "do { switch (skip) { case true: continue; } Record(builder); } while (false);", false)]
    [InlineData("true", "try { if (skip) return; } finally { } Record(builder);", false)]
    [InlineData("false", "try { if (skip) return; } finally { } Record(builder);", true)]
    [InlineData("Enabled", "try { if (skip) return; } finally { } Record(builder);", true)]
    [InlineData("true", "try { if (skip) return; } finally { Record(builder); }", true)]
    [InlineData("true", "try { } finally { if (skip) throw new NotImplementedException(); } Record(builder);", false)]
    [InlineData("false", "try { } finally { if (skip) throw new NotImplementedException(); } Record(builder);", true)]
    [InlineData("true", "try { throw new NotImplementedException(); } catch { if (skip) return; } Record(builder);", false)]
    [InlineData("false", "try { throw new NotImplementedException(); } catch { if (skip) return; } Record(builder);", true)]
    [InlineData("false", "try { throw new NotImplementedException(); } catch when (skip) { } Record(builder);", false)]
    [InlineData("true", "try { throw new NotImplementedException(); } catch when (skip) { } Record(builder);", true)]
    [InlineData("true", "switch (skip) { case true: try { break; } finally { } } Record(builder);", true)]
    public async Task BoundLoopExits(string argument, string statements, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => Register(builder, {{argument}});

            private static bool Enabled => Environment.TickCount > 0;

            private static void Register(EndpointMapBuilder builder, bool skip)
            {
                {{statements}}
            }

            private static void Record(EndpointMapBuilder builder) => ((IEndpointRouteBuilder)builder).MapGet(builder.Route, TypedResults.NoContent);

            private static bool Test(EndpointMapBuilder builder)
            {
                Record(builder);
                return false;
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
