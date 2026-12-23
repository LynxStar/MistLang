using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// When a derived struct keeps a copy of a default under a generated name for the bodies it absorbs. A copy is
/// <see cref="Refused"/> where C# cannot hold the default on that struct: no program asked for it there, so the absorbed
/// body runs the struct's own answer rather than have a valid program refused.
/// </summary>
internal static class KeptDefaults
{
    public static bool Refused(StructType derived, Method slot, IMistType closing)
    {
        return (slot.Modifiers.IsAsync && AsyncStructReceiver.RequiresLocation(slot, derived))
            || (derived.IsRef && BodyWalker.DescendantsAndSelf(slot.Body!).Any(HandsOutThis))
            || CallsForStorage(derived, slot, closing);
    }

    private static bool HandsOutThis(object node)
    {
        var receiver = node switch
        {
            MemberAccessExpression access => access.Receiver,
            IndexExpression index => index.Receiver,
            _ => null,
        };

        return BodyWalker.ChildrenOf(node).OfType<ThisExpression>().Any(self => !ReferenceEquals(self, receiver));
    }

    private static bool CallsForStorage(StructType derived, Method slot, IMistType closing)
    {
        var fillers = ConformanceAnalyzer.Fillers(derived).ToList();
        var reached = ConformanceAnalyzer.ReachedTypes([closing], interner: null, derived).ToList();

        return BodyWalker.DescendantsAndSelf(slot.Body!).Select(DefaultMemberDuplication.NamedOnThis).OfType<Method>().Distinct()
            .Any(called => reached.Find(each => ReferenceEquals(each.Abstract, called.DeclaringType)).Substitution is { } substitution
                && ConformanceAnswers.Method(called, substitution, fillers, mappings: null, interner: null, derived)?.Member is { DeclaringType: StructType } answer
                && AsyncStructReceiver.NeedsCell(answer) && !AsyncStructReceiver.HasInstanceForm(answer, derived));
    }
}