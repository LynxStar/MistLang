using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The arms of a switch whose scrutinee an arm lends are tested one by one on the live location, which C# reads again for
/// each. Where that repeats a read a program can tell from one, the arms share <see cref="SwitchObservations"/>. C# tests
/// any struct but a by-value local on a copy, so a getter that writes its own struct there keeps the separate tests: read
/// in place, its write would reach the original.
/// </summary>
internal static partial class BodyEmitter
{
    private sealed record ObservedStorage(PatternStorage Located, Dictionary<SwitchArm, SwitchObservations.Decision> Tests) : PatternStorage(Located.Location);

    private static (SwitchObservations Reads, Dictionary<SwitchArm, SwitchObservations.Decision> Tests)? ObserveRepeatedReads(
        SwitchExpression choice, PatternStorage storage, bool ordered = false)
    {
        var arms = PackTuplePatterns.Reached(choice.Arms).ToArray();
        var held = HeldType(choice, storage);
        if(storage.Copy is not null || !(ordered || RepeatsRead(arms)) || arms.Any(arm => Evaluated(arm.Pattern).Count > 0 || BorrowsPatternReceiver(arm.Pattern, choice.Scrutinee.Type))
            || (!(TestedInPlace(choice.Scrutinee) && SameLocationType(held, choice.Scrutinee.Type)) && arms.Any(arm => WritesTestedCopy(arm.Pattern)))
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

    private static bool WritesTestedCopy(Pattern pattern)
    {
        return pattern switch
        {
            PropertyPattern property => TypeNameEmitter.IsValueKind(property.NarrowedType)
                && property.Subpatterns.Any(part => RunsGetter(part) && PatternCalls.TestsOrBinds(part.Pattern) && WritesOwnStruct(((PropertyResult)part.Member).Property)),
            ListPattern list => TypeNameEmitter.IsValueKind(list.NarrowedType),
            TuplePattern => false,
            _ => Parts(pattern).Any(WritesTestedCopy),
        };
    }

    private static bool WritesOwnStruct(Property property)
    {
        var getter = property.Getter;
        if(property.Modifiers.IsReadonly || property.DeclaringType is not StructType { Modifiers.IsReadonly: false }
            || ((object?)getter?.Body ?? getter?.ExpressionBody) is not { } body)
        {
            return !property.Modifiers.IsReadonly && property.DeclaringType is not StructType { Modifiers.IsReadonly: true };
        }

        var nodes = BodyWalker.DescendantsAndSelf(body).ToList();
        var read = nodes.OfType<MemberAccessExpression>().Where(access => access.Member is FieldResult).Select(access => access.Receiver)
            .ToHashSet(ReferenceEqualityComparer.Instance);
        return nodes.Exists(node => node switch
        {
            ThisExpression => !read.Contains(node),
            AssignmentExpression assignment => InOwnStruct(assignment.Target),
            CompoundAssignmentExpression compound => InOwnStruct(compound.Target),
            ReplaceExpression or SwapExpression or FlagChangeExpression or LocalDeclarationStatement { Local.IsRef: true } or PropertyReferenceExpression { Property.Modifiers.IsStatic: false } => true,
            InvocationExpression call => (call.Method?.Modifiers.IsReadonly != true && InOwnStruct(call.Receiver))
                || call.Arguments.Where((argument, at) => InOwnStruct(argument) && (call.Parameters?.ElementAtOrDefault(at) is not { } parameter || LendingConvention.PassesLocation(parameter))).Any(),
            _ => false,
        });
    }

    private static bool InOwnStruct(Expression? location)
    {
        return location switch
        {
            ThisExpression => true,
            FieldReferenceExpression { Field.Modifiers.IsStatic: false } => true,
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: { } receiver } => receiver is ThisExpression
                || (TypeNameEmitter.IsValueKind(receiver.Type) && InOwnStruct(receiver)),
            _ => false,
        };
    }
}