using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed record UnknownAccessorRelay(ClassType Owner, object Member, IMistType? Closing, LentParameter? Lent, UnknownReturn Returned, string Name)
{
    public PropertyAccessor? Suspending { get; init; }

    public bool IsExact => Lent is { Viewed: var viewed } && !UnknownEntries.IsObject(viewed);
}

/// <summary>
/// What <see cref="UnknownLocationRelays"/> does for a call, for an indexer whose index is held as <c>unknown</c> and for an
/// indexer or a property that returns a location. C# can name neither with an argument to cast, so the relay is a method. For an indexer
/// that returns a value it answers an object whose <c>Value</c> reads and writes the element, which leaves an assignment or a
/// compound assignment one place to name and evaluates the receiver and the index once. An accessor that awaits is a method of its
/// own, so its relay answers the task that method returns.
/// </summary>
internal static class UnknownAccessorRelays
{
    [ThreadStatic]
    private static List<UnknownAccessorRelay>? current;

    public static IEnumerable<IMistType> Lent => current?.Select(relay => relay.Lent?.Parameter.Type).OfType<IMistType>()
        .SelectMany(type => TypeParameterOccurrences.In(type).Prepend(type)) ?? [];

    public static IDisposable Enter(IEnumerable<object> nodes)
    {
        var enclosing = current;
        var relays = new List<UnknownAccessorRelay>();
        var uses = nodes.OfType<Expression>().ToList();
        var assigned = uses.OfType<AssignmentExpression>().Select(assignment => assignment.Target).ToHashSet(ReferenceEqualityComparer.Instance);

        foreach(var use in uses.Where(use => !assigned.Contains(use)))
        {
            var suspending = AsyncAccessors.IsUse(use) ? AsyncAccessors.Called(use) : null;
            if(Lending(use is AssignmentExpression assignment ? assignment.Target : use, suspending) is { } lending && Find(relays, lending) is null)
            {
                relays.Add(lending with { Name = IdentifierSpelling.Generated("__accessor_lent", $"{relays.Count}") });
            }
        }

        current = relays;
        return new Scope(enclosing);
    }

    public static UnknownAccessorRelay? Of(Expression access, PropertyAccessor? suspending = null)
    {
        return current is { Count: > 0 } relays && Lending(access, suspending) is { } lending ? Find(relays, lending) : null;
    }

    public static void Emit(ClassType type, CSharpWriter writer, ref bool anyEmitted)
    {
        foreach(var relay in current?.FindAll(each => ReferenceEquals(each.Owner, type)) ?? [])
        {
            using var closed = relay.Closing is ConstructedType closing ? TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(closing)) : null;
            var target = relay.Closing is { } selected ? $"(({TypeNameEmitter.Emit(SlotLift.Base(selected, type) ?? selected)})this)" : "this";
            TypeEmitter.SeparateMember(writer, ref anyEmitted);
            if(relay is { Member: Indexer awaited, Suspending: { } suspending })
            {
                EmitSuspending(relay, awaited, suspending, writer);
            }
            else if(relay.Member is Indexer indexer)
            {
                EmitElement(relay, indexer, target, writer);
            }
            else if(relay.Member is Property property)
            {
                writer.WriteLine($"internal object {relay.Name}() => {UnknownReturns.Answer(relay.Returned, property.Type, $"{target}.{IdentifierSpelling.Of(property.Name)}")};");
            }
        }
    }

    private static void EmitElement(UnknownAccessorRelay relay, Indexer indexer, string target, CSharpWriter writer)
    {
        var key = indexer.ParametersList[0];
        var erased = relay.Lent is not null || UnknownClosingRelays.Restricted(key.Type);
        var marker = OverloadNames.Marker(indexer) is { } named ? $"{OverloadNames.MarkerArgument(named)}, " : "";
        var element = $"{target}[{marker}entered]";
        writer.WriteLine($"internal object {relay.Name}({(erased ? "object" : TypeNameEmitter.Emit(key.Type))} index)");
        using(writer.Block())
        {
            writer.WriteLine($"var entered = {Entered(relay, key, erased)};");
            writer.WriteLine($"return {(relay.Returned == UnknownReturn.Declared ? Place(indexer, element) : UnknownReturns.Answer(relay.Returned, indexer.Type, element))};");
        }
    }

    private static void EmitSuspending(UnknownAccessorRelay relay, Indexer indexer, PropertyAccessor accessor, CSharpWriter writer)
    {
        var (key, hidden) = (indexer.ParametersList[0], UnknownClosingRelays.Restricted(indexer.Type));
        var (written, writes) = (TypeNameEmitter.Emit(indexer.Type), ReferenceEquals(accessor, indexer.Setter));
        var answered = hidden ? "object" : $"{TypeNames.Of("System.Threading.Tasks.Task")}<{written}>";
        writer.WriteLine($"internal {answered} {relay.Name}(object index{(writes ? $", {(hidden ? "object" : written)} value" : "")})"
            + $" => this.{AsyncAccessors.Name(indexer, accessor)}({Entered(relay, key, erased: true)}{(writes ? $", {(hidden ? $"({written})" : "")}value" : "")});");
    }

    private static string Entered(UnknownAccessorRelay relay, Parameter key, bool erased)
    {
        return relay.Lent is { Viewed: var viewed } ? UnknownEntries.Enter("index", viewed, key.Type) : erased ? UnknownEntries.Cast("index", key.Type) : "index";
    }

    private static string Place(Indexer indexer, string element)
    {
        var (hidden, written) = (UnknownClosingRelays.Restricted(indexer.Type), TypeNameEmitter.Emit(indexer.Type));
        return UnknownEntries.Element(
            hidden ? "object" : written,
            indexer.Getter is null || AsyncPromotion.IsPromoted(indexer.Getter) ? null : $"() => {element}",
            indexer.Setter is null or { IsInit: true } || AsyncPromotion.IsPromoted(indexer.Setter) ? null : $"value => {element} = {(hidden ? $"({written})" : "")}value");
    }

    private static UnknownAccessorRelay? Lending(Expression access, PropertyAccessor? suspending)
    {
        return access switch
        {
            IndexExpression { Indexer: { ParametersList: [var key], Modifiers: { IsIntrinsic: false, IsClrProjected: false } } indexer, ParameterType: not null } index
                when !RefStructs.Is(TypeNameEmitter.Closed(indexer.Type)) && (suspending is null || ConstructionLowering.ConstructionSetter(indexer) != suspending) =>
                Lending(index.Receiver.Type, indexer.DeclaringType, indexer, UnknownReturns.Of(indexer.Modifiers, index.Type, isConditional: false), (key, index.Index))
                    is { } lending ? lending with { Suspending = suspending } : null,
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers: { IsRef: true, IsStatic: false, IsIntrinsic: false, IsClrProjected: false } } property } } read
                when !AsyncPromotion.IsPromoted(property.Getter) =>
                Lending(read.Receiver.Type, property.DeclaringType, property, UnknownReturns.Of(property.Modifiers, read.Type, read.IsConditional), null),
            _ => null,
        };
    }

    private static UnknownAccessorRelay? Lending(
        IMistType receiver, MemberType? declaring, object member, UnknownReturn returned, (Parameter Parameter, Expression Index)? key)
    {
        if(DefaultSlots.ConcreteReceiver(receiver) is not ConstructedType { Definition: ClassType viewed } view
            || !UnknownViews.IsClosedWithUnknown(view)
            || (declaring as ClassType ?? (declaring is AbstractType ? viewed : null)) is not { } owner)
        {
            return null;
        }

        var closing = UnknownLocationRelays.Closing(owner, declaring);
        LentParameter? lent = null;
        if(key is var (parameter, index) && UnknownLocationRelays.Viewed(owner, view) is { } viewedBy)
        {
            var entering = new LentParameter(parameter, viewedBy.Apply(UnknownLocationRelays.Written(closing, parameter.Type), interner: null), IsCollected: false);
            lent = UnknownLocationRelays.IsEntered([index], entering, entering.Viewed, closing) ? entering : null;
        }

        return lent is null && returned == UnknownReturn.Declared ? null : new UnknownAccessorRelay(owner, member, closing, lent, returned, "");
    }

    private static UnknownAccessorRelay? Find(List<UnknownAccessorRelay> relays, UnknownAccessorRelay lending)
    {
        return relays.Find(relay => ReferenceEquals(relay.Owner, lending.Owner) && ReferenceEquals(relay.Member, lending.Member) && relay.Returned == lending.Returned
            && ReferenceEquals(relay.Suspending, lending.Suspending)
            && (lending.Lent is null ? relay.Lent is null : relay.Lent is not null && ContextKeys.Same(relay.Lent.Viewed, lending.Lent.Viewed)));
    }

    private sealed class Scope(List<UnknownAccessorRelay>? enclosing) : IDisposable
    {
        public void Dispose()
        {
            current = enclosing;
        }
    }
}