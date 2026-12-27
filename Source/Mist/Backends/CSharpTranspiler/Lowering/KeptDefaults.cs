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
/// body runs the struct's own answer rather than have a valid program refused. A default the struct restates under its
/// public name is kept as well for the ancestors in <see cref="Rivalled"/>, whose calls C# would choose again.
/// </summary>
internal static class KeptDefaults
{
    public static bool IsPublic(RestatedDefault entry)
    {
        return entry is { Explicit: false, GeneratedName: null, RoutedClosing: false, NeedsAsyncStorage: false };
    }

    public static bool Refused(StructType derived, Method slot, IMistType closing)
    {
        return (slot.Modifiers.IsAsync && AsyncStructReceiver.RequiresLocation(slot, derived))
            || (derived.IsRef && BodyWalker.DescendantsAndSelf(slot.Body!).Any(BoxesThis))
            || CallsForStorage(derived, slot, closing);
    }

    public static List<StructType> Rivalled(StructType derived, Method slot, IReadOnlyList<RestatedDefault> restated)
    {
        var rivals = restated.Where(entry => IsPublic(entry) && AbsorbedOverloads.Rivals(entry.Method, slot)).Select(entry => entry.Method.DeclaringType).ToList();
        var rivalled = new List<StructType>();
        var hidden = false;

        foreach(var link in ConformanceAnalyzer.ReceiverChain(derived))
        {
            if(!ReferenceEquals(link.Type, derived) && link.Type is StructType ancestor && (hidden || (rivals.Count > 0 && Lacks(ancestor, rivals))))
            {
                rivalled.Add(ancestor);
            }

            hidden |= link.Type.MethodsList.Exists(method => AbsorbedOverloads.Rivals(method, slot));
        }

        return rivalled;
    }

    private static bool Lacks(StructType ancestor, List<MemberType?> owners)
    {
        var reached = ConformanceAnalyzer.ReachedTypes(AbsorbedAbstracts.WithWithheld(ancestor), interner: null, ancestor).Select(each => each.Abstract).ToList();
        return owners.Exists(owner => !reached.Exists(each => ReferenceEquals(each, owner)));
    }

    private static bool BoxesThis(object node)
    {
        if(node is FunctionReferenceExpression { Receiver: null, Method: { Modifiers.IsStatic: false, DeclaringType: not null } }
            or InvocationExpression { Method: { Name: not ("ToString" or "GetType"), DeclaringType: not AbstractType }, Receiver: MemberAccessExpression { Receiver: ThisExpression } })
        {
            return true;
        }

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
                && ConformanceAnswers.Method(EmissionFlow.Graphs.Clones, called, substitution, fillers, mappings: null, interner: null, derived)?.Member is { DeclaringType: StructType } answer
                && AsyncStructReceiver.NeedsCell(answer) && !AsyncStructReceiver.HasInstanceForm(answer, derived));
    }
}