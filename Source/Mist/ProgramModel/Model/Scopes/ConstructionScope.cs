using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Model.Scopes;

/// <summary>
/// A generic declaration's body bound for one construction of it, as a conversion to a constructed clonable
/// source runs that source's Clone (newtypes spec Requirement 10.1): the declaration's type parameters answer
/// with the construction's arguments, and a member the declaration answers is reached through the
/// construction, so its type is the construction's.
/// </summary>
internal sealed class ConstructionScope(Scope parent, ConstructedType construction) : Scope(parent)
{
    public ConstructedType Construction { get; } = construction;

    internal override LookupResult Lookup(LookupRequest request)
    {
        var self = LookupSelf(request);

        if(self is not NotFoundResult)
        {
            return self;
        }

        var found = Parent?.Lookup(request) ?? new NotFoundResult();
        var attributed = found.Encloser is null && TypeMemberLookup.Find(Construction.Definition, request) is NotFoundResult
            ? EnclosingMembers.Attribute(found, request, (MistType)Construction.Definition, Construction.Enclosing)
            : found;

        return Through(attributed, Construction);
    }

    public static LookupResult Through(LookupResult found, ConstructedType construction)
    {
        return found switch
        {
            FieldResult field => field.Along((ConstructedType[])[construction, .. field.BaseConstructions]),
            PropertyResult property => property.Along((ConstructedType[])[construction, .. property.BaseConstructions]),
            MethodGroupResult group => new MethodGroupResult(
                group.Methods,
                group.Methods.ToDictionary(
                    method => method,
                    method => (IReadOnlyList<ConstructedType>)[construction, .. group.Paths?.GetValueOrDefault(method) ?? []]),
                group.LessSpecific, group.Encloser, group.IsWithinEncloser),
            _ => found,
        };
    }

    protected override LookupResult LookupSelf(LookupRequest request)
    {
        for(var closing = Construction; closing is not null; closing = closing.Enclosing)
        {
            if(closing.Definition is IHasTypeParameters generic
                && generic.TypeParametersList.Find(parameter => parameter.Name == request.Name) is { } parameter)
            {
                return new TypeResult(closing.TypeArguments[parameter.Ordinal], null, isFailed: false, parameter);
            }
        }

        return new NotFoundResult();
    }
}