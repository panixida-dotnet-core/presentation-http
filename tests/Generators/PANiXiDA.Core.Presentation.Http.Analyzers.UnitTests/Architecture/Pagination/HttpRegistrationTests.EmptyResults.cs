using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "An empty result violates the page contract when the response is left at its default status")]
    [InlineData("TypedResults.Empty", "", true)]
    [InlineData("Results.Empty", "", true)]
    [InlineData("EmptyHttpResult.Instance", "", true)]
    [InlineData("TypedResults.Empty", "context.Response.StatusCode = StatusCodes.Status404NotFound;", false)]
    [InlineData("Results.Empty", "context.Response.StatusCode = StatusCodes.Status404NotFound;", false)]
    public async Task PaginationChecksEmptyResults(string empty, string response, bool hasDiagnostic)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();
            private static IResult Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting, HttpContext context, bool usePage)
            {
                if (usePage)
                {
                    return TypedResults.Ok(Page());
                }

                {{response}}
                return {{empty}};
            }
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasDiagnostic ? ["PHTTP017"] : []);
    }

    [Theory(DisplayName = "Only code executed by the handler can affect the status of its empty result")]
    [InlineData("TypedResults.Empty", "", true)]
    [InlineData("Results.Empty", "", true)]
    [InlineData("TypedResults.Empty", "context.Response.StatusCode = StatusCodes.Status404NotFound;", false)]
    [InlineData("Results.Empty", "context.Response.StatusCode = StatusCodes.Status404NotFound;", false)]
    [InlineData("Results.Empty", "SetStatus();", false)]
    [InlineData("TypedResults.Empty", "SetStatusIndirectly();", false)]
    [InlineData("TypedResults.Empty", "NoStatus(usePage);", true)]
    [InlineData("TypedResults.Empty", "Reenter(usePage);", true)]
    [InlineData("TypedResults.Empty", "RecursiveStatus repeat = (self, again) => { if (again) self(self, false); }; repeat(repeat, usePage);", true)]
    [InlineData("Results.Empty", "setStatus();", false)]
    [InlineData("TypedResults.Empty", "Action alias = setStatus; alias();", false)]
    [InlineData("Results.Empty", "Action target = SetStatus; target();", false)]
    [InlineData("Results.Empty", "Action target; (target = () => context.Response.StatusCode = 404)();", false)]
    [InlineData("Results.Empty", "Action target; (target = () => context.Response.StatusCode = 200)();", true)]
    [InlineData("Results.Empty", "Action target; _ = (target = () => context.Response.StatusCode = 404);", true)]
    [InlineData("Results.Empty", "Action target; (target = () => context.Response.StatusCode = 200)(); ApplyStatus(context);", false)]
    [InlineData("Results.Empty", "Action? missing = null; missing?.Invoke();", true)]
    [InlineData("TypedResults.Empty", "ApplyStatus(context);", false)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); ApplyCode(context, 200);", true)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); context.Response.Clear();", true)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); Clear(context.Response); void Clear(HttpResponse response) { _ = response; }", false)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); new DefaultHttpContext().Response.Clear();", false)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); UnknownContext().Response.Clear();", true)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); ResponseExtensions.Clear(context.Response);", true)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 200); ApplyCode(context, 404);", false)]
    [InlineData("TypedResults.Empty", "ApplyUnlessSkipped(context, true);", true)]
    [InlineData("TypedResults.Empty", "ApplyUnlessSkipped(context, false);", false)]
    [InlineData("TypedResults.Empty", "ApplyUnlessSkipped(context, Environment.TickCount > 0);", true)]
    [InlineData("TypedResults.Empty", "ApplyInElse(context, false);", false)]
    [InlineData("Environment.TickCount > 0 ? Results.Empty : ResetAndReturnNotFound(context)", "ApplyStatus(context);", false)]
    [InlineData("TypedResults.NotFound()", "ApplyCode(context, 404); try { return Results.Empty; } finally { ApplyCode(context, 200); }", true)]
    [InlineData("TypedResults.NotFound()", "ApplyCode(context, 200); try { return Results.Empty; } finally { ApplyCode(context, 404); }", false)]
    [InlineData("TypedResults.NotFound()", "ApplyCode(context, 404); try { throw new Exception(); } catch { return Results.Empty; } finally { ApplyCode(context, 200); }", true)]
    [InlineData("TypedResults.Empty", "try { Ignore(setStatus); } catch { ApplyCode(context, 404); }", true)]
    [InlineData("TypedResults.Empty", "try { Ignore(setStatus); ApplyCode(context, 404); } catch { }", true)]
    [InlineData("TypedResults.Empty", "try { Ignore(setStatus); ApplyCode(context, 404); } catch { ApplyCode(context, 400); }", false)]
    [InlineData("TypedResults.Empty", "try { Ignore(setStatus); ApplyCode(context, 404); } catch { ApplyCode(context, 200); }", true)]
    [InlineData("TypedResults.Empty", "try { Ignore(setStatus); ApplyCode(context, 404); } catch (InvalidOperationException) { ApplyCode(context, 400); } catch { ApplyCode(context, 403); }", false)]
    [InlineData("TypedResults.Empty", "try { Ignore(setStatus); ApplyCode(context, 404); } catch (InvalidOperationException) { ApplyCode(context, 400); } catch { }", true)]
    [InlineData("TypedResults.Empty", "try { Ignore(setStatus); ApplyCode(context, 404); } catch { ApplyCode(context, 400); } finally { ApplyCode(context, 200); }", true)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); try { Ignore(setStatus); } catch (Exception) when (Reset(context)) { } bool Reset(HttpContext request) { ApplyCode(request, 200); return true; }", true)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); try { Ignore(setStatus); } catch (Exception) when (SetAndReportStatus(context)) { }", false)]
    [InlineData("TypedResults.Empty", "Guarded(); void Guarded() { if (true) goto Done; ApplyCode(context, 404); Done: return; }", true)]
    [InlineData("TypedResults.Empty", "Guarded(); void Guarded() { if (false) goto Done; ApplyCode(context, 404); Done: return; }", false)]
    [InlineData("TypedResults.Empty", "ApplyStatus(context); if (Environment.TickCount > 0) goto Done; ApplyCode(context, 400); Done: ;", false)]
    [InlineData("TypedResults.Empty", "if (Environment.TickCount > 0) goto SetStatus; SetStatus: ApplyCode(context, 404);", false)]
    [InlineData("TypedResults.Empty", "try { Ignore(setStatus); ApplyCode(context, 404); } catch { throw; }", false)]
    [InlineData("TypedResults.Empty", "try { Ignore(setStatus); ApplyCode(context, 404); } catch { return TypedResults.NotFound(); }", false)]
    [InlineData("TypedResults.Empty", "try { Ignore(setStatus); ApplyCode(context, 404); } catch { goto Finish; } Finish: ;", true)]
    [InlineData("TypedResults.Empty", "Guarded(); void Guarded() { try { Ignore(setStatus); ApplyCode(context, 404); } catch { return; } }", true)]
    [InlineData("TypedResults.Empty", "try { Ignore(setStatus); ApplyCode(context, 404); } finally { Ignore(setStatus); }", false)]
    [InlineData("TypedResults.Empty", "try { Ignore(setStatus); ApplyCode(context, 404); } catch { } finally { ApplyCode(context, 404); }", false)]
    [InlineData("TypedResults.Empty", "try { Ignore(setStatus); } catch { if (Environment.TickCount > 0) ApplyCode(context, 404); }", true)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); try { Ignore(setStatus); } catch { if (Environment.TickCount > 0) ApplyCode(context, 200); }", true)]
    [InlineData("TypedResults.NotFound()", "try { throw new Exception(); } catch { ApplyCode(context, 404); return Results.Empty; }", false)]
    [InlineData("TypedResults.Empty", "ApplyOnExit(context);", false)]
    [InlineData("TypedResults.Empty", "ApplyStatus(context); if (Environment.TickCount > 0) ApplyCode(context, 200);", true)]
    [InlineData("TypedResults.Empty", "ApplyStatus(context); if (false) ApplyCode(context, 200);", false)]
    [InlineData("TypedResults.Empty", "ApplyStatus(context); Action reset = () => ApplyCode(context, 200); (setStatus + reset)();", true)]
    [InlineData("TypedResults.Empty", "Action reset = () => ApplyCode(context, 200); (reset + setStatus)();", false)]
    [InlineData("TypedResults.Empty", "ApplyStatus(context); InvokeEither(usePage, () => ApplyCode(context, 200), () => { });", true)]
    [InlineData("TypedResults.Empty", "ApplyStatus(context); context.Response.StatusCode = 200;", true)]
    [InlineData("TypedResults.Empty", "context.Response.StatusCode = 404; context.Response.StatusCode -= 204;", true)]
    [InlineData("TypedResults.Empty", "context.Response.StatusCode = 199; context.Response.StatusCode++;", true)]
    [InlineData("TypedResults.Empty", "context.Response.StatusCode = 201; --context.Response.StatusCode;", true)]
    [InlineData("TypedResults.Empty", "context.Response.StatusCode = 404; (context.Response.StatusCode, _) = (200, 0);", true)]
    [InlineData("TypedResults.Empty", "context.Response.Redirect(\"/login\"); (_, context.Response.StatusCode) = (0, 200);", true)]
    [InlineData("TypedResults.Empty", "context.Response.Redirect(\"/login\"); (new DefaultHttpContext().Response.StatusCode, _) = (200, 0);", false)]
    [InlineData("TypedResults.Empty", "context.Response.StatusCode = 404; new DefaultHttpContext().Response.StatusCode -= 204;", false)]
    [InlineData("TypedResults.Empty", "context.Response.StatusCode = 404; UnknownResponse().StatusCode++;", true)]
    [InlineData("TypedResults.Empty", "context.Response.StatusCode = 404; new StatusProbe().StatusCode++;", false)]
    [InlineData("TypedResults.Empty", "context.Response.Redirect(\"/login\"); context.Response.ContentLength++;", false)]
    [InlineData("TypedResults.Empty", "context.Response.StatusCode = 404; var unrelated = 200; unrelated++;", false)]
    [InlineData("TypedResults.Empty", "context.Response.StatusCode = 404; context.Response.StatusCode -= 204; ApplyStatus(context);", false)]
    [InlineData("TypedResults.Empty", "context.Response.StatusCode = 200; ApplyStatus(context);", false)]
    [InlineData("TypedResults.Empty", "ApplyStatus(context); Action? reset = Environment.TickCount > 0 ? () => ApplyCode(context, 200) : null; reset?.Invoke();", true)]
    [InlineData("EmptyBeforeReset(context)", "ApplyStatus(context);", false)]
    [InlineData("EmptyAfterReset(context)", "ApplyStatus(context);", true)]
    [InlineData("result", "var result = EmptyAfterApplyCode(context); ApplyCode(context, 200);", true)]
    [InlineData("result", "var result = EmptyAfterReset(context); ApplyStatus(context);", false)]
    [InlineData("result", "var result = EmptyBeforeReset(context); ApplyStatus(context);", false)]
    [InlineData("EmptyInElse(context)", "ApplyStatus(context);", false)]
    [InlineData("Result.Success((PaginationResult<string>)null!).ToHttpResult(onSuccess: _ => Results.Empty)", "ApplyStatus(context);", false)]
    [InlineData("Result.Success((PaginationResult<string>)null!).ToHttpResult(onSuccess: _ => { ApplyCode(context, 200); return Results.Empty; })", "ApplyStatus(context);", true)]
    [InlineData("Result.Success((PaginationResult<string>)null!).ToHttpResult(onSuccess: _ => { try { return Results.Empty; } finally { ApplyCode(context, 200); } })", "ApplyStatus(context);", true)]
    [InlineData("Result.Success((PaginationResult<string>)null!).ToHttpResult(onSuccess: _ => { try { throw new Exception(); } catch { return Results.Empty; } finally { ApplyCode(context, 200); } })", "ApplyStatus(context);", true)]
    [InlineData("TypedResults.Empty", "if (usePage) ApplyStatus(context);", true)]
    [InlineData("TypedResults.Empty", "if (true) ApplyStatus(context);", false)]
    [InlineData("TypedResults.Empty", "if (false) ApplyStatus(context);", true)]
    [InlineData("TypedResults.Empty", "if (Environment.TickCount > 0) ApplyCode(context, 404); else ApplyCode(context, 400);", false)]
    [InlineData("TypedResults.Empty", "if (Environment.TickCount > 0) ApplyCode(context, 404); else if (Environment.TickCount > 1) ApplyCode(context, 400); else ApplyCode(context, 403);", false)]
    [InlineData("TypedResults.Empty", "if (Environment.TickCount > 0) ApplyCode(context, 404); else throw new InvalidOperationException();", false)]
    [InlineData("TypedResults.Empty", "if (Environment.TickCount > 0) throw new InvalidOperationException(); else ApplyCode(context, 404);", false)]
    [InlineData("TypedResults.Empty", "try { if (Environment.TickCount > 0) ApplyCode(context, 404); else throw new InvalidOperationException(); } catch { }", true)]
    [InlineData("TypedResults.Empty", "try { if (Environment.TickCount > 0) ApplyCode(context, 404); else throw new InvalidOperationException(); } catch { ApplyCode(context, 400); }", false)]
    [InlineData("TypedResults.Empty", "ApplyOrThrow(); void ApplyOrThrow() { if (Environment.TickCount > 0) ApplyCode(context, 404); else throw new InvalidOperationException(); }", false)]
    [InlineData("TypedResults.Empty", "switch (Environment.TickCount > 0) { case true: ApplyCode(context, 404); break; default: throw new InvalidOperationException(); }", false)]
    [InlineData("TypedResults.Empty", "switch (Environment.TickCount > 0) { case true: ApplyCode(context, 404); break; default: ApplyCode(context, 400); break; }", false)]
    [InlineData("TypedResults.Empty", "ApplyUnlessBreaks(context, true, true); static void ApplyUnlessBreaks(HttpContext request, bool choose, bool skip) { switch (choose) { case true: if (skip) break; ApplyCode(request, 404); break; default: ApplyCode(request, 400); break; } }", true)]
    [InlineData("TypedResults.Empty", "ApplyUnlessBreaks(context, true, false); static void ApplyUnlessBreaks(HttpContext request, bool choose, bool skip) { switch (choose) { case true: if (skip) break; ApplyCode(request, 404); break; default: ApplyCode(request, 400); break; } }", false)]
    [InlineData("TypedResults.Empty", "switch (Environment.TickCount > 0) { case true: while (Environment.TickCount > 0) { break; } ApplyCode(context, 404); break; default: ApplyCode(context, 400); break; }", false)]
    [InlineData("TypedResults.NotFound()", "switch (Environment.TickCount > 0) { case true: if (Environment.TickCount > 1) break; ApplyCode(context, 404); return Results.Empty; default: break; }", false)]
    [InlineData("TypedResults.Empty", "switch (Environment.TickCount > 0) { case true: ApplyCode(context, 404); break; case false: ApplyCode(context, 400); break; }", false)]
    [InlineData("TypedResults.Empty", "switch (Environment.TickCount) { case 0: ApplyCode(context, 404); break; }", true)]
    [InlineData("TypedResults.Empty", "switch (Environment.TickCount) { case 0: ApplyCode(context, 404); break; default: ApplyCode(context, 200); break; }", true)]
    [InlineData("TypedResults.Empty", "switch (true) { case true: ApplyCode(context, 404); break; default: ApplyCode(context, 200); break; }", false)]
    [InlineData("TypedResults.Empty", "switch (false) { case true: ApplyCode(context, 200); break; default: ApplyCode(context, 404); break; }", false)]
    [InlineData("TypedResults.Empty", "switch (false) { case true: ApplyCode(context, 404); break; }", true)]
    [InlineData("TypedResults.Empty", "switch (true) { case true when Environment.TickCount > 0: ApplyCode(context, 404); break; default: ApplyCode(context, 400); break; }", false)]
    [InlineData("TypedResults.Empty", "switch (true) { case true: ApplyCode(context, 404); goto default; default: ApplyCode(context, 200); break; }", true)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); switch (usePage) { case true: goto default; default: break; }", false)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); switch (usePage) { case true: goto default; default: ApplyCode(context, 200); break; }", true)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); switch (true) { case true: goto default; case false: ApplyCode(context, 200); break; default: break; }", false)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); switch (0) { case 0: goto case 1; case 1: goto default; default: break; }", false)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); switch (0) { case 0: goto case 1; case 1: if (Environment.TickCount > 0) goto case 0; break; default: break; }", false)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); switch (usePage) { case true: goto SectionEnd; SectionEnd: break; default: break; }", false)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); switch (usePage) { case true: goto Outside; default: return Results.Empty; } Outside: ApplyCode(context, 200);", true)]
    [InlineData("TypedResults.Empty", "switch (Environment.TickCount) { case 0: return TypedResults.Ok((PaginationResult<string>)null!); default: ApplyCode(context, 404); break; }", false)]
    [InlineData("TypedResults.NotFound()", "switch (Environment.TickCount) { case 0: ApplyCode(context, 404); return TypedResults.Empty; default: break; }", false)]
    [InlineData("TypedResults.Empty", "ApplyStatus(context); try { Ignore(setStatus); } catch { switch (Environment.TickCount) { default: ApplyCode(context, 200); break; } }", true)]
    [InlineData("TypedResults.Empty", "try { Ignore(setStatus); } catch { switch (Environment.TickCount) { default: ApplyCode(context, 404); break; } }", true)]
    [InlineData("TypedResults.Empty", "ApplyStatusBySwitch(context, Environment.TickCount > 0);", false)]
    [InlineData("TypedResults.Empty", "if (Environment.TickCount > 0) ApplyCode(context, 404); else return TypedResults.Ok((PaginationResult<string>)null!);", false)]
    [InlineData("TypedResults.Empty", "if (Environment.TickCount > 0) return TypedResults.Ok((PaginationResult<string>)null!); else ApplyCode(context, 404);", false)]
    [InlineData("TypedResults.Empty", "if (Environment.TickCount > 0) ApplyCode(context, 404); else ApplyCode(context, 200);", true)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); if (Environment.TickCount > 0) { ApplyCode(context, 200); ApplyCode(context, 400); }", false)]
    [InlineData("TypedResults.Empty", "context.Response.Redirect(\"/login\", permanent: false);", false)]
    [InlineData("TypedResults.Empty", "context.Response.Redirect(\"/login\", permanent: false, preserveMethod: true);", false)]
    [InlineData("TypedResults.Empty", "Redirect(context, \"/login\");", true)]
    [InlineData("TypedResults.Empty", "context.Response.Redirect(\"/login\"); ApplyCode(context, 200);", true)]
    [InlineData("TypedResults.Empty", "_ = ApplyWhenEnumerated(context);", true)]
    [InlineData("TypedResults.Empty", "PrepareOtherResponse(404);", true)]
    [InlineData("TypedResults.Empty", "ApplyStatus(context); PrepareOtherResponse(200);", false)]
    [InlineData("TypedResults.Empty", "SetResponse(context.Response, 404);", false)]
    [InlineData("TypedResults.Empty", "var response = context.Response; response.StatusCode = 404;", false)]
    [InlineData("TypedResults.Empty", "var other = new DefaultHttpContext(); other.Response.Redirect(\"/login\");", true)]
    [InlineData("TypedResults.Empty", "UnknownResponse().Redirect(\"/login\");", true)]
    [InlineData("TypedResults.Empty", "ApplyStatus(context); context.Response?.Redirect(\"/login\");", false)]
    [InlineData("TypedResults.Empty", "ApplyStatus(context); try { Ignore(setStatus); } catch { context.Response.Redirect(\"/login\"); }", false)]
    [InlineData("TypedResults.Empty", "ApplyStatus(context); UnknownResponse().StatusCode = 200;", true)]
    [InlineData("TypedResults.Empty", "ForeignResponse.StatusCode = 404;", true)]
    [InlineData("TypedResults.Empty", "new ResponseHolder().Response.StatusCode = 404;", true)]
    [InlineData("TypedResults.Empty", "UnknownContext().Response.StatusCode = 404;", true)]
    [InlineData("TypedResults.Empty", "RepointResponse(context.Response);", true)]
    [InlineData("TypedResults.Empty", "ApplyStatusWhen(context, usePage);", true)]
    [InlineData("TypedResults.Empty", "ApplyStatusWhen(context, true);", false)]
    [InlineData("TypedResults.Empty", "_ = usePage ? (context.Response.StatusCode = 404) : 0;", true)]
    [InlineData("TypedResults.Empty", "_ = true ? (context.Response.StatusCode = 404) : 0;", false)]
    [InlineData("TypedResults.Empty", "context.Response.Headers[\"X-Probe\"] = \"test\";", true)]
    [InlineData("TypedResults.Empty", "context.Response.StatusCode = 200;", true)]
    [InlineData("TypedResults.Empty", "context.Response.StatusCode = Environment.TickCount;", true)]
    [InlineData("TypedResults.NotFound()", "if (!usePage) { ApplyStatus(context); return Results.Empty; }", false)]
    [InlineData("TypedResults.NotFound()", "if (!usePage) return Results.Empty; else { ApplyStatus(context); }", true)]
    [InlineData("TypedResults.Empty", "while (usePage) { ApplyStatus(context); break; }", true)]
    [InlineData("TypedResults.Empty", "while (true) { ApplyStatus(context); break; }", false)]
    [InlineData("TypedResults.Empty", "while (true) { if (Environment.TickCount > 0) break; ApplyStatus(context); break; }", true)]
    [InlineData("TypedResults.Empty", "while (true) { if (Environment.TickCount > 0) continue; ApplyStatus(context); break; }", false)]
    [InlineData("TypedResults.Empty", "while (SetAndReportStatus(context) && false) { }", false)]
    [InlineData("TypedResults.Empty", "for (;;) { ApplyStatus(context); break; }", false)]
    [InlineData("TypedResults.Empty", "for (; true;) { if (Environment.TickCount > 0) break; ApplyStatus(context); break; }", true)]
    [InlineData("TypedResults.Empty", "for (; true;) { ApplyStatus(context); break; }", false)]
    [InlineData("TypedResults.Empty", "for (; Environment.TickCount > 0;) { ApplyStatus(context); break; }", true)]
    [InlineData("TypedResults.Empty", "for (ApplyStatus(context); false;) { }", false)]
    [InlineData("TypedResults.Empty", "for (var set = SetAndReportStatus(context); false;) { }", false)]
    [InlineData("TypedResults.Empty", "for (; SetAndReportStatus(context) && false;) { }", false)]
    [InlineData("TypedResults.Empty", "for (; false; ApplyStatus(context)) { }", true)]
    [InlineData("TypedResults.Empty", "Apply(context, false); static void Apply(HttpContext target, bool reset) { target.Response.StatusCode = 404; while (reset) { target.Response.StatusCode = 200; break; } }", false)]
    [InlineData("TypedResults.Empty", "Apply(context, false); static void Apply(HttpContext target, bool reset) { target.Response.StatusCode = 404; try { } catch when (reset) { target.Response.StatusCode = 200; } }", false)]
    [InlineData("TypedResults.Empty", "Apply(context, true); static void Apply(HttpContext target, bool reset) { target.Response.StatusCode = 404; try { throw new InvalidOperationException(); } catch when (reset) { target.Response.StatusCode = 200; } }", true)]
    [InlineData("TypedResults.Empty", "context.Response.StatusCode = 404; if (Environment.TickCount > 0) Apply(context, false); static void Apply(HttpContext target, bool reset) { try { } catch when (reset) { target.Response.StatusCode = 200; } }", false)]
    [InlineData("TypedResults.Empty", "context.Response.StatusCode = 404; if (Environment.TickCount > 0) Apply(context, false); static void Apply(HttpContext target, bool reset) { try { throw new InvalidOperationException(); } catch when (SetAndReportStatus(target, 200) && reset) { } catch { } }", true)]
    [InlineData("TypedResults.Empty", "Apply(context, true); static void Apply(HttpContext target, bool keep) { target.Response.StatusCode = 404; if (!keep) target.Response.StatusCode = 200; }", false)]
    [InlineData("TypedResults.Empty", "Apply(context, false); static void Apply(HttpContext target, bool keep) { target.Response.StatusCode = 404; if (!keep) target.Response.StatusCode = 200; }", true)]
    [InlineData("TypedResults.Empty", "Apply(context, usePage); static void Apply(HttpContext target, bool keep) { target.Response.StatusCode = 404; if (!keep) target.Response.StatusCode = 200; }", true)]
    [InlineData("TypedResults.Empty", "Apply(context, true); static void Apply(HttpContext target, bool keep) { target.Response.StatusCode = 404; if (((!keep))) target.Response.StatusCode = 200; }", false)]
    [InlineData("TypedResults.Empty", "Apply(context, true); static void Apply(HttpContext target, bool keep) { target.Response.StatusCode = 404; if (checked(!keep)) target.Response.StatusCode = 200; }", false)]
    [InlineData("TypedResults.Empty", "Apply(context, true); static void Apply(HttpContext target, bool reset) { target.Response.StatusCode = 404; while (reset) { target.Response.StatusCode = 200; break; } }", true)]
    [InlineData("TypedResults.Empty", "Apply(context, usePage); static void Apply(HttpContext target, bool reset) { target.Response.StatusCode = 404; while (reset) { target.Response.StatusCode = 200; break; } }", true)]
    [InlineData("TypedResults.Empty", "Apply(context, false); static void Apply(HttpContext target, bool reset) { target.Response.StatusCode = 404; for (; reset;) { target.Response.StatusCode = 200; break; } }", false)]
    [InlineData("TypedResults.Empty", "Apply(context, true); static void Apply(HttpContext target, bool reset) { target.Response.StatusCode = 404; for (; reset;) { target.Response.StatusCode = 200; break; } }", true)]
    [InlineData("TypedResults.Empty", "Apply(context, usePage); static void Apply(HttpContext target, bool reset) { target.Response.StatusCode = 404; for (; reset;) { target.Response.StatusCode = 200; break; } }", true)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); for (; false; ApplyCode(context, 200)) { }", false)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); for (ApplyCode(context, 200); false;) { }", true)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); while ((context.Response.StatusCode = 200) == 0) { }", true)]
    [InlineData("TypedResults.Empty", "Apply(context, false); static void Apply(HttpContext target, bool reset) { target.Response.StatusCode = 404; _ = reset && SetAndReportStatus(target, 200); }", false)]
    [InlineData("TypedResults.Empty", "Apply(context, true); static void Apply(HttpContext target, bool reset) { target.Response.StatusCode = 404; _ = reset && SetAndReportStatus(target, 200); }", true)]
    [InlineData("TypedResults.Empty", "Apply(context, usePage); static void Apply(HttpContext target, bool reset) { target.Response.StatusCode = 404; _ = reset && SetAndReportStatus(target, 200); }", true)]
    [InlineData("TypedResults.Empty", "Apply(context, true); static void Apply(HttpContext target, bool reset) { target.Response.StatusCode = 404; _ = reset || SetAndReportStatus(target, 200); }", false)]
    [InlineData("TypedResults.Empty", "Apply(context, false); static void Apply(HttpContext target, bool reset) { target.Response.StatusCode = 404; _ = reset || SetAndReportStatus(target, 200); }", true)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); _ = false & SetAndReportStatus(context, 200);", true)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); _ = true | SetAndReportStatus(context, 200);", true)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); _ = new RuntimeChoice() && Reset(context); static RuntimeChoice Reset(HttpContext target) { target.Response.StatusCode = 200; return new(); }", true)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); while (Environment.TickCount > 0) { if (Environment.TickCount > 1) ApplyCode(context, 200); break; }", true)]
    [InlineData("TypedResults.Empty", "while (Environment.TickCount > 0) { if (Environment.TickCount > 1) ApplyCode(context, 404); break; }", true)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); while (Environment.TickCount > 0) { switch (Environment.TickCount) { default: ApplyCode(context, 200); break; } break; }", true)]
    [InlineData("TypedResults.Empty", "while (Environment.TickCount > 0) { switch (Environment.TickCount) { default: ApplyCode(context, 404); break; } break; }", true)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); while (Environment.TickCount > 0) { try { ApplyCode(context, 200); } catch { } break; }", true)]
    [InlineData("TypedResults.Empty", "while (Environment.TickCount > 0) { try { ApplyCode(context, 404); } catch { } break; }", true)]
    [InlineData("TypedResults.Empty", "ApplyInLoop(); void ApplyInLoop() { foreach (var (key, value) in Array.Empty<(int, int)>()) { ApplyCode(context, 404); } }", true)]
    [InlineData("TypedResults.Empty", "ApplyInLoop(); void ApplyInLoop() { foreach (var value in Array.Empty<int>()) { ApplyCode(context, 404); } }", true)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); foreach (var (key, value) in Array.Empty<(int, int)>()) { ApplyCode(context, 400); }", false)]
    [InlineData("Results.Empty", "ApplyCode(context, 404); foreach (var item in Array.Empty<int>()) { ApplyCode(context, 200); }", false)]
    [InlineData("Results.Empty", "ApplyCode(context, 404); foreach (var item in new int[0]) { ApplyCode(context, 200); }", false)]
    [InlineData("Results.Empty", "ApplyCode(context, 404); foreach (var item in new int[1]) { ApplyCode(context, 200); }", true)]
    [InlineData("Results.Empty", "ApplyCode(context, 404); foreach (var item in ResetInCollection()) { } int[] ResetInCollection() { ApplyCode(context, 200); return []; }", true)]
    [InlineData("Results.Empty", "foreach (var item in Prepare(context)) { } int[] Prepare(HttpContext request) { ApplyCode(request, 404); return []; }", false)]
    [InlineData("Results.Empty", "foreach (var (key, value) in Prepare(context)) { } (int, int)[] Prepare(HttpContext request) { ApplyCode(request, 404); return []; }", false)]
    [InlineData("Results.Empty", "foreach (var item in Prepare(context)) { ApplyCode(context, 200); } int[] Prepare(HttpContext request) { ApplyCode(request, 404); return [1]; }", true)]
    [InlineData("Results.Empty", "if (usePage) foreach (var item in Prepare(context)) { } int[] Prepare(HttpContext request) { ApplyCode(request, 404); return []; }", true)]
    [InlineData("TypedResults.Empty", "ApplyInDoLoop(context, true); void ApplyInDoLoop(HttpContext request, bool skip) { do { if (skip) break; ApplyCode(request, 404); } while (false); }", true)]
    [InlineData("TypedResults.Empty", "ApplyInDoLoop(context, false); void ApplyInDoLoop(HttpContext request, bool skip) { do { if (skip) break; ApplyCode(request, 404); } while (false); }", false)]
    [InlineData("TypedResults.Empty", "Apply(context, true); static void Apply(HttpContext target, bool skip) { target.Response.StatusCode = 404; do { if (skip) break; target.Response.StatusCode = 200; } while (false); }", false)]
    [InlineData("TypedResults.Empty", "Apply(context, false); static void Apply(HttpContext target, bool skip) { target.Response.StatusCode = 404; do { if (skip) break; target.Response.StatusCode = 200; } while (false); }", true)]
    [InlineData("TypedResults.Empty", "Apply(context, usePage); static void Apply(HttpContext target, bool skip) { target.Response.StatusCode = 404; do { if (skip) break; target.Response.StatusCode = 200; } while (false); }", true)]
    [InlineData("TypedResults.Empty", "Apply(context, true); static void Apply(HttpContext target, bool skip) { target.Response.StatusCode = 404; do { if (skip) continue; target.Response.StatusCode = 200; } while (false); }", false)]
    [InlineData("TypedResults.Empty", "Apply(context, false); static void Apply(HttpContext target, bool skip) { target.Response.StatusCode = 404; do { if (skip) continue; target.Response.StatusCode = 200; } while (false); }", true)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); for (; true; ApplyCode(context, 200)) { if (true) break; }", false)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); do { if (usePage) break; else continue; ApplyCode(context, 200); } while (false);", false)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); do { if (true) break; } while (SetAndReportStatus(context, 200) && false);", false)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); do { if (true) continue; } while (SetAndReportStatus(context, 200) && false);", true)]
    [InlineData("TypedResults.Empty", "do { if (Environment.TickCount > 0) continue; ApplyCode(context, 404); } while (false);", true)]
    [InlineData("TypedResults.Empty", "do { ApplyCode(context, 404); if (Environment.TickCount > 0) break; } while (false);", false)]
    [InlineData("TypedResults.Empty", "do { switch (Environment.TickCount) { default: break; } ApplyCode(context, 404); } while (false);", false)]
    [InlineData("TypedResults.Empty", "do { switch (Environment.TickCount) { default: continue; } ApplyCode(context, 404); } while (false);", true)]
    [InlineData("TypedResults.Empty", "do { while (Environment.TickCount > 0) { break; } ApplyCode(context, 404); } while (false);", false)]
    [InlineData("TypedResults.Empty", "do { for (var index = 0; index < 1; index++) continue; ApplyCode(context, 404); } while (false);", false)]
    [InlineData("TypedResults.Empty", "while (true) { if (Environment.TickCount > 0) continue; ApplyCode(context, 404); break; }", false)]
    [InlineData("TypedResults.Empty", "do { if (Environment.TickCount > 0) break; } while (SetAndReportStatus(context) && false);", true)]
    [InlineData("TypedResults.Empty", "do { continue; } while (SetAndReportStatus(context) && false);", false)]
    [InlineData("TypedResults.NotFound()", "do { if (Environment.TickCount > 0) break; ApplyCode(context, 404); return Results.Empty; } while (false);", false)]
    [InlineData("TypedResults.Empty", "_ = usePage && SetAndReportStatus(context);", true)]
    [InlineData("Results.Empty", "Action target = usePage ? SetStatus : SetStatus; target();", false)]
    [InlineData("TypedResults.Empty", "Action target = usePage ? setStatus : () => { }; target();", true)]
    [InlineData("TypedResults.Empty", "Action target = usePage ? () => { } : setStatus; target();", true)]
    [InlineData("TypedResults.Empty", "Action target = true ? setStatus : () => { }; target();", false)]
    [InlineData("TypedResults.Empty", "Action target = false ? () => { } : setStatus; target();", false)]
    [InlineData("Results.Empty", "Action target = usePage switch { true => setStatus, _ => SetStatus }; target();", false)]
    [InlineData("Results.Empty", "Action Select(bool set) => set switch { true => setStatus, _ => () => { } }; Select(true)();", false)]
    [InlineData("Results.Empty", "Action Select(bool set) => set switch { true => setStatus, _ => () => { } }; Select(false)();", true)]
    [InlineData("Results.Empty", "Action target = usePage switch { true => setStatus, _ => () => { } }; target();", true)]
    [InlineData("TypedResults.Empty", "Action? missing = null; (missing ?? setStatus)();", false)]
    [InlineData("Results.Empty", "Invoke(setStatus);", false)]
    [InlineData("Results.Empty", "InvokeOrFallback(setStatus, () => { });", false)]
    [InlineData("Results.Empty", "InvokeOrFallback(null, setStatus);", false)]
    [InlineData("Results.Empty", "InvokeOrFallback(() => { }, setStatus);", true)]
    [InlineData("Results.Empty", "InvokeOrFallback(runtime, setStatus);", true)]
    [InlineData("Results.Empty", "Invoke(() => Invoke(setStatus));", false)]
    [InlineData("Results.Empty", "Relay(() => Relay(setStatus));", false)]
    [InlineData("Results.Empty", "Relay(() => Relay(() => { }));", true)]
    [InlineData("TypedResults.Empty", "Forward(callback: setStatus, ignored: 0);", false)]
    [InlineData("Results.Empty", "InvokeWithCallback(Invoke, setStatus);", false)]
    [InlineData("Results.Empty", "Action<Action, Action> invoke = InvokeSecond; invoke(() => { }, setStatus);", false)]
    [InlineData("Results.Empty", "Ignore(setStatus);", true)]
    [InlineData("Results.Empty", "InvokeReplacement(setStatus);", true)]
    [InlineData("Results.Empty", "runtime?.Invoke();", true)]
    [InlineData("Results.Empty", "CreateSetter()();", false)]
    [InlineData("TypedResults.Empty", "CreateForwardedSetter(setStatus)();", false)]
    [InlineData("Results.Empty", "Func<Action> create = CreateSetter; create()();", false)]
    [InlineData("Results.Empty", "Func<Action> create = () => CreateForwardedSetter(setStatus); create()();", false)]
    [InlineData("Results.Empty", "CreateEither(usePage, setStatus)();", false)]
    [InlineData("TypedResults.Empty", "CreateEither(usePage, () => { })();", true)]
    [InlineData("Results.Empty", "ChooseStatus(false)(context);", false)]
    [InlineData("Results.Empty", "ChooseStatus(true)(context);", true)]
    [InlineData("Results.Empty", "ChooseStatus(Environment.TickCount > 0)(context);", true)]
    [InlineData("TypedResults.Empty", "CreateStatusCallback(context)();", false)]
    [InlineData("TypedResults.Empty", "ThrowBeforeReturningCallback()();", false)]
    [InlineData("TypedResults.Empty", "Create()(); static Action Create() { throw new InvalidOperationException(); }", false)]
    [InlineData("TypedResults.Empty", "try { ThrowBeforeReturningCallback()(); } catch { }", true)]
    [InlineData("TypedResults.Empty", "try { ThrowBeforeReturningCallback()(); } catch { throw; }", false)]
    [InlineData("TypedResults.Empty", "try { ThrowBeforeReturningCallback()(); } catch when (false) { }", false)]
    [InlineData("TypedResults.Empty", "try { ThrowBeforeReturningCallback()(); } catch when (Environment.TickCount > 0) { }", true)]
    [InlineData("TypedResults.Empty", "ApplyCode(context, 404); try { ThrowBeforeReturningCallback()(); } catch { }", false)]
    [InlineData("TypedResults.Empty", "try { Action target = true switch { false => setStatus }; target(); } catch { }", true)]
    [InlineData("TypedResults.Empty", "OpaqueFactory()();", true)]
    [InlineData("Results.Empty", "Action noStatus = () => { }; (noStatus + setStatus)();", false)]
    [InlineData("TypedResults.Empty", "Action noStatus = () => { }; (setStatus + noStatus)();", false)]
    [InlineData("Results.Empty", "Action noStatus = () => { }; (noStatus + noStatus)();", true)]
    [InlineData("Results.Empty", "InvokeEither(true, setStatus, () => { });", false)]
    [InlineData("Results.Empty", "InvokeEither(second: () => { }, select: false, first: setStatus);", true)]
    [InlineData("Results.Empty", "InvokeEither(false, () => { }, setStatus);", false)]
    [InlineData("Results.Empty", "InvokeNegated(false, setStatus, () => { });", false)]
    [InlineData("Results.Empty", "InvokeNegated(true, setStatus, () => { });", true)]
    [InlineData("TypedResults.Empty", "Action noStatus = () => { }; ((Action)Delegate.Combine(noStatus, setStatus)!)();", false)]
    [InlineData("Results.Empty", "Action noStatus = () => { }; ((Action)Delegate.Combine(new Delegate?[] { noStatus, setStatus })!)();", false)]
    [InlineData("Results.Empty", "((Action)Delegate.Combine((ReadOnlySpan<Delegate?>)[.. new Delegate?[] { setStatus }])!)();", false)]
    [InlineData("TypedResults.Empty", "Action noStatus = () => { }; ((Action)Delegate.Combine(noStatus, noStatus)!)();", true)]
    [InlineData("Results.Empty", "Action apply = () => { }; apply += setStatus; apply();", false)]
    [InlineData("TypedResults.Empty", "Action apply = setStatus; apply += () => { }; apply();", false)]
    [InlineData("Results.Empty", "Action apply = setStatus; apply = () => { }; apply();", true)]
    [InlineData("Results.Empty", "Action noStatus = () => { }; var apply = setStatus + noStatus; apply -= noStatus; apply!();", false)]
    [InlineData("TypedResults.Empty", "Action noStatus = () => { }; var apply = setStatus + noStatus; apply -= setStatus; apply!();", true)]
    [InlineData("Results.Empty", "Action noStatus = () => { }; Without(setStatus + noStatus, noStatus)!();", false)]
    [InlineData("Results.Empty", "Action noStatus = () => { }; Without(setStatus + noStatus, setStatus)!();", true)]
    [InlineData("Results.Empty", "Func<Action> create = () => setStatus; ((create - create)?.Invoke())?.Invoke();", true)]
    [InlineData("Results.Empty", "Func<Action> create = () => setStatus; var emptyFactory = create - create; emptyFactory?.Invoke().Invoke();", true)]
    [InlineData("Results.Empty", "((Func<Action>)Delegate.Combine(new Delegate?[] { })!)()();", true)]
    [InlineData("Results.Empty", "Func<Action> create = () => setStatus; create += () => () => { }; create()();", true)]
    [InlineData("Results.Empty", "Func<Action> first = () => setStatus; Func<Action> second = () => () => { }; (first + second)()();", true)]
    [InlineData("Results.Empty", "Func<Action> first = () => () => { }; Func<Action> second = () => setStatus; (first + second)()();", false)]
    [InlineData("TypedResults.Empty", "Func<Action> first = () => setStatus; Func<Action>? second = null; (first + second)!()();", false)]
    [InlineData("TypedResults.Empty", "Func<Action> first = () => setStatus; Func<Action>? absent = null; (first + (absent ?? absent))!()();", false)]
    [InlineData("TypedResults.Empty", "Func<Action> first = () => setStatus; Func<Action> second = () => setStatus; second = () => () => { }; (first + second)()();", true)]
    [InlineData("Results.Empty", "WrapStatus(WrapStatus(WrapStatus(WrapStatus(setStatus))))();", false)]
    [InlineData("Results.Empty", "ForwardWrap(ForwardWrap(ForwardWrap(ForwardWrap(setStatus))))();", false)]
    [InlineData("Results.Empty", "ForwardWrap(ForwardWrap(ForwardWrap(ForwardWrap(() => { }))))();", true)]
    [InlineData("Results.Empty", "Apply(context, 1); static void Apply(HttpContext target, long code) => target.Response.StatusCode = code switch { 1 => 404, _ => 200 };", false)]
    [InlineData("Results.Empty", "Apply(context, 2); static void Apply(HttpContext target, long code) => target.Response.StatusCode = code switch { 1 => 404, _ => 200 };", true)]
    public async Task PaginationIgnoresResponseChangesOutsideTheHandler(string empty, string response, bool hasDiagnostic)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            private delegate void RecursiveStatus(RecursiveStatus self, bool again);

            private sealed class StatusProbe
            {
                public int StatusCode { get; set; }
            }

            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet("/page", Handle).Produces<PaginationResult<string>>();
                builder.MapGet("/other", (HttpContext context) =>
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return Results.Empty;
                });
            }

            private static IResult Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting, HttpContext context, bool usePage, Action? runtime = null)
            {
                if (usePage)
                {
                    return TypedResults.Ok((PaginationResult<string>)null!);
                }

                void SetStatus() => context.Response.StatusCode = StatusCodes.Status404NotFound;
                void SetStatusIndirectly() => SetStatus();
                Action setStatus = () => context.Response.StatusCode = StatusCodes.Status404NotFound;

                static void Invoke(Action callback) => callback();
                static void InvokeOrFallback(Action? callback, Action fallback) => (callback ?? fallback)();
                static void Relay(Action callback) => Invoke(callback);
                static Action WrapStatus(Action callback) => () => callback();
                static Action ForwardWrap(Action callback) => WrapStatus(callback);
                static Action? Without(Action source, Action removal) => source - removal;
                static void Forward(int ignored, Action callback) => Invoke(() => callback());
                static void InvokeWithCallback(Action<Action> invoker, Action callback) => invoker(callback);
                static void InvokeSecond(Action first, Action second) => second();
                static void InvokeEither(bool select, Action first, Action second) => (select ? first : second)();
                static void InvokeNegated(bool select, Action first, Action second) => (!select ? first : second)();
                static void Ignore(Action callback) { }
                static void InvokeReplacement(Action callback)
                {
                    callback = () => { };
                    callback();
                }

                Action CreateSetter() => setStatus;
                static Action CreateForwardedSetter(Action callback) => () => callback();
                Action CreateEither(bool select, Action callback)
                {
                    if (select) return callback;
                    return setStatus;
                }

                static Action<HttpContext> ChooseStatus(bool reset)
                {
                    if (reset) return target => target.Response.StatusCode = 200;
                    return target => target.Response.StatusCode = 404;
                }

                void NoStatus(bool again)
                {
                    if (!again) return;
                    var next = again;
                    next = false;
                    NoStatus(next);
                }

                {{response}}
                return {{empty}};
            }

            private static void ApplyStatus(HttpContext context) =>
                context.Response.StatusCode = StatusCodes.Status404NotFound;

            private static void ApplyCode(HttpContext context, int status) => context.Response.StatusCode = status;

            private static void ApplyStatusBySwitch(HttpContext context, bool flag)
            {
                switch (flag)
                {
                    case true: ApplyCode(context, 404); break;
                    default: ApplyCode(context, 400); break;
                }
            }

            private static void Redirect(HttpContext context, string target) { }

            private static System.Collections.Generic.IEnumerable<int> ApplyWhenEnumerated(HttpContext context)
            {
                ApplyCode(context, 404);
                yield break;
            }

            private static void PrepareOtherResponse(int status)
            {
                HttpContext other = new DefaultHttpContext();
                SetResponse(other.Response, status);
            }

            private static void SetResponse(HttpResponse response, int status) => response.StatusCode = status;

            private static extern HttpResponse UnknownResponse();
            private static extern HttpContext UnknownContext();
            private static HttpResponse ForeignResponse => UnknownResponse();

            private sealed class ResponseHolder
            {
                internal HttpResponse Response => UnknownResponse();
            }

            private static void RepointResponse(HttpResponse response)
            {
                response = new DefaultHttpContext().Response;
                response.StatusCode = 404;
            }

            private static void ApplyUnlessSkipped(HttpContext context, bool skip)
            {
                if (skip) return;
                ApplyCode(context, 404);
            }

            private static void ApplyInElse(HttpContext context, bool skip)
            {
                if (skip) return;
                else ApplyCode(context, 404);
            }

            private static IResult ResetAndReturnNotFound(HttpContext context)
            {
                ApplyCode(context, 200);
                return TypedResults.NotFound();
            }

            private static void ApplyOnExit(HttpContext context)
            {
                try { return; }
                finally { ApplyCode(context, 404); }
            }

            private static IResult EmptyBeforeReset(HttpContext context)
            {
                if (Environment.TickCount > 0) return Results.Empty;
                ApplyCode(context, 200);
                return TypedResults.NotFound();
            }

            private static IResult EmptyAfterReset(HttpContext context)
            {
                ApplyCode(context, 200);
                return Results.Empty;
            }

            private static IResult EmptyAfterApplyCode(HttpContext context)
            {
                ApplyCode(context, 404);
                return Results.Empty;
            }

            private static IResult EmptyInElse(HttpContext context)
            {
                if (Environment.TickCount > 0)
                {
                    ApplyCode(context, 200);
                    return TypedResults.NotFound();
                }
                else return Results.Empty;
            }

            private static void ApplyStatusWhen(HttpContext context, bool selected)
            {
                if (selected) ApplyStatus(context);
            }

            private static bool SetAndReportStatus(HttpContext context)
            {
                ApplyStatus(context);
                return true;
            }

            private static Action CreateStatusCallback(HttpContext context) => () => ApplyStatus(context);

            private static Action ThrowBeforeReturningCallback() => throw new InvalidOperationException();

            private static extern Action OpaqueFactory();

            private static bool SetAndReportStatus(HttpContext context, int status)
            {
                context.Response.StatusCode = status;
                return true;
            }

            private sealed class RuntimeChoice
            {
                public static RuntimeChoice operator &(RuntimeChoice left, RuntimeChoice right) => right;
                public static bool operator true(RuntimeChoice value) => Environment.TickCount > 0;
                public static bool operator false(RuntimeChoice value) => Environment.TickCount <= 0;
            }

            private static void Reenter(bool again)
            {
                if (again) Reenter(false);
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasDiagnostic ? ["PHTTP017"] : []);
        if (hasDiagnostic)
        {
            var diagnostic = diagnostics.ShouldHaveSingleItem();
            diagnostic.Location.SourceTree!.GetText(HttpWorkspace.Token).ToString(diagnostic.Location.SourceSpan).ShouldContain("/page");
        }
    }

    [Theory(DisplayName = "A returned handler retains the response callback supplied to its factory")]
    [InlineData("SetStatus", "context.Response.StatusCode = StatusCodes.Status404NotFound;", false)]
    [InlineData("SetStatus", "", true)]
    [InlineData("Forward(SetStatus)", "context.Response.StatusCode = StatusCodes.Status404NotFound;", false)]
    [InlineData("Forward(SetStatus)", "", true)]
    [InlineData("ForwardCoalesced(SetStatus)", "context.Response.StatusCode = StatusCodes.Status404NotFound;", false)]
    [InlineData("ForwardCoalesced(SetStatus)", "", true)]
    [InlineData("Select(Forward(SetStatus))", "context.Response.StatusCode = StatusCodes.Status404NotFound;", false)]
    [InlineData("Select(Forward(SetStatus))", "", true)]
    [InlineData("Forward(Forward(Forward(Forward(SetStatus))))", "context.Response.StatusCode = StatusCodes.Status404NotFound;", false)]
    [InlineData("Forward(Forward(Forward(Forward(SetStatus))))", "", true)]
    public async Task PaginationWithResponseDelegateBoundInFactory(string callback, string response, bool hasDiagnostic)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) =>
                builder.MapGet(builder.Route, Wrap({{callback}})).Produces<PaginationResult<string>>();

            private static Func<PaginationParameters, SortingParameters, HttpContext, bool, IResult> Wrap(Action<HttpContext> setStatus) =>
                (parameters, sorting, context, usePage) =>
                {
                    if (usePage) return TypedResults.Ok((PaginationResult<string>)null!);
                    setStatus(context);
                    return Results.Empty;
                };

            private static Action<HttpContext> Forward(Action<HttpContext> next) => context => next(context);
            private static Action<HttpContext> ForwardCoalesced(Action<HttpContext>? next) => context => (next ?? (_ => { }))(context);

            private static Action<HttpContext> Select(Action<HttpContext> next)
            {
                if (Environment.TickCount > 0) return next;
                return context => next(context);
            }

            private static void SetStatus(HttpContext context)
            {
                {{response}}
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasDiagnostic ? ["PHTTP017"] : []);
    }
}
