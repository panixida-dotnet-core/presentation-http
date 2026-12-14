using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    private const string AuthorizeRoute = "Authorize(route, Environment.TickCount > 0);";

    [Theory(DisplayName = "A caught synchronous fault may leave a registered route without authorization")]
    [InlineData("try { " + RegisterRoute + AuthorizeRoute + " } catch { }", true)]
    [InlineData("try { " + RegisterRoute + AuthorizeRoute + " } catch { return; }", true)]
    [InlineData("try { " + RegisterRoute + AuthorizeRoute + " } catch { throw; }", false)]
    [InlineData("try { " + RegisterRoute + AuthorizeRoute + " } catch when (false) { }", false)]
    [InlineData("try { " + RegisterRoute + AuthorizeRoute + " } catch when (Environment.TickCount > 0) { }", true)]
    [InlineData("try { " + RegisterRoute + AuthorizeRoute + " } catch (InvalidOperationException) { }", true)]
    [InlineData("try { " + RegisterRoute + AuthorizeRoute + " } catch (SystemException) { }", true)]
    [InlineData("try { " + RegisterRoute + AuthorizeRoute + " } catch (ArgumentException) { }", false)]
    [InlineData("try { " + RegisterRoute + AuthorizeRoute + " } catch (InvalidOperationException) { throw; } catch (Exception) { }", false)]
    [InlineData("try { " + RegisterRoute + AuthorizeRoute + " } catch (InvalidOperationException) when (false) { } catch (Exception) { }", true)]
    [InlineData("try { " + RegisterRoute + "Authorize(route, false); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "Forward(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "Recover(route); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeVariable(route, new InvalidOperationException()); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterValidation(route, true); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterValidation(route, false); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterValidation(route, Environment.TickCount > 0); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterValidation(route, true); } catch (ArgumentException) { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterRecovery(route); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterHandledValidation(route); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterAsyncCheck(route); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeBeforeValidation(route); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterUnreachableFault(route); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterParameterlessValidation(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterOrdinaryValidation(route, false); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterOrdinaryValidation(route, true); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterIterableValidation(route); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterRecursiveValidation(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterValidationCallback(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterValidationMethodGroup(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterOptionalValidation(route); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterConstruction(route, true); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterConstruction(route, false); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterConstruction(route, Environment.TickCount > 0); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterConstruction(route, true); } catch (ArgumentException) { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterConstructorRecovery(route); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterInheritedConstruction(route, true); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterInheritedConstruction(route, false); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "route.RequireAuthorization(); _ = new InheritedValidator(); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterRecursiveConstruction(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterGetter(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterIndexer(route, true); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterIndexer(route, false); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterPropertyAssignment(route); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterRefAssignment(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterPropertyDeconstruction(route); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterTupleRead(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterWriteOnlyAssignment(route); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterSetter(route, true); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterSetter(route, false); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterSetter(route, Environment.TickCount > 0); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterSetter(route, true); } catch (ArgumentException) { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterIndexerSetter(route, true, true); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterIndexerSetter(route, true, false); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterIndexerSetter(route, false, true); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterRecursiveSetter(route); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterCompoundSetter(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterIncrementSetter(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterDecrementSetter(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterCoalescingSetter(route, true); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterCoalescingSetter(route, false); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterComputedSetter(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterLocalWrites(route); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterDeconstructionSetter(route, true); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterDeconstructionSetter(route, false); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterDeconstructionSetter(route, Environment.TickCount > 0); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterNestedDeconstruction(route, true); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterNestedDeconstruction(route, false); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterUnknownDeconstruction(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterDeconstructionConversion(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterDeconstructionConversion(route); } catch (ArgumentException) { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeBeforeDeconstructionSetter(route); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterImplicitConversion(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterLiftedConversion(route, null); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterLiftedConversion(route, new ValidationToken()); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterExplicitNullableConversion(route, new ValidationToken()); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterNullableConversion(route, null); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterThrowingFilter(route, true); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterThrowingFilter(route, false); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterThrowingFilterWithoutFallback(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterExplicitConversion(route, true); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterExplicitConversion(route, false); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterExplicitConversion(route, Environment.TickCount > 0); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterRecursiveConversion(route); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "route.RequireAuthorization(); bool valid = new ValidationToken(); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterAddition(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterSubtraction(route, true); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterSubtraction(route, false); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterUnaryOperator(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterCompoundOperator(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterCompoundOutputConversion(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterCompoundInputConversion(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterCompoundOutputConversion(route); } catch (ArgumentException) { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterBoundInputConversion(route, false); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterBoundInputConversion(route, true); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterReassignedInputConversion(route, false); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterRepeatedInputConversion(route, false); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterJumpedInputConversion(route, false); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterPropertyInputConversion(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterBoundOutputConversion(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterIncrementOperator(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "route.RequireAuthorization(); _ = new ValidationToken() + 1; } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "_ = (ValidationToken?)null + 1; route.RequireAuthorization(); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "_ = new ValidationToken() + (int?)null; route.RequireAuthorization(); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "_ = new ValidationToken() + (int?)1; route.RequireAuthorization(); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "_ = !(ValidationToken?)null; route.RequireAuthorization(); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "_ = !(ValidationToken?)new ValidationToken(); route.RequireAuthorization(); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterEventSubscription(route, Fail); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterEventSubscription(route, Pass); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterEventRemoval(route, Fail); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterEventRemoval(route, Pass); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "route.RequireAuthorization(); ValidationRequested += Fail; } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterExceptionVariable(route, new InvalidOperationException(), true); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterSpecificException(route, new InvalidOperationException()); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterSpecificException(route, new ArgumentException()); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterPossibleFault(route, CreateException()); } catch (InvalidOperationException) { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterPossibleFault(route, new Exception()); } catch (InvalidOperationException) { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterPossibleFault(route, CreateArgumentException()); } catch (InvalidOperationException) { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterNullException(route); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterRethrow(route); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterSuspension(route).Wait(); } catch (AggregateException) { }", true)]
    [InlineData(RegisterRoute + AuthorizeRoute, false)]
    [InlineData("try { " + RegisterRoute + "if (Environment.TickCount > 0) throw new InvalidOperationException(); route.RequireAuthorization(); } catch { }", true)]
    [InlineData("try { if (Environment.TickCount > 0) throw new InvalidOperationException(); " + RegisterRoute + "route.RequireAuthorization(); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeInFinally(route); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "FailInFinally(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "FailBeforeFinally(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterCollectionBuilder(route); } catch (InvalidOperationException) { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterCollectionBuilder(route); } catch (ArgumentException) { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterValidCollection(route); } catch (InvalidOperationException) { }", false)]
    public async Task SynchronousAuthorizationFaults(string mapping, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                {{mapping}}
            }

            private static void Authorize(RouteHandlerBuilder route, bool fail)
            {
                if (fail) throw new InvalidOperationException();
                route.RequireAuthorization();
            }

            private static void Forward(RouteHandlerBuilder route) => {{AuthorizeRoute.TrimEnd(';')}};

            private static void Recover(RouteHandlerBuilder route)
            {
                try { if (Environment.TickCount > 0) throw new InvalidOperationException(); }
                catch (InvalidOperationException) { }
                route.RequireAuthorization();
            }

            private static void AuthorizeVariable(RouteHandlerBuilder route, Exception error)
            {
                try { if (Environment.TickCount > 0) throw error; }
                catch (ArgumentException) { }
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterValidation(RouteHandlerBuilder route, bool fail)
            {
                RelayValidation(route, fail);
                route.RequireAuthorization();
            }

            private static void RelayValidation(RouteHandlerBuilder route, bool fail) => Validate(route, fail);

            private static void Validate(RouteHandlerBuilder route, bool fail)
            {
                if (fail) throw new InvalidOperationException();
            }

            private static void AuthorizeAfterRecovery(RouteHandlerBuilder route)
            {
                try { Validate(route, true); }
                catch (InvalidOperationException) { }
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterHandledValidation(RouteHandlerBuilder route)
            {
                ValidateAndRecover(route);
                route.RequireAuthorization();
            }

            private static void ValidateAndRecover(RouteHandlerBuilder route)
            {
                try { Validate(route, true); }
                catch (InvalidOperationException) { }
            }

            private static void AuthorizeAfterAsyncCheck(RouteHandlerBuilder route)
            {
                _ = ValidateAsync(route);
                route.RequireAuthorization();
            }

            private static async Task ValidateAsync(RouteHandlerBuilder route)
            {
                await Task.CompletedTask;
                throw new InvalidOperationException();
            }

            private static void AuthorizeBeforeValidation(RouteHandlerBuilder route)
            {
                route.RequireAuthorization();
                Validate(route, true);
            }

            private static void AuthorizeAfterUnreachableFault(RouteHandlerBuilder route)
            {
                _ = new Action(() => throw new InvalidOperationException());
                if (false) Validate(route, true);
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterParameterlessValidation(RouteHandlerBuilder route)
            {
                ValidateParameterless();
                route.RequireAuthorization();
            }

            private static void ValidateParameterless() => throw new InvalidOperationException();

            private static void AuthorizeAfterOrdinaryValidation(RouteHandlerBuilder route, bool fail)
            {
                ValidateOrdinary(fail);
                route.RequireAuthorization();
            }

            private static void ValidateOrdinary(bool fail)
            {
                if (fail) throw new InvalidOperationException();
            }

            private static void AuthorizeAfterIterableValidation(RouteHandlerBuilder route)
            {
                _ = ValidateIterable();
                route.RequireAuthorization();
            }

            private static System.Collections.Generic.IEnumerable<int> ValidateIterable()
            {
                if (Environment.TickCount > 0) throw new InvalidOperationException();
                yield return 1;
            }

            private static void AuthorizeAfterRecursiveValidation(RouteHandlerBuilder route)
            {
                ValidateRecursively();
                route.RequireAuthorization();
            }

            private static void ValidateRecursively()
            {
                if (Environment.TickCount > 0) throw new InvalidOperationException();
                ValidateRecursively();
            }

            private static void AuthorizeAfterValidationCallback(RouteHandlerBuilder route)
            {
                ValidateCallback();
                route.RequireAuthorization();
            }

            private static void ValidateCallback()
            {
                Action validate = () => throw new InvalidOperationException();
                validate();
            }

            private static void AuthorizeAfterValidationMethodGroup(RouteHandlerBuilder route)
            {
                Action validate = ValidateParameterless;
                validate();
                route.RequireAuthorization();
            }

            private static readonly Action? s_optionalValidation = Environment.TickCount > 0 ? () => { } : null;

            private static void AuthorizeAfterOptionalValidation(RouteHandlerBuilder route)
            {
                s_optionalValidation?.Invoke();
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterConstruction(RouteHandlerBuilder route, bool fail)
            {
                _ = new Validator(fail);
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterConstructorRecovery(RouteHandlerBuilder route)
            {
                try { _ = new Validator(true); }
                catch (InvalidOperationException) { }
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterInheritedConstruction(RouteHandlerBuilder route, bool useDefault)
            {
                if (useDefault) _ = new InheritedValidator();
                else _ = new ExplicitValidator();
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterRecursiveConstruction(RouteHandlerBuilder route)
            {
                _ = new RecursiveValidator(false);
                route.RequireAuthorization();
            }

            private class Validator
            {
                public Validator(bool fail = true)
                {
                    if (fail) throw new InvalidOperationException();
                }
            }

            private sealed class InheritedValidator : Validator
            {
                public InheritedValidator() { }
            }

            private sealed class ExplicitValidator : Validator
            {
                public ExplicitValidator() : base(false) { }
            }

            private sealed class RecursiveValidator
            {
                public RecursiveValidator(bool fail)
                {
                    if (fail) throw new InvalidOperationException();
                    _ = new RecursiveValidator(true);
                }
            }

            private static bool Validation => throw new InvalidOperationException();

            private static int Writable
            {
                get => throw new InvalidOperationException();
                set { }
            }

            private static int WriteOnly
            {
                set { }
            }

            private static ref int RefValidation
            {
                get { throw new InvalidOperationException(); }
            }

            {{CollectionBuilderFixtures}}

            private static void AuthorizeAfterCollectionBuilder(RouteHandlerBuilder route)
            {
                FaultingCollection values = [1];
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterValidCollection(RouteHandlerBuilder route)
            {
                CompletedCollection values = [1];
                route.RequireAuthorization();
            }

            private static void AuthorizeInFinally(RouteHandlerBuilder route)
            {
                try
                {
                    throw new InvalidOperationException();
                }
                finally
                {
                    route.RequireAuthorization();
                }
            }

            private static void FailInFinally(RouteHandlerBuilder route)
            {
                try { }
                finally
                {
                    if (Environment.TickCount > 0) throw new InvalidOperationException();
                    route.RequireAuthorization();
                }
            }

            private static void FailBeforeFinally(RouteHandlerBuilder route)
            {
                if (Environment.TickCount > 0) throw new InvalidOperationException();
                try { }
                finally { route.RequireAuthorization(); }
            }

            private static void AuthorizeAfterGetter(RouteHandlerBuilder route)
            {
                _ = Validation;
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterIndexer(RouteHandlerBuilder route, bool fail)
            {
                _ = new ValidationOptions()[fail];
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterPropertyAssignment(RouteHandlerBuilder route)
            {
                Writable = 1;
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterRefAssignment(RouteHandlerBuilder route)
            {
                RefValidation = 1;
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterPropertyDeconstruction(RouteHandlerBuilder route)
            {
                (Writable, _) = (1, 2);
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterTupleRead(RouteHandlerBuilder route)
            {
                (_, _) = (Writable, 2);
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterWriteOnlyAssignment(RouteHandlerBuilder route)
            {
                WriteOnly = 1;
                route.RequireAuthorization();
            }

            private static bool ThrowingSetter
            {
                set
                {
                    if (value) throw new InvalidOperationException();
                }
            }

            private static void AuthorizeAfterSetter(RouteHandlerBuilder route, bool fail)
            {
                ThrowingSetter = fail;
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterIndexerSetter(RouteHandlerBuilder route, bool check, bool fail)
            {
                new ValidationOptions()[check] = fail;
                route.RequireAuthorization();
            }

            private static bool RecursiveSetter
            {
                set
                {
                    if (value) throw new InvalidOperationException();
                    if (Environment.TickCount > 0) RecursiveSetter = value;
                }
            }

            private static void AuthorizeAfterRecursiveSetter(RouteHandlerBuilder route)
            {
                RecursiveSetter = false;
                route.RequireAuthorization();
            }

            private static int Counter
            {
                get => 0;
                set => throw new InvalidOperationException();
            }

            private static Action? OptionalValidation
            {
                get => null;
                set => value?.Invoke();
            }

            private static bool ComputedValidation
            {
                get => true;
                set
                {
                    if (value) throw new InvalidOperationException();
                }
            }

            private static void AuthorizeAfterCompoundSetter(RouteHandlerBuilder route)
            {
                Counter += 1;
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterIncrementSetter(RouteHandlerBuilder route)
            {
                Counter++;
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterDecrementSetter(RouteHandlerBuilder route)
            {
                --Counter;
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterCoalescingSetter(RouteHandlerBuilder route, bool fail)
            {
                OptionalValidation ??= () =>
                {
                    if (fail) throw new InvalidOperationException();
                };
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterComputedSetter(RouteHandlerBuilder route)
            {
                ComputedValidation |= false;
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterLocalWrites(RouteHandlerBuilder route)
            {
                var count = 0;
                count += 1;
                count++;
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterDeconstructionSetter(RouteHandlerBuilder route, bool fail)
            {
                (ThrowingSetter, _) = (fail, 0);
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterNestedDeconstruction(RouteHandlerBuilder route, bool fail)
            {
                (_, (ThrowingSetter, _)) = (0, (fail, 0));
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterUnknownDeconstruction(RouteHandlerBuilder route)
            {
                (ThrowingSetter, _) = RuntimeValues;
                route.RequireAuthorization();
            }

            private static (bool Value, int Other) RuntimeValues => (Environment.TickCount > 0, 0);

            private static void AuthorizeBeforeDeconstructionSetter(RouteHandlerBuilder route)
            {
                (ThrowingSetter, _) = (true, route.RequireAuthorization());
            }

            private static void AuthorizeAfterImplicitConversion(RouteHandlerBuilder route)
            {
                bool valid = new ValidationToken();
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterExplicitConversion(RouteHandlerBuilder route, bool fail)
            {
                _ = (ValidationToken)fail;
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterRecursiveConversion(RouteHandlerBuilder route)
            {
                _ = (RecursiveToken)2;
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterAddition(RouteHandlerBuilder route)
            {
                _ = new ValidationToken() + 1;
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterSubtraction(RouteHandlerBuilder route, bool fail)
            {
                _ = fail - new ValidationToken();
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterUnaryOperator(RouteHandlerBuilder route)
            {
                _ = !new ValidationToken();
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterCompoundOperator(RouteHandlerBuilder route)
            {
                var validation = new ValidationToken();
                validation += 1;
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterIncrementOperator(RouteHandlerBuilder route)
            {
                var validation = new ValidationToken();
                validation++;
                route.RequireAuthorization();
            }

            private static event Action ValidationRequested
            {
                add => value();
                remove => value();
            }

            private static void AuthorizeAfterEventSubscription(RouteHandlerBuilder route, Action callback)
            {
                ValidationRequested += callback;
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterEventRemoval(RouteHandlerBuilder route, Action callback)
            {
                ValidationRequested -= callback;
                route.RequireAuthorization();
            }

            private static void Pass() { }

            private static void Fail() => throw new InvalidOperationException();

            private static void AuthorizeAfterExceptionVariable(RouteHandlerBuilder route, Exception error, bool fail)
            {
                try { if (fail) throw error; }
                catch (Exception) { }
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterSpecificException(RouteHandlerBuilder route, Exception error)
            {
                try { throw error; }
                catch (InvalidOperationException) { }
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterPossibleFault(RouteHandlerBuilder route, Exception error)
            {
                if (Environment.TickCount > 0) throw error;
                route.RequireAuthorization();
            }

            private static Exception CreateException() => new InvalidOperationException();

            private static ArgumentException CreateArgumentException() => new();

            private static void AuthorizeAfterNullException(RouteHandlerBuilder route)
            {
                try { throw null!; }
                catch (NullReferenceException) { }
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterRethrow(RouteHandlerBuilder route)
            {
                try
                {
                    try { throw new InvalidOperationException(); }
                    catch { throw; }
                }
                catch { }
                route.RequireAuthorization();
            }

            private static async Task AuthorizeAfterSuspension(RouteHandlerBuilder route)
            {
                await Task.Delay(1);
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterDeconstructionConversion(RouteHandlerBuilder route)
            {
                (bool valid, int code) = new ConvertibleValidator();
                route.RequireAuthorization();
            }

            private readonly struct ConvertibleValidator
            {
                public void Deconstruct(out ValidationToken valid, out int code)
                {
                    valid = new();
                    code = 0;
                }
            }

            private static void AuthorizeAfterCompoundOutputConversion(RouteHandlerBuilder route)
            {
                var token = new OutputToken();
                token += 1;
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterCompoundInputConversion(RouteHandlerBuilder route)
            {
                var token = new InputToken();
                token += 1;
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterBoundInputConversion(RouteHandlerBuilder route, bool fail)
            {
                var value = fail;
                value += new GuardedInput();
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterBoundOutputConversion(RouteHandlerBuilder route)
            {
                var token = new GuardedOutput();
                token += false;
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterReassignedInputConversion(RouteHandlerBuilder route, bool fail)
            {
                var value = fail;
                value = true;
                value += new GuardedInput();
                route.RequireAuthorization();
            }

            private static bool FailingInput
            {
                get => true;
                set { }
            }

            private static void AuthorizeAfterPropertyInputConversion(RouteHandlerBuilder route)
            {
                FailingInput += new GuardedInput();
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterRepeatedInputConversion(RouteHandlerBuilder route, bool fail)
            {
                var value = fail;
                for (var attempt = 0; attempt < 2; attempt++) { value += new GuardedInput(); }
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterJumpedInputConversion(RouteHandlerBuilder route, bool fail)
            {
                var value = fail;
            Retry:
                _ = 0;
                value += new GuardedInput();
                if (Environment.TickCount > 0) goto Retry;
                route.RequireAuthorization();
            }

            private readonly struct OutputToken
            {
                public static int operator +(OutputToken left, int right) => right;
                public static implicit operator OutputToken(int value) => throw new InvalidOperationException();
            }

            private readonly struct InputToken
            {
                public static implicit operator int(InputToken token) => throw new InvalidOperationException();
                public static implicit operator InputToken(int value) => new();
            }

            private readonly struct GuardedInput
            {
                public static GuardedInput operator +(GuardedInput left, GuardedInput right) => left;
                public static implicit operator GuardedInput(bool fail) => fail ? throw new InvalidOperationException() : new();
                public static implicit operator bool(GuardedInput token) => true;
            }

            private readonly struct GuardedOutput
            {
                public static bool operator +(GuardedOutput token, bool fail) => fail ? throw new ArgumentException() : true;
                public static implicit operator GuardedOutput(bool fail) => fail ? throw new InvalidOperationException() : new();
            }

            private static void AuthorizeAfterLiftedConversion(RouteHandlerBuilder route, ValidationToken? token)
            {
                bool? valid = token;
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterNullableConversion(RouteHandlerBuilder route, NullableValidationToken? token)
            {
                bool? valid = token;
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterExplicitNullableConversion(RouteHandlerBuilder route, ValidationToken? token)
            {
                _ = (bool)token;
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterThrowingFilter(RouteHandlerBuilder route, bool fail)
            {
                try { throw new InvalidOperationException(); }
                catch when (ThrowInFilter(fail)) { }
                catch { }
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterThrowingFilterWithoutFallback(RouteHandlerBuilder route)
            {
                try { throw new InvalidOperationException(); }
                catch when (ThrowInFilter(true)) { }
                route.RequireAuthorization();
            }

            private static bool ThrowInFilter(bool fail) => fail ? throw new ArgumentException() : false;

            private readonly struct NullableValidationToken
            {
                public static implicit operator bool(NullableValidationToken? token) => throw new InvalidOperationException();
            }

            private readonly struct ValidationToken
            {
                public static implicit operator bool(ValidationToken value) => throw new InvalidOperationException();

                public static explicit operator ValidationToken(bool fail) => fail ? throw new InvalidOperationException() : new();

                public static ValidationToken operator +(ValidationToken value, int increment) => throw new InvalidOperationException();

                public static ValidationToken operator -(bool fail, ValidationToken value) => fail ? throw new InvalidOperationException() : value;

                public static bool operator !(ValidationToken value) => throw new InvalidOperationException();

                public static ValidationToken operator ++(ValidationToken value) => throw new InvalidOperationException();
            }

            private readonly struct RecursiveToken
            {
                public static explicit operator RecursiveToken(int remaining) => remaining > 0 ? (RecursiveToken)(remaining - 1) : new();
            }

            private sealed class ValidationOptions
            {
                public bool this[bool fail]
                {
                    get
                    {
                        if (fail) throw new InvalidOperationException();
                        return false;
                    }
                    set
                    {
                        if (fail)
                        {
                            if (value) throw new InvalidOperationException();
                        }
                    }
                }
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : [], mapping);
    }
}
