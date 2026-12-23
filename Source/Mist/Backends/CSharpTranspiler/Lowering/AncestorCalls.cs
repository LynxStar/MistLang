using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Whether a struct that qualifies a slot again still needs the qualified member it inherits. C# copies the bodies of its
/// ancestors into it, and one that calls the slot on itself runs the answer it has where it is written
/// (<see cref="QualifiedAnswers.Qualifying"/>), so that member is copied beside the struct's own.
/// </summary>
internal static class AncestorCalls
{
    public static bool Keep(ConcreteType qualifying, object inherited)
    {
        if(qualifying is not StructType || inherited is not (Method { ImplementedClosing: not null } or Property { ImplementedClosing: not null }))
        {
            return false;
        }

        var ancestors = ConformanceAnalyzer.ReceiverChain(qualifying).Skip(1).Select(link => link.Type).ToList();
        var declaring = ancestors.FindIndex(ancestor => ancestor.MethodsList.Exists(own => ReferenceEquals(own, inherited))
            || ancestor.PropertiesList.Exists(own => ReferenceEquals(own, inherited)));

        return ancestors.Take(declaring + 1).Any(ancestor => SourceBodies.OfMembers(ancestor)
            .Any(body => BodyWalker.DescendantsAndSelf(body.Root).Any(node => Names(SlotOnSelf(node), inherited))));
    }

    private static object? SlotOnSelf(object node)
    {
        var selected = node switch
        {
            MethodReferenceExpression bare => bare.Method,
            FunctionReferenceExpression group when QualifiedCall.OnSelf(group.Receiver) => group.Method,
            InvocationExpression { Receiver: MemberAccessExpression access } call when QualifiedCall.OnSelf(access.Receiver) => call.Method,
            PropertyReferenceExpression bare => bare.Property,
            MemberAccessExpression { Member: PropertyResult read } access when QualifiedCall.OnSelf(access.Receiver) => read.Property,
            _ => (object?)null,
        };

        return QualifiedAnswers.SlotOwner(selected) is null ? null : selected;
    }

    private static bool Names(object? selected, object inherited)
    {
        return (selected, inherited) switch
        {
            (Method slot, Method member) => slot.Name == member.Name,
            (Property slot, Property member) => slot.Name == member.Name,
            _ => false,
        };
    }
}