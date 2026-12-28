using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

internal static class StorageClosing
{
    public static IMistType Assigned(AssignmentExpression assignment, TypeInterner interner)
    {
        var write = SourceWrite.Of(assignment);
        return write.Coalescing ? StorageLocations.AssignedType(assignment, interner) : Stored(write.Target);
    }

    public static bool OwesThrough(Expression storage, IMistType type)
    {
        return SlotIdentity.OwesThrough(Through(storage), type, PlacePaths.Declaration(storage).Type, OwnSlots.Path(storage));
    }

    private static Expression? Through(Expression target)
    {
        return SourcePlace.Of(target).Through;
    }

    public static SlotMeeting Meeting(Expression target, bool alike = false)
    {
        var (type, site) = PlacePaths.Declaration(target);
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
            && !OptionalUnion.ContainsVoid(PlacePaths.Declaration(target).Type ?? stored) ? stored : target.Type;
    }

    public static (IMistType? Type, SyntaxNode? Site) Declaration(LookupResult? member)
    {
        return SourcePlace.MemberOf(member) switch
        {
            Field field => (field.Type, field.DeclarationNode),
            Property property => (property.Type, property.DeclarationNode),
            _ => default,
        };
    }
}