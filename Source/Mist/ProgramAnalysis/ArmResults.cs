using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis;

internal sealed record ArmSource(Expression Leaf, Place? Place, bool Temporary);

/// <summary>
/// What a switch arm's result stands for when it names a binding of its own arm, which ends with the arm: a lease's result
/// is what the lease names, its path appended to each held leaf, and a carrier the test holds is a temporary; an owner's or
/// a move's result is a temporary, since nothing outside the arm holds it.
/// </summary>
internal static class ArmResults
{
    public static IReadOnlyList<ArmSource> Sources(SwitchArm arm, Expression leaf, IReadOnlyList<PatternSite> sites, Scrutiny tested, Func<PatternSite, PatternRole> role)
    {
        var path = new List<Field>();
        var current = OwnershipAnalyzer.Unwrapped(leaf);
        while(current is MemberAccessExpression { Member: FieldResult { Field: var field }, Receiver: var receiver })
        {
            path.Insert(0, field);
            current = OwnershipAnalyzer.Unwrapped(receiver);
        }

        if(current is not LocalReferenceExpression { Local: var local }
            || sites.FirstOrDefault(site => ReferenceEquals(site.Test, arm) && ReferenceEquals(site.Binding, local)) is not { } bound)
        {
            return [new ArmSource(leaf, Place.Of(leaf), Temporary: false)];
        }

        return role(bound) switch
        {
            PatternRole.Move or PatternRole.Owner => [new ArmSource(leaf, Place: null, Temporary: true)],
            PatternRole.Lease =>
            [
                .. tested.Held.Concat(Written(arm, local)).Select(value => new ArmSource(value, Extended(Place.Of(value), path), Temporary: false)),
                .. tested.Carriers.Select(carrier => new ArmSource(carrier, Place: null, Temporary: true)),
            ],
            _ => [new ArmSource(leaf, Place.Of(leaf), Temporary: false)],
        };
    }

    private static IEnumerable<Expression> Written(SwitchArm arm, LocalVariable local)
    {
        return new object?[] { arm.Guard, arm.Result }.OfType<object>().SelectMany(BodyWalker.DescendantsAndSelf).OfType<AssignmentExpression>()
            .Where(assignment => OwnershipAnalyzer.Unwrapped(assignment.Target) is LocalReferenceExpression { Local: var target } && ReferenceEquals(target, local))
            .Select(assignment => assignment.Value);
    }

    private static Place? Extended(Place? place, IEnumerable<Field> path)
    {
        return path.Aggregate(place, (current, field) => current?.Child(field));
    }
}