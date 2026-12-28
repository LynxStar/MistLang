using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

internal static class StorageClosing
{
    public static IMistType Assigned(AssignmentExpression assignment, TypeInterner interner)
    {
        return assignment.IsCoalescing ? StorageLocations.AssignedType(assignment, interner) : Stored(assignment.Target);
    }

    public static bool OwesThrough(Expression storage, IMistType type)
    {
        return SlotIdentity.OwesThrough(Through(storage), type, Declaration(storage).Type, OwnSlots.Path(storage));
    }

    private static Expression? Through(Expression target)
    {
        return SourcePlace.Of(target).Through;
    }

    public static SlotMeeting Meeting(Expression target, bool alike = false)
    {
        var (type, site) = Declaration(target);
        return new SlotMeeting(SlotCapture.Of(target), Alike: alike, Receiver: Through(target))
        {
            Declared = type,
            Path = OwnSlots.Path(target),
            TargetSite = site,
        };
    }

    public static IMistType Stored(Expression target)
    {
        return target is MemberAccessExpression { IsConditional: true } && OptionalUnion.InnerType(target.Type) is { } stored
            && !OptionalUnion.ContainsVoid(Declaration(target).Type ?? stored) ? stored : target.Type;
    }

    private static (IMistType? Type, SyntaxNode? Site) Declaration(Expression target)
    {
        return SourcePlace.Of(target) switch
        {
            { Field: { } field } => (field.Type, field.DeclarationNode),
            { Property: { } property } => (property.Type, property.DeclarationNode),
            { Indexer: { } indexer } => (indexer.Type, indexer.DeclarationNode),
            { Local: { } local, Site: LocalReferenceExpression reference } => (local.Type, SlotIdentity.LocalSite(reference)),
            _ => default,
        };
    }

    public static (IMistType? Type, SyntaxNode? Site) Declaration(LookupResult? member)
    {
        return member switch
        {
            FieldResult field => (field.Field.Type, field.Field.DeclarationNode),
            PropertyResult property => (property.Property.Type, property.Property.DeclarationNode),
            _ => default,
        };
    }
}