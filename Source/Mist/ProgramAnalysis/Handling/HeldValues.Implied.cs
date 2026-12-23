using System.Collections.Immutable;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Handling;

internal sealed partial class HeldValues
{
    private readonly List<object> implied = [];

    /// <summary>
    /// A member that runs on this instance with no call written, as a method group, a pattern, a slice or a loop runs one, may
    /// move what one field holds to another. A method group counts where it is taken, since a call of the function value is not
    /// followed back to it, and a member whose body is not known may have moved anything.
    /// </summary>
    private void LinkImplied(object site)
    {
        foreach(var (receiver, member) in ImpliedAt(site))
        {
            if((receiver is not null && !HoldsInstance(Of(receiver))) || member is Property { Getter.IsAuto: true })
            {
                continue;
            }

            var called = CalledMember.Implied(site, member, receiver?.Type ?? enclosing);

            if(called is not null)
            {
                Link(called);
            }

            Link(WholeInstance, called is null ? [new Held(Held.This)] : Misused(called) ?? [new Held(Held.This)]);
        }

        if(site is ForEachStatement { GetEnumerator: { } enumerate, Collection: var collection })
        {
            LinkEnumerator(CalledMember.Implied(site, enumerate, collection.Type)! with { Receiver = collection });
        }
    }

    public IEnumerable<CalledMember> ImpliedCalls(object node)
    {
        foreach(var (receiver, member) in ImpliedAt(node))
        {
            if(CalledMember.Implied(node, member, receiver?.Type ?? enclosing) is { } called)
            {
                yield return InContext(called with { Receiver = receiver }, node);
            }
        }
    }

    private void LinkEnumerator(CalledMember called)
    {
        var held = IsOnOwnInstance(called) && signatureOf(called) is { } signature
            ? OwnParts(signature.Results, called)
            : Resulting(called).Where(value => value.Source is InstancePart || Stored.Contains(value)).ToImmutableHashSet();

        if(HoldsInstance(held) || (held.Any(value => value.Source is InstancePart) && held.Select(value => value.Source).Distinct().Skip(1).Any()))
        {
            Link(WholeInstance, held);
        }
    }

    private IEnumerable<(Expression? Receiver, object? Member)> ImpliedAt(object site)
    {
        return site switch
        {
            FunctionReferenceExpression { Method: { Modifiers.IsStatic: false } method } group when method.DeclaringType is not null || method.DeclaringBlock is not null => [(group.Receiver, method)],
            PropertySubpattern subpattern when PatternCalls.GetterOf(subpattern) is { } read => [(ScrutineeOf(site), read)],
            ListPattern list => PatternCalls.Of(list).Select(member => (ScrutineeOf(site), (object?)member)),
            IndexExpression index => new object?[] { index.FromEnd?.Count, index.Slice?.Count, index.Slice?.Indexer, index.Slice?.Method }
                .OfType<object>().Select(member => ((Expression?)index.Receiver, (object?)member)),
            CloneExpression { CopiesOwnedFields: false } clone when PurityJudge.CloneOf(clone.Type) is { IsDerivedClone: false } copy => [(clone.Source, copy)],
            ForEachStatement loop when loop.GetEnumerator is not null || ClrCallbacks.IsUnrecorded(loop) => [(loop.Collection, loop.GetEnumerator)],
            _ => [],
        };
    }

    private IEnumerable<Held>? Misused(CalledMember called)
    {
        return signatureOf(called) is { } signature
            ? OwnParts(signature.Misuses.Select(misuse => new Held(misuse.Source, misuse.OnlyIf)), called)
            : null;
    }

    private ImmutableHashSet<Held> OwnParts(IEnumerable<Held> held, CalledMember called)
    {
        return [.. held.Where(value => value.Source is InstancePart)
            .SelectMany(value => changeability.Closed(value.OnlyIf, called.Closing).Select(parameter => value with { OnlyIf = parameter }))];
    }

    private static bool HoldsInstance(IEnumerable<Held> held)
    {
        return held.Any(value => value.Source is InstancePart { Place: WholeInstance });
    }
}