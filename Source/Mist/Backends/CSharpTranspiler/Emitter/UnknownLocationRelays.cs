using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed record UnknownLocationRelay(ClassType Owner, Method Method, IMistType? Closing, IReadOnlyList<LentParameter> Lent, string Name)
{
    public IReadOnlySet<int> Exact { get; } = Lent.Where(each => each.IsCollected || (!each.Parameter.Modifier.IsRef && !UnknownEntries.IsObject(each.Viewed)))
        .Select(each => Method.ParametersList.IndexOf(each.Parameter)).ToHashSet();
}

/// <param name="Viewed">
/// The parameter's type in the class's own parameters, except that each one the receiver closes with <c>unknown</c> is closed so.
/// Of a <c>params</c> parameter whose arguments the call lists, the type of one of them.
/// </param>
internal sealed record LentParameter(Parameter Parameter, IMistType Viewed, bool IsCollected);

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

    public static IEnumerable<IMistType> Lent => current?.SelectMany(relay => relay.Lent).Select(lent => lent.Parameter.Type)
        .SelectMany(type => TypeParameterOccurrences.In(type).Prepend(type)) ?? [];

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

    public static UnknownLocationRelay? Of(InvocationExpression call)
    {
        return current is { Count: > 0 } relays && Lending(call) is var (owner, closing, lent) ? Find(relays, owner, call.Method!, closing, lent) : null;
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

    private static (ClassType Owner, IMistType? Closing, IReadOnlyList<LentParameter> Lent)? Lending(InvocationExpression call)
    {
        if(call is not { Receiver: MemberAccessExpression access, Method: { DeclaringType: { } declaring } method }
            || method is { Modifiers: { IsStatic: true } or { IsRef: true } or { IsIntrinsic: true } or { IsClrProjected: true } }
            || DefaultSlots.ConcreteReceiver(access.Receiver.Type) is not ConstructedType { Definition: ClassType viewed } view
            || !UnknownViews.IsClosedWithUnknown(view)
            || (declaring as ClassType ?? (declaring is AbstractType ? viewed : null)) is not { } owner
            || Reached(call, method) is not { Count: > 0 } reached
            || ConstructionLowering.TracksCall(method))
        {
            return null;
        }

        var written = call.DefaultClosing is { } selected ? UnknownClosingRelays.Selected(view, method, selected)?.Closing : Closing(owner, method);
        var viewing = call.DefaultClosing is null ? Ancestry.SubstitutionTo(view, declaring, interner: null)
            : written is null ? null : TypeSubstitution.ForReceiver(call.DefaultClosing as ConstructedType);
        var viewedBy = viewing is null ? null : Viewed(owner, view);
        var lent = viewedBy is null ? []
            : reached.Select(parameter => (parameter, Collected: IsCollected(call, parameter) ? ValuePack.ElementOf(parameter) : null))
                .Select(each => new LentParameter(each.parameter, viewedBy.Apply(Written(written, each.Collected ?? each.parameter.Type), interner: null), each.Collected is not null))
                .Where(each => IsEntered(call, each, viewing!.Apply(each.Parameter.Type, interner: null), written)).ToList();
        return lent.Count == 0 ? null : (owner, written, lent);
    }

    private static TypeSubstitution? Viewed(ClassType owner, ConstructedType view)
    {
        if(Ancestry.SubstitutionTo(view, owner, interner: null) is not { } closing)
        {
            return null;
        }

        var unknown = owner.TypeParametersList.Select(parameter => (Parameter: parameter, Closed: closing.Apply(parameter, interner: null)))
            .Where(each => TypeParameterOccurrences.BearsUnknown(each.Closed)).ToList();
        return TypeSubstitution.ForParameters(unknown.ConvertAll(each => each.Parameter), unknown.ConvertAll(each => each.Closed));
    }

    private static bool IsEntered(InvocationExpression call, LentParameter lent, IMistType viewed, IMistType? closing)
    {
        var parameter = lent.Parameter;
        var written = Written(closing, parameter.Type);
        if(lent.IsCollected)
        {
            var element = Written(closing, ValuePack.ElementOf(parameter)!);
            var structured = UnknownEntries.HasParts(lent.Viewed, element);
            return (structured || (UnknownEntries.IsObject(lent.Viewed) && !UnknownEntries.IsObject(element)))
                && (!UnknownEntries.IsArray(written) || Arguments(call, parameter).Any(structured ? IsTypedByCSharp : IsHeldAsObject));
        }

        if(!parameter.IsFlattened && UnknownEntries.IsObject(viewed))
        {
            return !UnknownEntries.IsObject(written) && (parameter.Modifier.IsRef || Arguments(call, parameter).Any(IsHeldAsObject));
        }

        return !parameter.Modifier.IsRef && UnknownEntries.HasParts(lent.Viewed, written)
            && Arguments(call, parameter).Any(IsTypedByCSharp);
    }

    private static IEnumerable<Expression> Arguments(InvocationExpression call, Parameter parameter)
    {
        var parameters = call.Method!.ParametersList;
        return call.Arguments.Where((_, i) => ReferenceEquals(parameters.ElementAtOrDefault(ValuePack.SlotOf(parameters, call.Arguments.Count, i)), parameter));
    }

    private static bool IsCollected(InvocationExpression call, Parameter parameter)
    {
        return parameter.IsFlattened && BodyEmitter.Collected(call.Arguments, call.Method!.ParametersList, call.ParameterTypes) is not null;
    }

    private static bool IsTypedByCSharp(Expression argument)
    {
        return argument switch
        {
            TupleLiteralExpression => true,
            ImplicitConversionExpression { Operator: null } conversion => IsTypedByCSharp(conversion.Operand),
            CloneExpression clone => IsTypedByCSharp(clone.Source),
            _ => !BindsAtRunTime(argument),
        };
    }

    private static List<Parameter> Reached(InvocationExpression call, Method method)
    {
        return method.ParametersList.FindAll(parameter => TypeParameterOccurrences.In(parameter.Type).Any() && (parameter.Modifier.IsRef
            ? call.DefaultClosing is null && LendsLocation(parameter, method)
            : (!parameter.IsFlattened || ValuePack.ElementOf(parameter) is not null)
                && !LendingConvention.PassesLocation(parameter) && !AsyncLentLocations.TakesCell(method, parameter)));
    }

    private static bool LendsLocation(Parameter parameter, Method method)
    {
        return AsyncLentLocations.TakesCell(method, parameter)
            ? BodyEmitter.AsyncLoanProjection.Of(AsyncPromotion.Declaration(method), parameter) is null
            : ArgumentKeywords.For(parameter, method) == "ref " && !BorrowedCarrier.PassesLoan(parameter, method);
    }

    private static bool IsHeldAsObject(Expression argument)
    {
        return UnknownEntries.IsObject(argument.Type) && !BindsAtRunTime(argument);
    }

    private static bool BindsAtRunTime(object node)
    {
        return (node is Expression { Type: var type } && TypeParameterOccurrences.BearsUnknown(type) && TypeNameEmitter.Emit(type) == TypeNameEmitter.Dynamic)
            || (node is not (NewExpression or LambdaExpression) && BodyWalker.ChildrenOf(node).Any(BindsAtRunTime));
    }

    private static UnknownLocationRelay? Find(List<UnknownLocationRelay> relays, ClassType owner, Method method, IMistType? closing, IReadOnlyList<LentParameter> lent)
    {
        return relays.Find(relay => ReferenceEquals(relay.Owner, owner) && ReferenceEquals(relay.Method, method)
            && (closing is null ? relay.Closing is null : relay.Closing is not null && ContextKeys.Same(relay.Closing, closing)) && relay.Lent.Count == lent.Count
            && relay.Lent.Zip(lent).All(pair => ReferenceEquals(pair.First.Parameter, pair.Second.Parameter)
                && pair.First.IsCollected == pair.Second.IsCollected && ContextKeys.Same(pair.First.Viewed, pair.Second.Viewed)));
    }

    private sealed class Scope(List<UnknownLocationRelay>? enclosing) : IDisposable
    {
        public void Dispose()
        {
            current = enclosing;
        }
    }
}