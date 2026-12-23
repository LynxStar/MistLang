using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static bool HasInitializerCapturePrelude(Expression value)
    {
        return sequenced?.Contains(value) != true && !Leading(value, includeConsumed: true).IsEmpty;
    }

    private sealed class InitializerPaths(IReadOnlyList<Expression> receivers, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        private readonly HashSet<Expression> pending = new(receivers, ReferenceEqualityComparer.Instance);

        public void Emit(Expression value, bool location, bool readOnly, Action finish)
        {
            if(!UnitHoisting.ReachesInitializerReceiver(value, pending))
            {
                finish();
                return;
            }

            using var prefix = EmitHoisted(UnitHoisting.BeforeInitializerReceivers(value, pending, out var cut, location, readOnly), writer, diagnostics);
            if(cut is null)
            {
                EmitInitializerCleanup(receivers.Where(receiver => UnitHoisting.Substitution(receiver) is null).ToList(), finish, writer);
                return;
            }

            void resume()
            {
                Emit(value, location, readOnly, finish);
            }

            switch(cut.Kind)
            {
                case UnitHoisting.InitializerCutKind.Acquire:
                    Acquire(cut.Expression, resume);
                    break;
                case UnitHoisting.InitializerCutKind.Branch:
                    EmitBranch(cut, resume);
                    break;
                case UnitHoisting.InitializerCutKind.Captures:
                    EmitCapturePrelude(cut.Expression, resume);
                    break;
            }
        }

        private void EmitCapturePrelude(Expression owner, Action next)
        {
            var sequence = Leading(owner, includeConsumed: true);
            emitStep(0);

            void emitStep(int index)
            {
                for(; index < sequence.Steps.Count; index++)
                {
                    var step = sequence.Steps[index];
                    if(step.Capture is { } capture)
                    {
                        Emit(capture.Initializer, false, false, () =>
                        {
                            using var saved = step.SaveValue ? SaveCapture(capture, writer, diagnostics) : null;
                            if(saved is null)
                            {
                                EvaluateCapture(capture, writer, diagnostics);
                            }

                            emitStep(index + 1);
                        });
                        return;
                    }

                    if(step.Part is { } part && Binds(part, step.SaveValue))
                    {
                        Emit(part, false, false, () =>
                        {
                            var name = TemporaryName();
                            EmitSequenced(part, $"{TypeNameEmitter.EmitInferable(part.Type)} {name} = ", writer, diagnostics);
                            using var replacement = new UnitHoisting.Hoisting([], []);
                            replacement.Bind(part, name);
                            emitStep(index + 1);
                        });
                        return;
                    }
                }

                using var owners = new Sequenced(sequence);
                next();
            }
        }

        private void Acquire(Expression receiver, Action next)
        {
            var temp = TemporaryName();
            var type = TypeNameEmitter.EmitInferable(receiver.Type);
            EmitSequenced(receiver, $"{type} {temp} = ", writer, diagnostics);
            using var replacement = new UnitHoisting.Hoisting([], []);
            replacement.Bind(receiver, temp, isLocation: true);
            EmitWrapped([(null, Released(temp, receiver.Type))], 0, next, writer);
        }

        // Keep the rest of the initializer inside cleanup on the paths that acquire a receiver.
        private void EmitBranch(UnitHoisting.InitializerCut branch, Action next)
        {
            switch(branch.Expression)
            {
                case SwitchExpression choice:
                    using(EmitHoistedScrutinee(choice, writer, diagnostics))
                    {
                        ConditionalLowering.EmitArms(choice,
                            (arm, complete) => EmitSelected(arm.Result, branch, next, complete), writer, diagnostics,
                            guard => UnitHoisting.ReachesInitializerReceiver(guard, pending), EmitTest);
                    }

                    break;
                case CoalesceExpression coalesce:
                    EmitCoalesced(coalesce, branch, next);
                    break;
                case InvocationExpression call:
                    EmitConditionalCall(call, branch, next);
                    break;
                case NewExpression creation:
                    EmitConstruction(creation, branch, next);
                    break;
                case BinaryExpression chain:
                    EmitTest(chain, () => Continue(branch, "true", next), () => Continue(branch, "false", next));
                    break;
            }
        }

        private void EmitConditionalCall(InvocationExpression call, UnitHoisting.InitializerCut branch, Action next)
        {
            var receiver = ((MemberAccessExpression)call.Receiver).Receiver;
            using var hoisted = EmitHoisted(receiver, writer, diagnostics);
            using var location = BindPresentCall(call, LendsConditionalReceiver(call), diagnostics, out var present, out var test, resume: null, out _);
            writer.WriteLine($"if ({test})");
            using(writer.Block())
            {
                EmitSelected(present, branch, next);
            }

            writer.WriteLine("else");
            using(writer.Block())
            {
                Continue(branch, $"default({TypeNameEmitter.Emit(call.Type)})", next);
            }
        }

        private void EmitConstruction(NewExpression creation, UnitHoisting.InitializerCut branch, Action next)
        {
            var target = TemporaryName();
            using var arguments = EmitHoisted(UnitHoisting.Plan(creation.Arguments, creation.Constructor?.ParametersList, creation.EmptySpreads), writer, diagnostics);
            var construction = BeginSequencedInitializer(creation, target, writer, diagnostics, useInitializerAccessor: false);
            var ends = pending.Contains(creation);
            var flag = LocalLifetimes.IsTracked(creation.Type) && InitializerExits.FollowArguments(creation) ? TemporaryName() : null;
            if(flag is not null)
            {
                writer.WriteLine($"var {flag} = true;");
                EmitWrapped([(flag, release())], 0, () => emitEntry(0), writer);
            }
            else
            {
                emitEntry(0);
            }

            string release()
            {
                return DropInsertion.EndChain(target, creation.Type, blockingAwaits, construction is null ? null : $"{construction}.ReturnConstructed");
            }

            void finish()
            {
                var made = target;
                if(flag is not null && !ends)
                {
                    LifetimeLowering.RequireRuntime();
                    made = $"{TypeNames.Of("MistOwnership")}.Handed({target}, ref {flag})";
                }

                Continue(branch, made, next, construction: SequencedInitializerConstruction(made, construction));
            }

            void emitEntry(int index)
            {
                if(index == creation.Initializer.Count)
                {
                    if(!ends)
                    {
                        finish();
                        return;
                    }

                    if(flag is not null)
                    {
                        writer.WriteLine($"{flag} = false;");
                    }

                    EmitWrapped([(null, release())], 0, finish, writer);
                    return;
                }

                var entry = creation.Initializer[index];
                Emit(entry.Value, false, false, () =>
                {
                    EmitSequencedInitializerEntry(creation, entry, target, construction, writer, diagnostics, reflectInit: true);
                    emitEntry(index + 1);
                });
            }
        }

        private void EmitTest(Expression test, Action success, Action failure)
        {
            if(UnitHoisting.Substitution(test) is null && test is BinaryExpression chain)
            {
                if(chain.OperatorKind == BinaryOperatorKind.LogicalAnd)
                {
                    EmitTest(chain.Left, () => EmitTest(chain.Right, success, failure), failure);
                    return;
                }

                if(chain.OperatorKind == BinaryOperatorKind.LogicalOr)
                {
                    EmitTest(chain.Left, success, () => EmitTest(chain.Right, success, failure));
                    return;
                }
            }

            Emit(test, false, false, () =>
            {
                using var hoisted = EmitHoisted(test, writer, diagnostics);
                writer.WriteLine($"if ({Render(test, diagnostics)})");
                using(writer.Block())
                {
                    success();
                }

                writer.WriteLine("else");
                using(writer.Block())
                {
                    failure();
                }
            });
        }

        private void EmitCoalesced(CoalesceExpression value, UnitHoisting.InitializerCut branch, Action next)
        {
            using var hoisted = EmitHoisted(UnitHoisting.Plan(value.Left, location: branch.Location, readOnly: branch.ReadOnly), writer, diagnostics);
            var present = TemporaryName();
            var state = CarriesConstruction(branch) ? TemporaryName() : null;
            writer.Write("if (");
            if(branch.Location)
            {
                present = EmitPresentLocation(value, writer, diagnostics, branch.ReadOnly);
            }
            else if(state is not null)
            {
                EmitConstructionCoalesceTest(value.Left, present, state, writer, diagnostics);
            }
            else
            {
                EmitCoalesceTest(value.Left, present, writer, diagnostics);
            }

            writer.Append(")");
            writer.AppendLine();
            using(writer.Block())
            {
                var release = DeclareSelectedRelease(branch);
                if(release is not null)
                {
                    ConditionalLowering.AssignSelectedRelease(value.Left, release, writer);
                }

                var result = present;
                if(state is not null)
                {
                    result = TemporaryName();
                    writer.Write($"var {result} = ");
                    EmitConstructionPresent(value, present, state, writer);
                    writer.Append(";");
                    writer.AppendLine();
                }
                else if(!branch.Location)
                {
                    result = TemporaryName();
                    writer.WriteLine($"var {result} = {CoalescedPresent(value, present)};");
                }

                ContinueSelected(branch, result, next, release, state is not null);
            }

            writer.WriteLine("else");
            using(writer.Block())
            {
                EmitSelected(value.Right, branch, next);
            }
        }

        private void EmitSelected(Expression selected, UnitHoisting.InitializerCut branch, Action next, Action? complete = null)
        {
            Emit(selected, branch.Location, branch.ReadOnly, () =>
            {
                var result = TemporaryName();
                var type = TypeNameEmitter.EmitInferable(branch.Expression.Type);
                var paired = CarriesConstruction(branch);
                var release = DeclareSelectedRelease(branch);
                if(branch.Location)
                {
                    var keyword = RefKeywords.For(true, branch.ReadOnly);
                    EmitSequencedLocation(selected, $"scoped {keyword}{type} {result} = ref ", writer, diagnostics, branch.ReadOnly);
                }
                else
                {
                    var declaration = paired ? $"({type} Value, {ConstructionLowering.Runtime()}.State Constructed)" : type;
                    EmitSequenced(selected, $"{declaration} {result} = ", writer, diagnostics, slot: branch.Expression.Type,
                        selectedRelease: release, constructionValue: paired);
                }

                complete?.Invoke();
                ContinueSelected(branch, result, next, release, paired);
            });
        }

        private static bool CarriesConstruction(UnitHoisting.InitializerCut branch)
        {
            return !branch.Location && ConstructionLowering.Carries(TypeNameEmitter.Closed(branch.Expression.Type));
        }

        private static void ContinueSelected(UnitHoisting.InitializerCut branch, string result, Action next, string? release, bool paired)
        {
            Continue(branch, paired ? $"{result}.Value" : result, next, release, paired ? result : null);
        }

        private string? DeclareSelectedRelease(UnitHoisting.InitializerCut branch)
        {
            if(branch.Location || LifetimeLowering.Active.ReleaseOfSelection(branch.Expression) != SelectedRelease.Conditional)
            {
                return null;
            }

            var release = TemporaryName();
            writer.WriteLine($"bool {release};");
            return release;
        }

        private static void Continue(
            UnitHoisting.InitializerCut branch, string result, Action next, string? release = null, string? construction = null)
        {
            using var replacement = new UnitHoisting.Hoisting([], []);
            replacement.Bind(branch.Expression, result, isLocation: branch.Location, selectedRelease: release, construction: construction);
            next();
        }
    }
}