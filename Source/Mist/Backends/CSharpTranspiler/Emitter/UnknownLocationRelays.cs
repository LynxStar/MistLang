using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed record UnknownLocationRelay(ClassType Owner, Method Method, IReadOnlyList<Parameter> Lent, string Name);

/// <summary>
/// A location lent to a parameter typed by the closing of a receiver closed with <c>unknown</c> is spelled
/// <c>object</c>, and the runtime binder matches a by-ref argument only on its exact type. The call names a relay
/// that takes the location as <c>object</c> inside the class, where the closing has a name. Only a closing that is
/// <c>object</c> itself is lent the caller's own location; for any other the relay lends a typed copy, because a closure
/// may store another type in the location during the call. The copy is stored back only if its bits changed, so a write
/// made to the location meanwhile is lost only to a member that also wrote; until the call ends, a member lent a copy
/// and the location do not see each other's writes, nor do two copies of one location.
/// </summary>
internal static class UnknownLocationRelays
{
    [ThreadStatic]
    private static List<UnknownLocationRelay>? current;

    public static IEnumerable<IMistType> Lent => current?.SelectMany(relay => relay.Lent).Select(parameter => parameter.Type) ?? [];

    public static IDisposable Enter(IEnumerable<object> nodes)
    {
        var enclosing = current;
        var relays = new List<UnknownLocationRelay>();

        foreach(var node in nodes)
        {
            if(node is InvocationExpression { Receiver: MemberAccessExpression access, Method: { } method, DefaultClosing: null }
                && Lending(access.Receiver.Type, method) is var (owner, lent) && Find(relays, owner, method, lent) is null)
            {
                relays.Add(new UnknownLocationRelay(owner, method, lent, IdentifierSpelling.Generated($"__{method.Name}_lent", $"{relays.Count}")));
            }
        }

        current = relays;
        return new Scope(enclosing);
    }

    public static string? Name(IMistType? receiver, object? selected)
    {
        return current is { Count: > 0 } relays && receiver is not null && selected is Method method
            && Lending(receiver, method) is var (owner, lent) ? Find(relays, owner, method, lent)?.Name : null;
    }

    public static void Emit(ClassType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        foreach(var relay in current?.FindAll(each => ReferenceEquals(each.Owner, type)) ?? [])
        {
            UnknownClosingRelays.EmitCopies(relay.Method, Closing(relay.Owner, relay.Method), type, relay.Name, relay.Lent, writer, diagnostics, ref anyEmitted);
        }
    }

    private static IMistType? Closing(ClassType owner, Method method)
    {
        return method.DeclaringType is AbstractType contract
            ? QualifiedAnswers.Reached(owner).First(each => ReferenceEquals(each.Abstract, contract)).Closing : null;
    }

    private static IMistType Written(ClassType owner, Method method, IMistType type)
    {
        return Closing(owner, method) is ConstructedType reached ? TypeSubstitution.ForReceiver(reached).Apply(type, interner: null) : type;
    }

    private static bool IsObject(IMistType type)
    {
        return TypeParameterOccurrences.BearsUnknown(type) && TypeNameEmitter.Emit(type) is "object" or TypeNameEmitter.Dynamic;
    }

    private static (ClassType Owner, IReadOnlyList<Parameter> Lent)? Lending(IMistType receiver, Method method)
    {
        if(method is { Modifiers: { IsStatic: true } or { IsRef: true } or { IsIntrinsic: true } or { IsClrProjected: true } }
            || method.DeclaringType is not { } declaring
            || !method.ParametersList.Exists(parameter => parameter.Modifier.IsRef)
            || DefaultSlots.ConcreteReceiver(receiver) is not ConstructedType { Definition: ClassType viewed } view
            || !UnknownViews.IsClosedWithUnknown(view)
            || (declaring as ClassType ?? (declaring is AbstractType ? viewed : null)) is not { } owner
            || Ancestry.SubstitutionTo(view, declaring, interner: null) is not { } closing
            || AsyncPromotion.EmitsAsync(method) || ConstructionLowering.TracksCall(method))
        {
            return null;
        }

        var lent = method.ParametersList.FindAll(parameter => parameter.Modifier.IsRef
            && ArgumentKeywords.For(parameter, method) == "ref " && !BorrowedCarrier.PassesLoan(parameter, method)
            && IsObject(closing.Apply(parameter.Type, interner: null)) && !IsObject(Written(owner, method, parameter.Type)));
        return lent.Count == 0 ? null : (owner, lent);
    }

    private static UnknownLocationRelay? Find(List<UnknownLocationRelay> relays, ClassType owner, Method method, IReadOnlyList<Parameter> lent)
    {
        return relays.Find(relay => ReferenceEquals(relay.Owner, owner) && ReferenceEquals(relay.Method, method) && relay.Lent.SequenceEqual(lent));
    }

    private sealed class Scope(List<UnknownLocationRelay>? enclosing) : IDisposable
    {
        public void Dispose()
        {
            current = enclosing;
        }
    }
}