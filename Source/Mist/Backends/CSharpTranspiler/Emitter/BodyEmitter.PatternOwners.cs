using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool MissesCopiedWidth(Expression condition)
    {
        if(!UnionSpecialization.SpecializeAll
            || condition is not IsPatternExpression { Scrutinee: var subject, Pattern: TypeTestPattern { NarrowedType: var tested } })
        {
            return false;
        }

        if(Unaliased(subject.Type) is ITupleType { ElementTypes: [SpreadType { Operand: TypeParameter { IsPack: true } held }] } whole
            && TypeNameEmitter.Closed(held) is LiftedType { Value: TypePackValue } && Unaliased(tested) is ITupleType)
        {
            // A value tuple is exactly one C# type, which the copy spells, and C# refuses a test against any other.
            return TypeNameEmitter.Emit(whole) != TypeNameEmitter.Emit(tested);
        }

        return (subject as TypeReferenceExpression)?.ReferencedType is TypeParameter { IsPack: true } pack
            && TypeNameEmitter.Closed(pack) is LiftedType { Value: TypePackValue closing }
            && Unaliased(tested) is ConstructedType sized && LengthErasure.ErasedLength(sized) is { } length
            && length != closing.Elements.Length;
    }

    private static void EmitIfOrOwning(IfStatement branch, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(MissesCopiedWidth(branch.Condition))
        {
            // The copy's closing fixes the width, so the branch written for another width is left out with the calls no copy answers.
            if(branch.ElseBranch is IfStatement next)
            {
                EmitIfOrOwning(next, writer, diagnostics);
            }
            else if(branch.ElseBranch is Block unmatchedWidth)
            {
                using(writer.Block())
                {
                    EmitBlock(unmatchedWidth, writer, diagnostics);
                }
            }

            return;
        }

        using var position = Evaluating(branch);
        EmitRenewed(branch, writer);
        EmitRefReplays(branch, writer);
        using var emitting = Emitting(branch);
        var bound = LifetimeLowering.Active.Bound(branch);
        if(bound.Count == 0)
        {
            EmitIf(branch, writer, diagnostics);
            return;
        }

        if(ReportsPatternSuspension(branch, bound.OfType<RelevantPatternLifetime>(), diagnostics))
        {
            return;
        }

        var guards = LifetimeLowering.OwedApart(branch.Condition) is null ? GuardChain.Split(branch.Condition) : [[branch.Condition]];
        if(branch.ElseBranch is { } outside && bound.All(LifetimeLowering.Active.EndsOnFailure)
            && bound.OfType<RelevantPatternLifetime>().Any(lifetime => RefStructs.Is(lifetime.Site.Binding.Type))
            && !blockingAwaits && ContainsAwait(outside))
        {
            var unmatched = TemporaryName();
            var end = TemporaryName();
            using(writer.Block())
            {
                using var scope = EnterPatternOwners(bound, writer);
                GuardChain.EmitSkips(guards, unmatched, writer, diagnostics);
                EmitBlock(branch.ThenBranch, writer, diagnostics);
                writer.WriteLine($"goto {end};");
            }

            writer.WriteLine($"{unmatched}:;");
            using(writer.Block())
            {
                EmitStatement(outside, writer, diagnostics);
            }

            writer.WriteLine($"{end}:;");
            return;
        }

        if(branch.ElseBranch is { } alternative && guards.Count == 1)
        {
            using(writer.Block())
            {
                using var scope = EnterPatternOwners(bound, writer, failing: true);
                using var apart = EvaluateApart(branch.Condition, writer, diagnostics, branch.ThenBranch, branch);
                using var hoisted = EmitHoisted(branch.Condition, writer, diagnostics);
                writer.Write("if (");
                EmitExpression(branch.Condition, writer, diagnostics);
                writer.Append(")");
                writer.AppendLine();
                using(writer.Block())
                {
                    EmitBlock(branch.ThenBranch, writer, diagnostics);
                }

                writer.WriteLine("else");
                using(writer.Block())
                {
                    scope?.EndFailed();
                    EmitStatement(alternative, writer, diagnostics);
                }
            }

            return;
        }

        if(branch.ElseBranch is { } otherwise)
        {
            var failed = TemporaryName();
            var end = TemporaryName();
            using(writer.Block())
            {
                using var scope = EnterPatternOwners(bound, writer, failing: true);
                GuardChain.EmitSkips(guards, failed, writer, diagnostics);
                using(writer.Block())
                {
                    EmitBlock(branch.ThenBranch, writer, diagnostics);
                }

                writer.WriteLine($"goto {end};");
                writer.WriteLine($"{failed}:;");
                scope?.EndFailed();
                using(writer.Block())
                {
                    EmitStatement(otherwise, writer, diagnostics);
                }

                writer.WriteLine($"{end}:;");
            }

            return;
        }

        using(writer.Block())
        {
            EmitWithPatternOwners(bound, () =>
            {
                using var apart = EvaluateApart(branch.Condition, writer, diagnostics, branch.ThenBranch, branch);
                GuardChain.EmitNested(guards, BinaryOperatorKind.LogicalAnd, writer, diagnostics, () => EmitBlock(branch.ThenBranch, writer, diagnostics));
            }, writer);
        }
    }

    private static void EmitWhileOrOwning(WhileStatement loop, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(LifetimeLowering.Active.Bound(loop).Count == 0)
        {
            EmitWhile(loop, writer, diagnostics);
            return;
        }

        writer.WriteLine("while (true)");
        using(writer.Block())
        {
            EmitPatternRound(loop, loop.Condition, loop.Body, () => EmitBlock(loop.Body, writer, diagnostics), writer, diagnostics);
        }
    }

    internal static void EmitPatternRound(object loop, Expression condition, Block loopBody, Action body, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        EmitRound(condition, loopBody, () => EmitWithPatternOwners(LifetimeLowering.Active.Bound(loop), () =>
        {
            GuardChain.EmitBreaks(GuardChain.Split(condition), writer, diagnostics);
            body();
        }, writer), writer);
    }

    private static void EmitWithPatternOwners(IReadOnlyList<PatternLifetime> owners, Action body, CSharpWriter writer)
    {
        using var scope = EnterPatternOwners(owners, writer);
        body();
    }

    private static PatternOwnerScope? EnterStatementPatterns(Statement statement, CSharpWriter writer)
    {
        return statement is ExpressionStatement or ReturnStatement or ForEachStatement
            ? EnterPatternOwners(LifetimeLowering.Active.Bound(statement), writer)
            : null;
    }

    private static PatternOwnerScope? EnterPatternOwners(IReadOnlyList<PatternLifetime> owners, CSharpWriter writer, bool failing = false)
    {
        if(owners.Count == 0)
        {
            return null;
        }

        var held = new List<(string? Flag, string Release)>();
        var failed = new List<(string Flag, string Release)>();
        var branch = failing ? owners[0].Site.Scope as IfStatement : null;
        foreach(var lifetime in owners)
        {
            if(lifetime.Site.Test is SwitchArm)
            {
                continue;
            }

            if(lifetime is PatternHandoff { Temporary: true } handoff)
            {
                var (temp, holding, type) = LifetimeLowering.Hold(handoff.Site.Scrutinee, writer);
                held.Add((holding, ending(temp, type)));
                failed.Add((holding, $"{holding} = false; {beforeElse(temp, type)}"));
            }

            var binding = lifetime.Site.Binding;
            writer.WriteLine($"{TypeNameEmitter.EmitInferable(binding.Type)} {LocalNames.Of(binding)} = default!;");
            var flag = LifetimeLowering.Flag(binding, owned: false, writer);
            if(flag is not null)
            {
                held.Add((flag, $"{flag} = false; {ending(LocalNames.Of(binding), binding.Type)}"));
                if(failing && LifetimeLowering.Active.EndsOnFailure(lifetime))
                {
                    failed.Add((flag, $"{flag} = false; {beforeElse(LocalNames.Of(binding), binding.Type)}"));
                }
            }
        }

        return held.Count == 0 ? null : new PatternOwnerScope(held, failed, writer);

        string ending(string name, IMistType type)
        {
            return owners[0].Site.Scope is Statement ? ReleasedAtScope(name, type) : Released(name, type);
        }

        string beforeElse(string name, IMistType type)
        {
            using var position = BeforeReading(branch?.ElseBranch is { } otherwise ? [otherwise] : []);
            return ending(name, type);
        }
    }

    private sealed class PatternOwnerScope : IDisposable
    {
        private readonly List<(string? Flag, string Release)> held;
        private readonly List<(string Flag, string Release)> failed;
        private readonly CSharpWriter writer;

        public PatternOwnerScope(List<(string? Flag, string Release)> held, List<(string Flag, string Release)> failed, CSharpWriter writer)
        {
            this.held = held;
            this.failed = failed;
            this.writer = writer;
            foreach(var _ in held)
            {
                writer.WriteLine("try");
                writer.WriteLine("{");
                writer.Indent();
            }
        }

        public void EndFailed()
        {
            foreach(var (flag, release) in failed)
            {
                EmitGuarded(flag, release, writer);
            }
        }

        public void Complete()
        {
            CompleteArmReleases(held, writer);
        }

        public void Dispose()
        {
            for(var i = held.Count - 1; i >= 0; i--)
            {
                writer.Dedent();
                writer.WriteLine("}");
                writer.WriteLine("finally");
                using(writer.Block())
                {
                    EmitGuarded(held[i].Flag, held[i].Release, writer);
                }
            }
        }
    }

    internal static bool OwnsPatterns(Expression body)
    {
        return LifetimeLowering.Active.Bound(body).Count > 0;
    }

    internal static void EmitLending(Expression body, CSharpWriter writer, DiagnosticBag diagnostics, Action emit)
    {
        List<(string?, string)> held = [.. LifetimeLowering.Lend(body, writer).Select(value => ((string?)value.Flag, Released(value.Temp, value.Type)))];
        EmitWrapped(held, 0, () => EmitApart(body, emit, writer, diagnostics), writer);
    }

    internal static void EmitOwnedSequenced(
        Expression body, string? lead, IMistType? slot, CSharpWriter writer, DiagnosticBag diagnostics, string? constructionReturn = null, bool lendsResult = false)
    {
        EmitOwning(body, writer, diagnostics,
            () => EmitSequenced(body, lead, writer, diagnostics, slot: slot, constructionReturn: constructionReturn, lendsResult: lendsResult));
    }

    internal static void EmitOwning(Expression body, CSharpWriter writer, DiagnosticBag diagnostics, Action emit)
    {
        EmitLending(body, writer, diagnostics, () => EmitWithPatternOwners(LifetimeLowering.Active.Bound(body), emit, writer));
    }

    internal static void EmitPatternIterator(Expression iterator, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        EmitWithPatternOwners(LifetimeLowering.Active.Bound(iterator),
            () => EmitApart(iterator, () => EmitSequenced(iterator, null, writer, diagnostics), writer, diagnostics), writer);
    }

    private static string? EmitPatternValue(
        object scope, Expression value, CSharpWriter writer, DiagnosticBag diagnostics, IMistType? slot = null)
    {
        if(LifetimeLowering.Active.Bound(scope) is not { Count: > 0 } owners)
        {
            return null;
        }

        var result = TemporaryName();
        writer.WriteLine($"{TypeNameEmitter.EmitInferable(slot ?? value.Type)} {result};");
        EmitWithPatternOwners(owners, () => EmitSequenced(value, $"{result} = ", writer, diagnostics, slot: slot), writer);
        return result;
    }

    private static void EmitPatternSequenced(
        object scope, Expression value, string lead, CSharpWriter writer, DiagnosticBag diagnostics, IMistType? slot = null)
    {
        if(EmitPatternValue(scope, value, writer, diagnostics, slot) is { } prepared)
        {
            writer.WriteLine($"{lead}{prepared};");
        }
        else
        {
            EmitSequenced(value, lead, writer, diagnostics, slot: slot);
        }
    }

    private static IDisposable? PreparePatternValue(
        object scope, Expression value, CSharpWriter writer, DiagnosticBag diagnostics, out string? prepared)
    {
        prepared = EmitPatternValue(scope, value, writer, diagnostics);
        return prepared is null ? EmitHoisted(value, writer, diagnostics) : null;
    }

    private static void EmitPreparedValue(Expression value, string? prepared, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(prepared is null)
        {
            EmitExpression(value, writer, diagnostics);
        }
        else
        {
            writer.Append(prepared);
        }
    }

    private static void HoldScrutinee(Expression scrutinee, List<(string? Flag, string Release)> held, CSharpWriter writer)
    {
        var (temp, flag, type) = LifetimeLowering.Hold(scrutinee, writer);
        held.Add((flag, Released(temp, type)));
    }

    private static void EmitPatternTest(IsPatternExpression test, CSharpWriter writer, DiagnosticBag diagnostics, SharedReads? afterSelection = null)
    {
        if(SharedReads.Plan([test.Pattern]) is { } reads)
        {
            using var sharing = reads.Enter();
            var selects = reads.HoldsRefStructs && test.Scrutinee is not LocalReferenceExpression && LifetimeLowering.Active.BindingAt(test) is null;
            var tested = reads.HoldsRefStructs && test.Scrutinee is LocalReferenceExpression ? Render(test.Scrutinee, diagnostics) : null;
            writer.Append(selects ? "" : $"({reads.Cells(tested)} && ");
            EmitPatternTest(test, writer, diagnostics, selects ? reads : null);
            writer.Append(selects ? "" : ")");
            return;
        }

        if(LifetimeLowering.Active.BindingAt(test) is { } lifetime)
        {
            EmitPatternMatch(test, lifetime, writer, diagnostics);
            return;
        }

        var bindings = LocationBindings(test.Pattern, test.Scrutinee, test, held: false,
            heldField: ReplaysHeldPatternLocation(test.Scrutinee)).ToArray();
        var located = BorrowsPatternReceiver(test.Pattern, test.Scrutinee.Type);
        var storage = bindings.Length == 0 && !located ? null : LocateTestedSource([test.Pattern], test.Scrutinee, diagnostics, bindings);
        BindPatternLocations(test.Pattern, test.Scrutinee, test, storage);
        if(storage is null && afterSelection is not null)
        {
            writer.Append($"({afterSelection.Cells(null)} && ");
            EmitIsPattern(test, test.Pattern, writer, diagnostics);
            writer.Append(")");
        }
        else if(storage is not null && BorrowsTested(test.Pattern, test.Scrutinee, storage))
        {
            var condition = RenderRepeatableTest(test, storage, bindings, diagnostics);
            var select = string.Join(" && ", new[] { storage.Selection, afterSelection?.Cells(storage.Location) }.OfType<string>());
            writer.Append(select.Length > 0 ? $"({select} && {condition})" : condition);
        }
        else if(storage?.Selection is { } selection)
        {
            writer.Append($"({selection} && {RenderPatternCondition(test.Pattern, storage.Location, diagnostics)})");
        }
        else if(storage is not null || !EmitOrderedStruct(test, writer, diagnostics))
        {
            EmitIsPattern(test, test.Pattern, writer, diagnostics);
        }
    }

    private static void EmitPatternMatch(IsPatternExpression test, PatternLifetime planned, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var (pattern, inverted) = MatchedPattern(test.Pattern, planned.Site.Pattern);
        var handoff = planned as PatternHandoff;
        var (head, tail) = handoff is null ? (pattern, []) : Conjoined(pattern, planned.Site.Pattern);
        var binding = planned.Site.Binding;
        var name = LocalNames.Of(binding);
        var captured = TemporaryName();
        var source = handoff is null
            ? LifetimeLowering.LentAt(test.Scrutinee)?.Flag
            : LifetimeLowering.FlagOf(handoff.Holder);
        LifetimeLowering.RequireRuntime();

        writer.Append(inverted ? "(!(" : "(");
        if(handoff is { Temporary: false } && source is not null && !EvaluatesHolder(test.Scrutinee, handoff.Holder))
        {
            writer.Append($"{source} && ");
        }

        using(LocalNames.RenamePatternBinding(binding, captured))
        {
            EmitIsPattern(test, head, writer, diagnostics);
        }

        writer.Append($" && {TypeNames.Of("MistOwnership")}.Bound({captured}, out {name})");
        if(source is not null)
        {
            writer.Append($" && !({source} = false)");
        }

        if(LifetimeLowering.FlagOf(binding) is { } flag)
        {
            writer.Append($" && ({flag} = true)");
        }

        foreach(var operand in tail)
        {
            writer.Append($" && {RenderPatternCondition(operand, name, diagnostics)}");
        }

        writer.Append(inverted ? "))" : ")");
    }

    /// <summary>
    /// A payload test over a fresh Result reads the payload of a temporary the test itself evaluates, so its holder
    /// flag is set by that evaluation and cannot guard it.
    /// </summary>
    internal static bool EvaluatesHolder(Expression scrutinee, object holder)
    {
        for(var operand = scrutinee; operand is not null; operand = ResultTransfers.Source(operand))
        {
            if(ReferenceEquals(operand, holder))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The plan makes the move at the moving operand of a conjunction, so the operands after it test the bound
    /// name, and a failure there leaves the value with the binding for the failed path to end.
    /// </summary>
    private static (Pattern Head, List<Pattern> Tail) Conjoined(Pattern pattern, Pattern moving)
    {
        if(pattern is not ConjunctionPattern conjunction)
        {
            return (pattern, []);
        }

        var operands = conjunction.Operands.ToList();
        var at = operands.FindIndex(operand => ReferenceEquals(operand, moving));
        if(at < 0)
        {
            return (pattern, []);
        }

        var head = at == 0 ? moving : new ConjunctionPattern(conjunction.Node, moving.NarrowedType, operands.GetRange(0, at + 1));
        return (head, operands.GetRange(at + 1, operands.Count - at - 1));
    }

    private static (Pattern Pattern, bool Inverted) MatchedPattern(Pattern written, Pattern matched)
    {
        var inverted = false;
        while(written is NegatedPattern negated && !ReferenceEquals(written, matched))
        {
            written = negated.Operand;
            inverted = !inverted;
        }

        return (written, inverted);
    }

    internal static bool SwitchOwns(SwitchExpression choice)
    {
        var plan = LifetimeLowering.Active;
        return SwitchNeedsHandoff(choice) || choice.Arms.Any(arm => plan.Bound(arm).Count > 0);
    }

    internal static void EmitSequentialArms(
        SwitchExpression choice, Action<SwitchArm, Action?> result, CSharpWriter writer, DiagnosticBag diagnostics,
        Func<Expression, bool>? splitGuard = null, Action<Expression, Action, Action>? emitGuard = null)
    {
        var plan = LifetimeLowering.Active;
        var held = new List<(string? Flag, string Release)>();
        var owner = plan.SwitchFieldOwner(choice);
        var holder = owner is null ? null : TemporaryName();
        if(owner is not null)
        {
            EmitSequenced(owner, $"{TypeNameEmitter.EmitInferable(owner.Type)} {holder} = ", writer, diagnostics, slot: owner.Type);
            if(DropInsertion.Releases(owner.Type))
            {
                held.Add((null, Released(holder!, owner.Type)));
            }
        }
        else if(plan.HoldsScrutinee(choice) || choice.Arms.SelectMany(plan.Bound).OfType<PatternHandoff>().Any(handoff => handoff.Temporary && ReferenceEquals(handoff.Site.Scrutinee, choice.Scrutinee)))
        {
            HoldScrutinee(choice.Scrutinee, held, writer);
        }
        else
        {
            HoldSelectedLeaves(choice, held, writer);
        }

        var arms = PackTuplePatterns.Reached(choice).ToList();
        var pending = PendingPatternReleases.Declare(arms, plan, writer);
        var done = TemporaryName();
        EmitWrapped([.. held, .. pending?.Cleanup ?? []], 0, () =>
        {
            using var storageOwner = new UnitHoisting.Hoisting([], []);
            if(owner is not null)
            {
                storageOwner.Bind(owner, holder!, isLocation: true);
            }

            using var selected = PrepareHeldSelection(choice, writer, diagnostics, out var located);
            var storage = located ?? SwitchPatternStorage(choice, diagnostics, CopiesScrutinee(choice, native: false), TestsReceiverItself);
            var scrutinee = EmitSwitchStorage(choice, storage, writer, diagnostics);
            // A guard can refill the source while the switch still holds the original scrutinee.
            var available = arms.Count(arm => plan.Taken(arm) is not null) > 1 ? TemporaryName() : null;
            if(available is not null)
            {
                writer.WriteLine($"var {available} = true;");
            }

            var observed = storage is null && !SwitchNeedsHandoff(choice) &&
                (HasSwitchGuardBindings(arms) || (TypeNameEmitter.IsReferenceKind(choice.Scrutinee.Type)
                    && arms.Any(arm => plan.BindingAt(arm) is RelevantPatternLifetime)))
                ? ObserveSequentialArms(choice, arms, writer) : null;
            if(storage is not null && !SwitchNeedsHandoff(choice) && ObserveRepeatedReads(choice, storage) is var (repeated, tests))
            {
                repeated.Declare(writer);
                observed = tests;
            }

            var values = splitGuard is not null && storage is null && available is null ? MatchedValues.Scalar(choice.Scrutinee.Type) : null;
            emitFrom(0, null);

            void emitFrom(int first, object? possible)
            {
                for(var index = first; index < arms.Count; index++)
                {
                    var arm = arms[index];
                    var next = index + 1;
                    var admitted = values?.Read(arm.Pattern);
                    var matched = possible is not null && admitted is not null ? values!.And(possible, admitted) : admitted ?? possible;
                    if(matched is not null && values!.IsEmpty(matched))
                    {
                        continue;
                    }

                    var branching = arm.Guard is { } guard && splitGuard?.Invoke(guard) == true ? emitGuard : null;
                    var observation = observed?.GetValueOrDefault(arm);
                    EmitSequentialArm(arm, choice, storage, scrutinee, available, done, pending, result, observation,
                        held, branching, () => emitFrom(next, matched ?? possible), writer, diagnostics);
                    if(possible is not null && arm.Guard is null && admitted is not null && values!.Not(admitted) is { } missed)
                    {
                        possible = values.And(possible, missed) ?? possible;
                    }
                }

                writer.WriteLine($"throw new {TypeNames.Of("System.Runtime.CompilerServices.SwitchExpressionException")}();");
            }
        }, writer);
        writer.WriteLine($"{done}:;");
    }

    private static void EmitSequentialArm(
        SwitchArm arm, SwitchExpression choice, PatternStorage? storage, string scrutinee, string? available, string done,
        PendingPatternReleases? pending, Action<SwitchArm, Action?> result, SwitchObservations.Decision? observation, List<(string? Flag, string Release)> switchHeld,
        Action<Expression, Action, Action>? emitGuard, Action remaining, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var lifetime = LifetimeLowering.Active.BindingAt(arm);
        var handoff = lifetime as PatternHandoff;
        var source = handoff is null ? null : LifetimeLowering.FlagOf(handoff.Holder);
        using var live = OpenPatternGate(source, handoff is null ? null : available, writer);
        var testSubject = observation is not null || arm.Pattern is CatchAllPattern { Binding: null } ? "true" : scrutinee;
        writer.WriteLine($"switch ({testSubject})");
        using(writer.Block())
        {
            writer.Write("case ");
            if(observation is not null)
            {
                BindPatternLocations(arm.Pattern, choice.Scrutinee, arm, storage);
                writer.Append($"var _ when {SwitchObservations.Render(observation, scrutinee, diagnostics)}");
            }
            else
            {
                EmitArmTest(arm, choice, storage, writer, diagnostics, includeGuard: false, alone: true);
            }

            writer.Append(":");
            writer.AppendLine();

            using(writer.Block())
            {
                var held = new List<(string? Flag, string Release)>();
                string? bindingFlag = null;
                string? relevantFlag = null;
                if(lifetime is RelevantPatternLifetime relevant)
                {
                    pending?.Supersede(writer);
                    var binding = relevant.Site.Binding;
                    if(LifetimeLowering.LentAt(choice.Scrutinee) is { } stored)
                    {
                        writer.WriteLine($"{stored.Flag} = false;");
                    }

                    relevantFlag = TemporaryName();
                    writer.WriteLine($"bool {relevantFlag} = true;");
                    held.Add((relevantFlag, Released(LocalNames.Of(binding), binding.Type)));
                }
                else if(handoff is not null)
                {
                    var binding = handoff.Site.Binding;
                    if(available is not null)
                    {
                        writer.WriteLine($"{available} = false;");
                    }

                    if(source is not null)
                    {
                        writer.WriteLine($"{source} = false;");
                    }

                    bindingFlag = LifetimeLowering.Flag(binding, owned: true, writer);
                    if(bindingFlag is not null)
                    {
                        held.Add((bindingFlag, Released(LocalNames.Of(binding), binding.Type)));
                    }
                }

                EmitWrapped(held, 0, () =>
                {
                    if(arm.Guard is { } guard)
                    {
                        if(PatternBindings.IndependentFallback(choice, arm))
                        {
                            pending?.End(writer);
                        }

                        if(storage is { HeldField: true })
                        {
                            BindHeldPatternReborrows(arm, diagnostics);
                        }

                        if(emitGuard is not null)
                        {
                            using var owners = EnterPatternOwners(LifetimeLowering.Active.Bound(arm), writer);
                            emitGuard(guard, () => matched(() => owners?.Complete()), () =>
                            {
                                restore();
                                owners?.Complete();
                                CompleteArmReleases(held, writer);
                                remaining();
                            });
                            return;
                        }
                    }

                    EmitSwitchGuardScopes(arm, (group, next) =>
                    {
                        GuardChain.EmitBreaks([group], writer, diagnostics, restore);
                        next();
                    }, matched, writer, diagnostics);

                    void matched(Action completeOwners)
                    {
                        if(lifetime is not RelevantPatternLifetime)
                        {
                            pending?.End(writer);
                        }

                        EmitEndingUnyieldedLeaves(choice, arm, endLeaves =>
                        {
                            result(arm, () =>
                            {
                                completeOwners();
                                CompleteArmReleases(held, writer);
                                CompleteArmReleases(switchHeld, writer);
                                endLeaves();
                            });
                            writer.WriteLine($"goto {done};");
                        }, writer);
                    }

                    void restore()
                    {
                        EndSelectedLeaves(choice, arm, switchHeld, writer);
                        if(relevantFlag is not null && pending?.For(arm) is not null)
                        {
                            pending.Defer(arm, writer);
                            writer.WriteLine($"{relevantFlag} = false;");
                        }

                        if(handoff is { Site.ResumesOnFailure: true } && bindingFlag is not null
                            && LifetimeLowering.LentAt(choice.Scrutinee) is { } stored)
                        {
                            ReturnToSwitch(handoff, choice, stored, scrutinee, available, bindingFlag, writer);
                        }
                    }
                }, writer);
            }
        }
    }

    private static void ReturnToSwitch(
        PatternHandoff handoff, SwitchExpression choice, (string Temp, string Flag) stored, string scrutinee,
        string? available, string bindingFlag, CSharpWriter writer)
    {
        writer.WriteLine($"if ({bindingFlag})");
        using(writer.Block())
        {
            var binding = handoff.Site.Binding;
            var name = LocalNames.Of(binding);
            var type = choice.Scrutinee.Type;
            var returned = UnionEntry.Factory(binding.Type, type) is { } factory
                ? $"{factory}({name})"
                : $"({TypeNameEmitter.Emit(type)}){name}";

            var destination = scrutinee == stored.Temp ? stored.Temp : $"{scrutinee} = {stored.Temp}";
            writer.WriteLine($"{destination} = {returned};");
            writer.WriteLine($"{stored.Flag} = true;");
            if(available is not null)
            {
                writer.WriteLine($"{available} = true;");
            }

            writer.WriteLine($"{bindingFlag} = false;");
        }
    }

    private static CSharpWriter.BlockScope? OpenPatternGate(string? source, string? available, CSharpWriter writer)
    {
        if((source ?? available) is not { } live)
        {
            return null;
        }

        var condition = source is not null && available is not null ? $"{source} && {available}" : live;
        writer.WriteLine($"if ({condition})");
        return writer.Block();
    }
}