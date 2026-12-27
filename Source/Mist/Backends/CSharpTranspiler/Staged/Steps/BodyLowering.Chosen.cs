using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private ChosenPlace? ChosenPlaceOf(SwitchExpression selection)
    {
        if(selection.Arms.Count < 2 || !selection.Arms.All(arm => arm.Guard is null && NamesPlace(arm.Result)))
        {
            return null;
        }

        var (block, start) = (current, current.Count);
        var slots = new List<LoweredLocal>();
        var places = new List<Place>();
        var choice = Temporary(facts.Integer, selection);
        var subject = Subjected(selection.Scrutinee);
        LowerArms(selection, subject, 0, arm =>
        {
            var place = PlaceOf(arm.Result) ?? throw new UnsupportedConstructException("switch: an arm without a place beside arms that have one");
            Emit(new Store(arm, new LocalPlace(arm, choice), new Constant(arm, places.Count, facts.Integer)));
            places.Add(Slotted(place, slots));
        });

        block.Insert(start, new Declare(selection, choice, new Copy(selection, new Constant(selection, 0, facts.Integer))));
        foreach(var slot in slots)
        {
            block.Insert(start, new Declare(selection, slot, new StorageDefault(selection, slot.Type)));
        }

        return new ChosenPlace(selection, new LocalValue(selection, choice), places, TypeOf(selection));
    }

    private static bool NamesPlace(Expression expression)
    {
        return expression is MemberAccessExpression { IsConditional: false } or FieldReferenceExpression
            or LocalReferenceExpression { IsNarrowed: false } or IndexExpression;
    }

    private Place Slotted(Place place, List<LoweredLocal> slots)
    {
        return place switch
        {
            LocalPlace { Local.IsTemporary: false } or StaticPlace => place,
            MemberPlace member => new MemberPlace(member.Origin, Slotted(member.Holder, slots), member.Member, member.Type) { Storage = member.Storage },
            ElementPlace element => new ElementPlace(element.Origin, Slotted(element.Holder, slots), Slotted(element.Index, slots), element.Type),
            _ => throw new UnsupportedConstructException($"switch: arm naming a {place.GetType().Name}"),
        };
    }

    private Operand Slotted(Operand part, List<LoweredLocal> slots)
    {
        if(part is Place place)
        {
            return Slotted(place, slots);
        }

        if(part is Constant)
        {
            return part;
        }

        var slot = Temporary(part.Type, part.Origin);
        slots.Add(slot);
        Emit(new Store(part.Origin, new LocalPlace(part.Origin, slot), part));
        return new LocalValue(part.Origin, slot);
    }
}