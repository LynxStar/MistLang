using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Whose storage the references a body returns may name, or null when they name none of the value it is asked about.
/// The least fixpoint over the bodies that return each other's references, so a cycle that never reaches the value's
/// storage names none. <see cref="Refinements.ReturnedStorage"/> answers which field a returned reference may name in
/// any object, which cannot tell the value's own field from the same field of another object.
/// </summary>
internal sealed class ReturnedPlaces
{
    private readonly Dictionary<ValueBody, object?> owners = [];
    private bool iterating;
    private bool grown;

    public object? OwnerIn(ValueBody body)
    {
        if(owners.TryGetValue(body, out var known))
        {
            return known;
        }

        owners[body] = null;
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
                if(Returned(each) is { } owner)
                {
                    (owners[each], grown) = (owner, true);
                }
            }
        }
        while(grown);

        iterating = false;
        return owners[body];
    }

    private object? Returned(ValueBody body)
    {
        var values = body.Root is Expression result ? [result] : BodyWalker.RefReturns(body.Root).Select(returned => returned.Value!).ToList();
        if(values.Count == 0)
        {
            return null;
        }

        var names = new ValueNames(body, this);
        return values.Select(names.PlaceOf).FirstOrDefault(owner => owner is not null);
    }
}