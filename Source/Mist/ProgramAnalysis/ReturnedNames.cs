using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Whose value a body may return, or whose storage when it returns by reference, or null when it returns none of the
/// value it is asked about. The least fixpoint over the bodies that return what others return, so a cycle that never
/// reaches the value names none. <see cref="Refinements.ReturnedStorage"/> answers which field a returned reference may name in
/// any object, which cannot tell the value's own field from the same field of another object.
/// </summary>
internal sealed class ReturnedNames
{
    private readonly Dictionary<(ValueBody Body, bool ByReference), object?> owners = [];
    private bool iterating;
    private bool grown;

    public object? OwnerIn(FlowGraphs flowGraphs, ValueBody body, bool byReference)
    {
        var asked = (body, byReference);
        if(owners.TryGetValue(asked, out var known))
        {
            return known;
        }

        owners[asked] = null;
        if(iterating)
        {
            grown = true;
            return null;
        }

        iterating = true;
        do
        {
            grown = false;
            foreach(var each in owners.Where(entry => entry.Value is null).Select(entry => entry.Key).ToList())
            {
                if(Returned(flowGraphs, each.Body, each.ByReference) is { } owner)
                {
                    (owners[each], grown) = (owner, true);
                }
            }
        }
        while(grown);

        iterating = false;
        return owners[asked];
    }

    private object? Returned(FlowGraphs flowGraphs, ValueBody body, bool byReference)
    {
        var values = body.Root is Expression result ? [result] : BodyWalker.Returned(body.Root, byReference).ToList();
        if(values.Count == 0)
        {
            return null;
        }

        var names = new ValueNames(flowGraphs, body, this);
        return values.Select(value => names.NamedBy(value, byReference)).FirstOrDefault(owner => owner is not null);
    }
}