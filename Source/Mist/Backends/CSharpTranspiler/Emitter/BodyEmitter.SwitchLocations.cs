using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitSwitchLocation(SwitchExpression selection, CSharpWriter writer, DiagnosticBag diagnostics, bool readOnly)
    {
        LifetimeLowering.RequireRuntime();
        EmitLocationSelection(selection, writer, diagnostics, byRef: true,
            arm => EmitLocation(arm.Result, writer, diagnostics, readOnly));
    }

    internal static bool SwitchPreparesScrutinee(SwitchExpression choice)
    {
        var plan = LifetimeLowering.Active;
        return plan.HeldLeaves(choice).Count + plan.LentLeaves(choice).Count > 0;
    }

    private static UnitHoisting.Hoisting? EmitHoistedScrutinee(SwitchExpression choice, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        return SwitchPreparesScrutinee(choice) ? null : EmitHoisted(choice.Scrutinee, writer, diagnostics);
    }

    /// <summary>
    /// A selection with held leaves is evaluated here and not ahead of its switch, because the temporaries that
    /// hold the leaves are declared only as the switch begins.
    /// </summary>
    private static UnitHoisting.Hoisting? PrepareHeldSelection(SwitchExpression choice, CSharpWriter writer, DiagnosticBag diagnostics, out PatternStorage? storage)
    {
        storage = null;
        if(!SwitchPreparesScrutinee(choice))
        {
            return null;
        }

        if(LeavesOutliveSelection(choice.Scrutinee)
            && choice.Arms.Any(arm => LocationBindings(arm.Pattern, choice.Scrutinee, arm, held: false).Any()))
        {
            var (selected, isBorrow) = PrepareSelectedLocation(choice.Scrutinee, writer, diagnostics, choice);
            storage = isBorrow ? new PatternStorage($"{selected}.Value", Loan: selected) : new PatternStorage(selected);
            return null;
        }

        return EmitHoisted(choice.Scrutinee, writer, diagnostics);
    }

    private static bool LeavesOutliveSelection(Expression source)
    {
        return LocationOperand(source) switch
        {
            SwitchExpression choice => (LifetimeLowering.Active.LentLeaves(choice).Count > 0 && LeavesOutliveSelection(choice.Scrutinee)) is var located
                && choice.Arms.All(arm => BindingsOutliveSelection(choice, arm, located) && LeavesOutliveSelection(arm.Result)),
            CoalesceExpression coalesce => LeavesOutliveSelection(coalesce.Left) && LeavesOutliveSelection(coalesce.Right),
            _ => true,
        };
    }

    private static void EmitLocationSelection(SwitchExpression selection, CSharpWriter writer, DiagnosticBag diagnostics,
        bool byRef, Action<SwitchArm> emitResult)
    {
        using var viewed = ThroughBound(selection.Scrutinee, selection.Arms.Select(arm => arm.Pattern));
        var copied = CopiesScrutinee(selection, native: false);
        var storage = SwitchPatternStorage(selection, diagnostics, copied);
        var copies = TestsCopyOfLocation(selection, storage, copied);
        var live = storage?.Selection is not null || RetestsLocation(selection, storage)
            || (storage is not null && !copies && selection.Arms.Any(arm => BorrowsPatternReceiver(arm.Pattern, selection.Scrutinee.Type)));
        var subject = live ? storage!.Location : TemporaryName();
        var arms = PackTuplePatterns.Reached(selection).ToArray();
        var testsEachArm = live && (!SplitsPatterns || TestsEachArm(selection, copied));
        if(!testsEachArm && SelectionBindings(selection, arms, storage) is { } carried)
        {
            writer.Append("(");
            EmitObservedSelection(selection, arms, carried, subject, writer, diagnostics);
            writer.Append(" && ");
            for(var i = 0; i < arms.Length; i++)
            {
                using var results = LocalNames.RenamePatternBindings(carried[i].Bindings);
                foreach(var (test, lent) in GuardLocations(arms[i].Guard).Where(guard => GuardLender(guard.Test) is { RequiresSelection: false }))
                {
                    BindPatternLocations(test.Pattern, test.Scrutinee, test, LocatePatternSource(test.Scrutinee, diagnostics, lent));
                }

                writer.Append($"{(i == 0 ? "" : "(")}{subject} == {i}{(byRef ? " ? ref " : " ? ")}");
                emitResult(arms[i]);
                writer.Append(byRef ? " : ref " : " : ");
            }

            EmitNoMatchingLocation(selection, arms.Length, writer, byRef);
            return;
        }

        storage = copies ? storage! with { Copy = subject } : storage;
        var (_, _, copyOptional, retainOptional) = SwitchPatternReceiver(selection);
        var observed = ObserveArmTests(selection, arms, storage, live ? HeldType(selection, storage) : selection.Scrutinee.Type);

        for(var i = 0; i < arms.Length; i++)
        {
            var arm = arms[i];
            using var names = LocalNames.RenamePattern(arm.Pattern);
            writer.Append("(");
            if(i == 0 && storage?.Selection is { } select)
            {
                writer.Append($"{select} && ");
            }
            else if(i == 0 && !live)
            {
                EmitScrutinee(selection.Scrutinee, RelationalPrecedence + 1, writer, diagnostics, copyOptional: copyOptional, retainOptional: retainOptional,
                    tested: arms.Select(each => each.Pattern));
                writer.Append($" is var {subject} && ");
            }

            if(observed is not null)
            {
                BindPatternLocations(arm.Pattern, selection.Scrutinee, arm, storage, LifetimeLowering.Active.HoldsScrutinee(selection));
                writer.Append(i == 0 ? $"{observed.Value.Reads.Declarations(subject)} && " : "");
                writer.Append(SwitchObservations.Render(observed.Value.Tests[i], subject, diagnostics));
                if(arm.Guard is { } guard)
                {
                    EmitSwitchGuard(guard, " && ", writer, diagnostics);
                }
            }
            else
            {
                writer.Append($"{subject} is ");
                EmitArmTest(arm, selection, storage, writer, diagnostics, guardLead: " && ");
            }

            writer.Append(byRef ? " ? ref " : " ? ");
            emitResult(arm);
            writer.Append(byRef ? " : ref " : " : ");
        }

        EmitNoMatchingLocation(selection, arms.Length, writer, byRef);
    }

    private sealed record CarriedArm((LocalVariable Local, string Name)[] Bindings, (Expression Source, string Type, string Name)[] Roots);

    private static void EmitNoMatchingLocation(SwitchExpression selection, int arms, CSharpWriter writer, bool byRef)
    {
        writer.Append(byRef
            ? $"{TypeNames.Of("MistOwnership")}.NoMatchingLocation<{TypeNameEmitter.EmitInferable(selection.Type)}>()"
            : $"throw new {TypeNames.Of("System.Runtime.CompilerServices.SwitchExpressionException")}()");
        writer.Append(new string(')', arms));
    }

    /// <summary>
    /// One native switch numbers the arm to take, because C# remembers a member's value between the arms of a
    /// switch and not between separate tests. A binding's scope ends with its native arm, so the ones a result
    /// reads are copied out.
    /// </summary>
    private static void EmitObservedSelection(SwitchExpression selection, SwitchArm[] arms, CarriedArm[] carried,
        string selected, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        foreach(var (type, name) in carried.SelectMany(arm => arm.Bindings.Select(binding => (TypeNameEmitter.EmitInferable(binding.Local.Type), binding.Name))
            .Concat(arm.Roots.Select(root => (root.Type, root.Name)))))
        {
            writer.Append($"default({type}) is var {name} && ");
        }

        var storage = EmitSwitchSubject(selection, SwitchPrecedence + 1, writer, diagnostics, out var live, native: carried.All(arm => arm.Bindings.Length == 0));
        writer.Append(" switch { ");
        EmitList.Separated(Enumerable.Range(0, arms.Length), ", ", writer, index =>
        {
            var arm = arms[index];
            using var names = LocalNames.RenamePattern(arm.Pattern);
            EmitArmTest(arm, selection, storage, writer, diagnostics, live, emitGuard: lead =>
            {
                if(arm.Guard is { } guard)
                {
                    using var lenders = new UnitHoisting.Hoisting([], []);
                    foreach(var (source, _, name) in carried[index].Roots)
                    {
                        lenders.BindCarriedRoot(source, name);
                    }

                    EmitSwitchGuard(guard, lead, writer, diagnostics);
                    lead = " && ";
                }

                foreach(var (local, name) in carried[index].Bindings)
                {
                    writer.Append($"{lead}({name} = {LocalNames.Of(local)}) is var _");
                    lead = " && ";
                }
            }, forceGuard: carried[index].Bindings.Length > 0);
            writer.Append($" => {index}");
        });
        writer.Append($"{(live ? ", _ => -1" : "")} }} is var {selected}");
    }

    private static CarriedArm[]? SelectionBindings(SwitchExpression selection, SwitchArm[] arms, PatternStorage? storage)
    {
        if(arms.Count(arm => ObservesMember(arm.Pattern)) < 2)
        {
            return null;
        }

        var carried = new List<CarriedArm>();
        foreach(var arm in arms)
        {
            var reads = ReadArmBindings([arm.Result]);
            var patterns = BodyWalker.DescendantsAndSelf(arm.Pattern);
            var roots = new List<(Expression Source, string Type, string Name)>();
            if(arm.Guard is { } guard)
            {
                foreach(var (test, lent) in GuardLocations(guard).Reverse())
                {
                    if(!lent.Any(binding => reads.Contains(binding.Local)))
                    {
                        continue;
                    }

                    if(GuardLender(test) is not { } lender)
                    {
                        return null;
                    }

                    reads.ExceptWith(lent.Select(binding => binding.Local));
                    if(!lender.RequiresSelection)
                    {
                        reads.UnionWith(ReadArmBindings([test.Scrutinee]));
                    }
                    else if(OptionalPatternLender(LocationOperand(test.Scrutinee), lent) is null && RootType(lender) is { } type)
                    {
                        roots.Add((LocationOperand(test.Scrutinee), type, TemporaryName()));
                    }
                    else
                    {
                        return null;
                    }
                }

                patterns = patterns.Concat(BodyWalker.DescendantsAndSelf(guard));
            }

            reads.ExceptWith(StoredBindings(selection, arm, storage));
            if(CarryArmBindings(DeclaredArmBindings(patterns).Where(reads.Contains)) is not { } bindings
                || bindings.Any(binding => ConstructionLowering.TracksStructFields(TypeNameEmitter.Closed(binding.Type))))
            {
                return null;
            }

            carried.Add(new CarriedArm([.. bindings.Select(binding => (binding, TemporaryName()))], [.. roots]));
        }

        return [.. carried];
    }

    private static LenderStorage? GuardLender(IsPatternExpression test)
    {
        return LenderStorage.Of(LocationOperand(test.Scrutinee), WritableField);
    }

    private static string? RootType(LenderStorage lender)
    {
        IMistType[] parts = lender.Element is { } item ? [item.Receiver.Type, item.Index.Type] : [lender.Receiver!.Type];
        if(parts.Any(part => RefStructs.Is(part) || AnonymousReach.Mentions(part)))
        {
            return null;
        }

        var types = string.Join(", ", parts.Select(TypeNameEmitter.EmitInferable));
        return parts.Length == 1 ? types : $"({types})";
    }

    private static IEnumerable<(IsPatternExpression Test, PatternLocationBinding[] Lent)> GuardLocations(Expression? guard)
    {
        return guard is null ? [] : BodyWalker.DescendantsAndSelf(guard).OfType<IsPatternExpression>()
            .Select(test => (test, LocationBindings(test.Pattern, test.Scrutinee, test, held: false).ToArray())).Where(test => test.Item2.Length > 0);
    }

    private static (SwitchObservations Reads, SwitchObservations.Decision[] Tests)? ObserveArmTests(
        SwitchExpression selection, SwitchArm[] arms, PatternStorage? storage, IMistType held, bool keepsWrites = false)
    {
        var opensWrite = TypeNameEmitter.Closed(held) is UnionType && arms.Any(arm => WritesTestedCopy(arm.Pattern));
        var located = storage is { Copy: null } && arms.Any(arm => WritesPatternReceiver(arm.Pattern)) ? storage : null;
        if((arms.Count(arm => ObservesMember(arm.Pattern)) < 2 && (located is null || !RepeatsNarrowedWrite(arms.Select(arm => arm.Pattern), held)))
            || (opensWrite && located is null) || arms.Any(arm => RunsGetterBesideInstanceSlot(StructClauses(arm.Pattern, selection.Scrutinee.Type))))
        {
            return null;
        }

        var reads = new SwitchObservations(allowStackStorage: !arms.Any(arm => arm.Guard is { } guard && ContainsAwait(guard)), observesCasts: true, located, keepsWrites || opensWrite);
        var tests = plan();
        tests = located is not null && tests.Length < arms.Length ? plan() : tests;
        return reads.HasReads && tests.Length == arms.Length ? (reads, tests) : null;

        SwitchObservations.Decision[] plan()
        {
            return [.. arms.Select(arm =>
            {
                var bindings = RequiredArmBindings(arm, LifetimeLowering.Active).Materialized;
                bindings.ExceptWith(StoredBindings(selection, arm, storage));
                return reads.Plan(arm, held, bindings, opensCarrier: true);
            }).OfType<SwitchObservations.Decision>()];
        }
    }

    private static IEnumerable<LocalVariable> StoredBindings(SwitchExpression selection, SwitchArm arm, PatternStorage? storage)
    {
        return storage is null ? [] : LocationBindings(arm.Pattern, selection.Scrutinee, arm,
            LifetimeLowering.Active.HoldsScrutinee(selection), storage.HeldField).Select(binding => binding.Local);
    }

    private static bool ObservesMember(Pattern pattern)
    {
        return BodyWalker.DescendantsAndSelf(pattern).Any(node => node is ListPattern
            || (node is PropertyPattern property && property.Subpatterns.Any(member => PatternCalls.TestsOrBinds(member.Pattern))));
    }
}