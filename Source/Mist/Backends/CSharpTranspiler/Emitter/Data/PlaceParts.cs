namespace Mist.Backends.CSharpTranspiler.Emitter.Data;

internal static class PlaceParts
{
    public static Place Map(Place place, Func<Operand, Operand> map)
    {
        switch(place)
        {
            case StaticPlace { Keys.Count: > 0 } storage:
                return new StaticPlace(storage.Origin, storage.Member, storage.Type, storage.Holder)
                {
                    Storage = storage.Storage,
                    Initializing = storage.Initializing,
                    Keys = [.. storage.Keys.Select(map)],
                };

            case LocalPlace or StaticPlace or ChosenPlace:
                return place;

            case MemberPlace member:
                var holder = map(member.Holder);
                return ReferenceEquals(holder, member.Holder) ? member
                    : new MemberPlace(member.Origin, holder, member.Member, member.Type) { Storage = member.Storage };

            case PayloadPlace payload:
                var optional = (Place)map(payload.Optional);
                return ReferenceEquals(optional, payload.Optional) ? payload : new PayloadPlace(payload.Origin, optional, payload.Type);

            case ElementPlace element:
                var array = map(element.Holder);
                var index = map(element.Index);
                return ReferenceEquals(array, element.Holder) && ReferenceEquals(index, element.Index) ? element
                    : new ElementPlace(element.Origin, array, index, element.Type);

            default:
                throw new InvalidOperationException($"Unknown place {place.GetType().Name}.");
        }
    }
}