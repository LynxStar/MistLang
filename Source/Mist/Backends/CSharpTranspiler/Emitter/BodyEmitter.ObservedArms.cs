using Mist.Backends.CSharpTranspiler.Lowering;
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
/// in place, its write would reach the original. A struct that cannot be copied is tested in place already.
/// </summary>
internal static partial class BodyEmitter
{
    private sealed record ObservedStorage(PatternStorage Located, Dictionary<SwitchArm, SwitchObservations.Decision> Tests) : PatternStorage(Located.Location);

    private static (SwitchObservations Reads, Dictionary<SwitchArm, SwitchObservations.Decision> Tests)? ObserveRepeatedReads(
        SwitchExpression choice, PatternStorage storage, bool ordered = false)
    {
        var arms = PackTuplePatterns.Reached(choice.Arms).ToArray();
        var held = HeldType(choice, storage);
        var whole = SameLocationType(held, choice.Scrutinee.Type);
        if(storage.Copy is not null || !(ordered || RepeatsRead(arms)) || arms.Any(arm => Evaluated(arm.Pattern).Count > 0 || BorrowsBesideSlot(arm.Pattern, choice.Scrutinee.Type) || WritesOpenedCopy(arm.Pattern))
            || (!(whole && TestedInPlace(choice.Scrutinee)) && arms.Any(arm => WritesTestedCopy(arm.Pattern) && !(whole && WritesPatternReceiver(arm.Pattern))))
            || ObserveArmTests(choice, arms, storage, held) is not var (reads, tests))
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

    private static bool WritesOpenedCopy(Pattern pattern)
    {
        return BodyWalker.DescendantsAndSelf(pattern).Any(node => node switch
        {
            PropertySubpattern part => opens(part.MemberType, part.Pattern),
            ListPatternElement { Subpattern: { } part, ScrutineeType: { } type } => opens(type, part),
            TuplePattern tuple when TypeNameEmitter.TupleSlots(OptionalUnion.InnerType(tuple.NarrowedType) ?? tuple.NarrowedType) is { } slots => slots.Zip(tuple.Elements).Any(slot => opens(slot.First, slot.Second)),
            _ => false,
        });

        static bool opens(IMistType type, Pattern part)
        {
            return TypeNameEmitter.Closed(type) is UnionType && WritesTestedCopy(part);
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
}