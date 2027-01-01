using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

internal sealed partial class BodyLowering
{
    private ChosenPlace ChosenPlaceOf(StepScope frame, SwitchExpression selection, FlowPlace plan)
    {
        var (block, start) = (output.Current, output.Current.Count);
        var slots = new List<LoweredLocal>();
        var places = new List<Place>();
        var choice = Temporary(facts.Integer, selection);
        var subject = Subjected(frame, plan.Parts.Single().Source);
        LowerArms(frame, selection, subject, 0, arm =>
        {
            var place = Acquire(frame, plan.Candidate(arm)) ?? throw new UnsupportedConstructException("switch: an arm without a place beside arms that have one");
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

    private Place Slotted(Place place, List<LoweredLocal> slots)
    {
        if(place is not (LocalPlace { Local.IsTemporary: false } or StaticPlace or MemberPlace or ElementPlace))
        {
            throw new UnsupportedConstructException($"switch: arm naming a {place.GetType().Name}");
        }

        return PlaceParts.Map(place, part => Slotted(part, slots));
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