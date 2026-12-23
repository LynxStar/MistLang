using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed record UnknownLocationRelay(ClassType Owner, Method Method, IMistType? Closing, IReadOnlyList<Parameter> Lent, string Name);

/// <summary>
/// A value or a location passed to a parameter typed by the closing of a receiver closed with <c>unknown</c> is spelled
/// <c>object</c>, and the runtime binder matches an argument that is not <c>dynamic</c> by that static type. The call names
/// a relay that takes <c>object</c> inside the class, where the closing has a name, and casts there. An argument the binder
/// already reads as <c>dynamic</c> is left to it. An async member's location is the cell that stores it. Only a closing that is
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
            if(node is InvocationExpression { Method: { } method } call && Lending(call) is var (owner, closing, lent) && Find(relays, owner, method, closing, lent) is null)
            {
                relays.Add(new UnknownLocationRelay(owner, method, closing, lent, IdentifierSpelling.Generated($"__{method.Name}_lent", $"{relays.Count}")));
            }
        }

        current = relays;
        return new Scope(enclosing);
    }

    public static string? Name(InvocationExpression call)
    {
        return current is { Count: > 0 } relays && Lending(call) is var (owner, closing, lent) ? Find(relays, owner, call.Method!, closing, lent)?.Name : null;
    }

    public static void Emit(ClassType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        foreach(var relay in current?.FindAll(each => ReferenceEquals(each.Owner, type)) ?? [])
        {
            UnknownClosingRelays.EmitCopies(relay.Method, relay.Closing, type, relay.Name, relay.Lent, writer, diagnostics, ref anyEmitted);
        }
    }

    private static IMistType? Closing(ClassType owner, Method method)
    {
        return method.DeclaringType is AbstractType contract
            ? QualifiedAnswers.Reached(owner).First(each => ReferenceEquals(each.Abstract, contract)).Closing : null;
    }

    private static IMistType Written(IMistType? closing, IMistType type)
    {
        return closing is ConstructedType reached ? TypeSubstitution.ForReceiver(reached).Apply(type, interner: null) : type;
    }

    private static bool IsObject(IMistType type)
    {
        return TypeParameterOccurrences.BearsUnknown(type) && TypeNameEmitter.Emit(type) is "object" or "object?" or TypeNameEmitter.Dynamic;
    }

    private static (ClassType Owner, IMistType? Closing, IReadOnlyList<Parameter> Lent)? Lending(InvocationExpression call)
    {
        if(call is not { Receiver: MemberAccessExpression access, Method: { DeclaringType: { } declaring } method }
            || method is { Modifiers: { IsStatic: true } or { IsRef: true } or { IsIntrinsic: true } or { IsClrProjected: true } }
            || Reached(call, method) is not { Count: > 0 } reached
            || DefaultSlots.ConcreteReceiver(access.Receiver.Type) is not ConstructedType { Definition: ClassType viewed } view
            || !UnknownViews.IsClosedWithUnknown(view)
            || (declaring as ClassType ?? (declaring is AbstractType ? viewed : null)) is not { } owner
            || ConstructionLowering.TracksCall(method))
        {
            return null;
        }

        var written = call.DefaultClosing is { } selected ? UnknownClosingRelays.Selected(view, method, selected)?.Closing : Closing(owner, method);
        var viewing = call.DefaultClosing is null ? Ancestry.SubstitutionTo(view, declaring, interner: null)
            : written is null ? null : TypeSubstitution.ForReceiver(call.DefaultClosing as ConstructedType);
        var lent = viewing is null ? []
            : reached.FindAll(parameter => IsObject(viewing.Apply(parameter.Type, interner: null)) && !IsObject(Written(written, parameter.Type)));
        return lent.Count == 0 ? null : (owner, written, lent);
    }

    private static List<Parameter> Reached(InvocationExpression call, Method method)
    {
        var parameters = method.ParametersList;
        var held = Enumerable.Range(0, call.Arguments.Count).Where(i => IsHeldAsObject(call.Arguments[i]))
            .Select(i => parameters.ElementAtOrDefault(ValuePack.SlotOf(parameters, call.Arguments.Count, i))).ToList();
        return parameters.FindAll(parameter => parameter.Modifier.IsRef
            ? call.DefaultClosing is null && LendsLocation(parameter, method)
            : !parameter.IsFlattened && held.Contains(parameter) && !LendingConvention.PassesLocation(parameter) && !AsyncLentLocations.TakesCell(method, parameter));
    }

    private static bool LendsLocation(Parameter parameter, Method method)
    {
        return AsyncLentLocations.TakesCell(method, parameter)
            ? BodyEmitter.AsyncLoanProjection.Of(AsyncPromotion.Declaration(method), parameter) is null
            : ArgumentKeywords.For(parameter, method) == "ref " && !BorrowedCarrier.PassesLoan(parameter, method);
    }

    private static bool IsHeldAsObject(Expression argument)
    {
        return IsObject(argument.Type) && !BindsAtRunTime(argument);
    }

    private static bool BindsAtRunTime(object node)
    {
        return (node is Expression { Type: var type } && TypeParameterOccurrences.BearsUnknown(type) && TypeNameEmitter.Emit(type) == TypeNameEmitter.Dynamic)
            || (node is not (NewExpression or LambdaExpression) && BodyWalker.ChildrenOf(node).Any(BindsAtRunTime));
    }

    private static UnknownLocationRelay? Find(List<UnknownLocationRelay> relays, ClassType owner, Method method, IMistType? closing, IReadOnlyList<Parameter> lent)
    {
        return relays.Find(relay => ReferenceEquals(relay.Owner, owner) && ReferenceEquals(relay.Method, method)
            && (closing is null ? relay.Closing is null : relay.Closing is not null && ContextKeys.Same(relay.Closing, closing)) && relay.Lent.SequenceEqual(lent));
    }

    private sealed class Scope(List<UnknownLocationRelay>? enclosing) : IDisposable
    {
        public void Dispose()
        {
            current = enclosing;
        }
    }
}