using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The arms of a switch whose scrutinee an arm lends are tested one by one on the live location, which C# reads again for
/// each. Where that repeats a read a program can tell from one, the arms share <see cref="SwitchObservations"/>. C# tests
/// any struct but a by-value local on a copy, so a getter that writes its own struct there keeps the separate tests: read
/// in place, its write would reach the original. An owned struct is read in place, so a getter two tests repeat has to be
/// shared: run again, it would answer from its own write. Where no plan shares it, each test keeps a copy of its own.
/// </summary>
internal static partial class BodyEmitter
{
    private sealed record ObservedStorage(PatternStorage Located, Dictionary<SwitchArm, SwitchObservations.Decision> Tests) : PatternStorage(Located.Location);

    [ThreadStatic]
    private static bool testsNarrowedCopies;

    private static (SwitchObservations Reads, Dictionary<SwitchArm, SwitchObservations.Decision> Tests)? ObserveRepeatedReads(
        SwitchExpression choice, PatternStorage storage, bool ordered = false)
    {
        var arms = PackTuplePatterns.Reached(choice.Arms).ToArray();
        var held = HeldType(choice, storage);
        var whole = SameLocationType(held, choice.Scrutinee.Type);
        if(storage.Copy is not null || !(ordered || RepeatsRead(arms) || RepeatsNarrowedWrite(arms.Select(arm => arm.Pattern), held))
            || arms.Any(arm => Evaluated(arm.Pattern).Count > 0 || BorrowsBesideSlot(arm.Pattern, choice.Scrutinee.Type))
            || (!(whole && TestedInPlace(choice.Scrutinee)) && arms.Any(arm => WritesTestedCopy(arm.Pattern) && !(whole && WritesPatternReceiver(arm.Pattern))))
            || ObserveArmTests(choice, arms, storage, held, keepsWrites: true) is not var (reads, tests))
        {
            return null;
        }

        return (reads, arms.Zip(tests).ToDictionary<(SwitchArm Arm, SwitchObservations.Decision Test), SwitchArm, SwitchObservations.Decision>(
            entry => entry.Arm, entry => entry.Test, ReferenceEqualityComparer.Instance));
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