using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis.Rules;

internal static class StorageClosing
{
    public static IMistType Assigned(AssignmentExpression assignment, TypeInterner interner)
    {
        return assignment.IsCoalescing ? StorageLocations.AssignedType(assignment, interner) : Stored(assignment.Target);
    }

    public static bool OwesThrough(Expression storage, IMistType type)
    {
        return SlotIdentity.OwesThrough(Through(storage), type, Declared(storage), OwnSlots.Path(storage));
    }

    private static Expression? Through(Expression target)
    {
        return target switch
        {
            MemberAccessExpression { Member: FieldResult or PropertyResult } member => member.Receiver,
            IndexExpression { Indexer: not null } index => index.Receiver,
            _ => null,
        };
    }

    public static SlotMeeting Meeting(Expression target, bool alike = false)
    {
        return new SlotMeeting(SlotCapture.Of(target), Alike: alike, Receiver: Through(target)) { Declared = Declared(target), Path = OwnSlots.Path(target) };
    }

    public static IMistType Stored(Expression target)
    {
        return target is MemberAccessExpression { IsConditional: true } && OptionalUnion.InnerType(target.Type) is { } stored
            && !OptionalUnion.ContainsVoid(Declared(target) ?? stored) ? stored : target.Type;
    }

    private static IMistType? Declared(Expression target)
    {
        return target switch
        {
            MemberAccessExpression { Member: FieldResult field } => field.Field.Type,
            MemberAccessExpression { Member: PropertyResult property } => property.Property.Type,
            IndexExpression { Indexer: { } indexer } => indexer.Type,
            _ => null,
        };
    }
}