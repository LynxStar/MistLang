using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private enum SwitchReadSite { Native, Sequential, Conditional }

    private sealed record SwitchReadPlan(SwitchObservations Reads, Dictionary<SwitchArm, SwitchObservations.Decision> Tests);

    private sealed record ObservedStorage(PatternStorage? Located, string Subject, SwitchReadPlan Plan)
        : PatternStorage(Subject, HeldField: Located?.HeldField == true);

    [ThreadStatic]
    private static bool testsNarrowedCopies;

    private static PatternStorage? DeclareSwitchReads(SwitchExpression choice, IReadOnlyList<SwitchArm> arms, PatternStorage? storage,
        string subject, CSharpWriter writer)
    {
        if(storage is null && SharedReads.Plan(choice, copied: true) is { HoldsRefStructs: false } split)
        {
            split.Declare(subject, writer);
            return new SharedStorage(split, null);
        }

        if(PlanSwitchReads(choice, arms, storage, SwitchReadSite.Sequential) is not { } plan)
        {
            return storage;
        }

        plan.Reads.Declare(writer);
        return new ObservedStorage(storage, subject, plan);
    }

    private static SwitchReadPlan? PlanSwitchReads(SwitchExpression choice, IReadOnlyList<SwitchArm> arms, PatternStorage? storage, SwitchReadSite site)
    {
        var held = HeldType(choice, storage);
        var tests = arms.Count(arm => ObservesMember(arm.Pattern));
        if(tests == 0 || (tests == 1 && site != SwitchReadSite.Sequential && !RepeatsNarrowedWrite(arms.Select(arm => arm.Pattern), held)))
        {
            return null;
        }

        var suspends = arms.Any(SharedReads.Suspends);
        var opensWrite = TypeNameEmitter.Closed(held) is UnionType && arms.Any(arm => WritesTestedCopy(arm.Pattern));
        var located = storage is { Copy: null } && arms.Any(arm => WritesPatternReceiver(arm.Pattern)) ? storage : null;
        if((suspends && RefStructs.Is(held)) || (opensWrite && located is null)
            || arms.Any(arm => RunsGetterBesideInstanceSlot(StructClauses(arm.Pattern, choice.Scrutinee.Type)))
            || (site != SwitchReadSite.Conditional && RequiresNativeReceiver(choice, arms, storage, held)))
        {
            return null;
        }

        var reads = new SwitchObservations(allowStackStorage: site != SwitchReadSite.Sequential && !suspends,
            observesCasts: true, located, keepsWrites: site != SwitchReadSite.Conditional || opensWrite);
        var decisions = plan();
        if(located is not null && decisions.Count < arms.Count)
        {
            decisions = plan();
        }

        if(!reads.HasReads || decisions.Count != arms.Count)
        {
            return null;
        }

        return new SwitchReadPlan(reads, decisions);

        Dictionary<SwitchArm, SwitchObservations.Decision> plan()
        {
            var result = new Dictionary<SwitchArm, SwitchObservations.Decision>(ReferenceEqualityComparer.Instance);
            foreach(var arm in arms)
            {
                var bindings = RequiredArmBindings(arm, LifetimeLowering.Active).Materialized;
                bindings.ExceptWith(StoredBindings(choice, arm, storage));
                if(reads.Plan(arm, held, bindings, opensCarrier: true) is { } test)
                {
                    result.Add(arm, test);
                }
            }

            return result;
        }
    }

    private static bool RequiresNativeReceiver(SwitchExpression choice, IReadOnlyList<SwitchArm> arms, PatternStorage? storage, IMistType held)
    {
        var type = choice.Scrutinee.Type;
        if(storage?.Copy is not null || arms.Any(arm => Evaluated(arm.Pattern).Count > 0 || BorrowsBesideSlot(arm.Pattern, type)))
        {
            return true;
        }

        // A getter that writes a struct copy must never be redirected to its original location.
        var whole = SameLocationType(held, type);
        var inPlace = storage is not null && whole && TestedInPlace(choice.Scrutinee);
        return !inPlace && arms.Any(arm => WritesTestedCopy(arm.Pattern) && !(whole && WritesPatternReceiver(arm.Pattern)));
    }

    private static IMistType HeldType(SwitchExpression choice, PatternStorage? storage)
    {
        return storage is { Copy: null, Carrier: { } carrier } ? carrier : choice.Scrutinee.Type;
    }

    private static bool RepeatsRead(IEnumerable<SwitchArm> arms)
    {
        var seen = new HashSet<string>();
        var guarded = false;
        foreach(var arm in arms)
        {
            var reads = MemberReads(arm.Pattern, "").ToList();
            if(reads.Exists(read => seen.Contains(read.Path) && (guarded || read.Runs)))
            {
                return true;
            }

            seen.UnionWith(reads.Select(read => read.Path));
            guarded |= arm.Guard is not null;
        }

        return false;
    }

    private static IEnumerable<(string Path, bool Runs)> MemberReads(Pattern pattern, string path)
    {
        return pattern switch
        {
            PropertyPattern property => property.Subpatterns.Where(part => PatternCalls.TestsOrBinds(part.Pattern))
                .SelectMany(part => MemberReads(part.Pattern, $"{path}.{part.MemberName}").Prepend(($"{path}.{part.MemberName}", RunsGetter(part)))),
            ListPattern list => list.Elements.SelectMany((element, at) => element.Subpattern is { } part ? MemberReads(part, $"{path}[{at}]") : [])
                .Prepend(($"{path}#", true)),
            TuplePattern tuple => tuple.Elements.SelectMany((element, at) => MemberReads(element, $"{path}({at})")),
            _ => Parts(pattern).SelectMany(part => MemberReads(part, path)),
        };
    }

    private static string RenderRepeatableTest(IsPatternExpression test, PatternStorage storage, IEnumerable<PatternLocationBinding> stored, DiagnosticBag diagnostics)
    {
        var (pattern, type) = (test.Pattern, test.Scrutinee.Type);
        var repeats = RepeatsNarrowedWrite([pattern], type);
        if(repeats && sharedReads is null && SameLocationType(storage.Carrier ?? type, type) && Evaluated(pattern).Count == 0
            && !BorrowsBesideSlot(pattern, type) && !RunsGetterBesideInstanceSlot(StructClauses(pattern, type)))
        {
            var reads = new SwitchObservations(observesCasts: true, storage: storage, keepsWrites: true);
            var bindings = DeclaredArmBindings(BodyWalker.DescendantsAndSelf(pattern)).Except(stored.Select(binding => binding.Local)).ToHashSet();
            if((reads.PlanOpened(pattern, type, bindings) ?? reads.PlanOpened(pattern, type, bindings)) is { } shared && reads.HasReads)
            {
                return $"{reads.Declarations(storage.Location)} && {SwitchObservations.Render(shared, storage.Location, diagnostics)}";
            }
        }

        using var copies = new NarrowedCopyScope(repeats);
        return RenderLocatedPattern(pattern, storage.Location, type, diagnostics, storage.TestedLoan);
    }

    private static bool RepeatsNarrowedWrite(IEnumerable<Pattern> patterns, IMistType type)
    {
        var seen = new HashSet<string>();
        return patterns.Where(WritesPatternReceiver).SelectMany(pattern => NarrowedWrites(pattern, type, "", narrowed: false)).Any(path => !seen.Add(path));
    }

    private static IEnumerable<string> NarrowedWrites(Pattern pattern, IMistType type, string path, bool narrowed)
    {
        switch(pattern)
        {
            case PropertyPattern property:
                narrowed |= !SameLocationType(type, property.NarrowedType);
                return property.Subpatterns.Where(part => PatternCalls.TestsOrBinds(part.Pattern)).SelectMany(part =>
                {
                    var member = $"{path}.{part.MemberName}";
                    var writes = narrowed && TypeNameEmitter.IsValueKind(property.NarrowedType) && RunsGetter(part) && StructWrites.ByGetter(((PropertyResult)part.Member).Property);
                    return NarrowedWrites(part.Pattern, part.MemberType, member, narrowed).Concat(writes ? [member] : []);
                });
            case ListPattern list:
                return list.Elements.SelectMany((element, at) => element is { Subpattern: { } part, ScrutineeType: { } item } ? NarrowedWrites(part, item, $"{path}[{at}]", narrowed) : []);
            case TuplePattern:
                return [];
            default:
                return Parts(pattern).SelectMany(part => NarrowedWrites(part, type, path, narrowed));
        }
    }

    private static bool WritesTestedCopy(Pattern pattern)
    {
        return pattern switch
        {
            PropertyPattern property => TypeNameEmitter.IsValueKind(property.NarrowedType)
                && property.Subpatterns.Any(part => RunsGetter(part) && PatternCalls.TestsOrBinds(part.Pattern) && StructWrites.ByGetter(((PropertyResult)part.Member).Property)),
            ListPattern list => TypeNameEmitter.IsValueKind(list.NarrowedType),
            TuplePattern => false,
            _ => Parts(pattern).Any(WritesTestedCopy),
        };
    }

    private sealed class NarrowedCopyScope : IDisposable
    {
        private readonly bool previous = testsNarrowedCopies;

        public NarrowedCopyScope(bool copies)
        {
            testsNarrowedCopies |= copies;
        }

        public void Dispose()
        {
            testsNarrowedCopies = previous;
        }
    }
}