using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private bool SourceGroupAuthorized(AuthorizationPath path, MappingScope scope)
    {
        for (var current = scope; (current.Caller ?? current.ExternalCallback?.Site.Scope ?? current.LexicalParent) is { } parent; current = parent)
        {
            if (current.PrecedingExternalCallbacks.Any(authorizes => authorizes(path)))
            {
                return true;
            }

            var captures = CallbackCaptures(current, parent).ToArray();
            if (captures.Length == 0)
            {
                break;
            }

            var declarations = parent.AllCalls().Where(IsScopedAuthorization).ToArray();
            var executesAfterArguments = current.ExternalCallback.HasValue;
            if (captures.All(capture => declarations.Any(declaration =>
                    CoversCapturedBuilderGroup(declaration, parent, capture, path, executesAfterArguments))))
            {
                return true;
            }
        }

        return false;
    }

    private bool AuthorizesLaterCallback(MappingScope callback, AuthorizationPath path) => callback.AllCalls().Where(IsScopedAuthorization)
        .Any(declaration => TargetsCapturedGroup(declaration, path) && RunsBeforeNextCallback(declaration));

    private bool RunsBeforeNextCallback(ScopedOperation operation) => !operation.Scope.Alternative
        && RunsOnEntry(operation) && RunsBeforeMappingSuspends(operation)
        && (operation.Scope.Caller is not { } caller || RunsBeforeNextCallback(new ScopedOperation(caller, operation.Scope.Invocation!)));

    private IEnumerable<SyntaxNode> CallbackCaptures(MappingScope callback, MappingScope parent)
    {
        if (callback.ExternalCallback is { } invocation)
        {
            return [invocation.Site.Operation.Parent!.Syntax.ChildNodes().OfType<ArgumentListSyntax>().Single()];
        }

        if (callback.Call is { } call)
        {
            return [call.Syntax];
        }

        if (callback.Lambda is { } lambda)
        {
            return [lambda.Syntax.Parent!];
        }

        return LocalFunctionCaptures(parent, HttpSymbols.MethodDefinition(callback.Method));
    }

    private IEnumerable<SyntaxNode> LocalFunctionCaptures(MappingScope owner, IMethodSymbol method) =>
        MappingBodies(owner)
            .SelectMany(body => HttpOperations.BoundDelegateCreations(body, operand => BoundMappingOperand(owner, operand)))
            .Where(creation => CapturesLocalFunction(creation.Target, method))
            .Select(creation => creation.Syntax.Parent!);

    private static bool CapturesLocalFunction(IOperation target, IMethodSymbol method) => target switch
    {
        IAnonymousFunctionOperation lambda => lambda.Body.DescendantsAndSelf().Any(operation => RefersToMethod(operation, method)),
        _ => RefersToMethod(target, method)
    };

    private static bool RefersToMethod(IOperation operation, IMethodSymbol method) => operation switch
    {
        IInvocationOperation call => HttpSymbols.Same(HttpSymbols.MethodDefinition(call.TargetMethod), method),
        IMethodReferenceOperation reference => HttpSymbols.Same(HttpSymbols.MethodDefinition(reference.Method), method),
        _ => false
    };

    private bool CoversCapturedBuilderGroup(ScopedOperation declaration, MappingScope parent, SyntaxNode capture, AuthorizationPath path,
        bool executesAfterArguments) =>
        ProjectSyntax(declaration, parent)!.Span.End < (executesAfterArguments ? capture.Span.End : capture.SpanStart)
        && TargetsCapturedGroup(declaration, path)
        && RunTogether(declaration, scope => scope == parent ? capture : null);

    private bool TargetsCapturedGroup(ScopedOperation declaration, AuthorizationPath path)
    {
        var receiver = ScopedOrigin(declaration.With(HttpOperations.Receiver((IInvocationOperation)declaration.Operation)!));
        return TargetsBuilderGroup(receiver, path.Root) || path.Targets.Any(target => SelectsRegistration(receiver, target));
    }
}
