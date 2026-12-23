using Mist.Backends.CSharpTranspiler.Lowering;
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
    public bool IsExact => Lent is { Viewed: var viewed } && !UnknownEntries.IsObject(viewed);
}

/// <summary>
/// What <see cref="UnknownLocationRelays"/> does for a call, for an indexer whose index is held as <c>unknown</c> and for an
/// indexer or a property that returns a location. C# can name neither with an argument to cast, so the relay is a method. For an indexer
/// that returns a value it answers an object whose <c>Value</c> reads and writes the element, which leaves an assignment or a
/// compound assignment one place to name and evaluates the receiver and the index once.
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

        foreach(var node in nodes)
        {
            if(node is Expression access && Lending(access) is { } lending && Find(relays, lending) is null)
            {
                relays.Add(lending with { Name = IdentifierSpelling.Generated("__accessor_lent", $"{relays.Count}") });
            }
        }

        current = relays;
        return new Scope(enclosing);
    }

    public static UnknownAccessorRelay? Of(Expression access)
    {
        return current is { Count: > 0 } relays && Lending(access) is { } lending ? Find(relays, lending) : null;
    }

    public static void Emit(ClassType type, CSharpWriter writer, ref bool anyEmitted)
    {
        foreach(var relay in current?.FindAll(each => ReferenceEquals(each.Owner, type)) ?? [])
        {
            using var closed = relay.Closing is ConstructedType closing ? TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(closing)) : null;
            var target = relay.Closing is { } selected ? $"(({TypeNameEmitter.Emit(SlotLift.Base(selected, type) ?? selected)})this)" : "this";
            TypeEmitter.SeparateMember(writer, ref anyEmitted);
            if(relay.Member is Indexer indexer)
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
            writer.WriteLine($"var entered = {(relay.Lent is { Viewed: var viewed } ? UnknownEntries.Enter("index", viewed, key.Type) : erased ? UnknownEntries.Cast("index", key.Type) : "index")};");
            writer.WriteLine($"return {(relay.Returned == UnknownReturn.Declared ? Place(indexer, element) : UnknownReturns.Answer(relay.Returned, indexer.Type, element))};");
        }
    }

    private static string Place(Indexer indexer, string element)
    {
        var (hidden, written) = (UnknownClosingRelays.Restricted(indexer.Type), TypeNameEmitter.Emit(indexer.Type));
        return UnknownEntries.Element(
            hidden ? "object" : written,
            indexer.Getter is null ? null : $"() => {element}",
            indexer.Setter is null or { IsInit: true } ? null : $"value => {element} = {(hidden ? $"({written})" : "")}value");
    }

    private static UnknownAccessorRelay? Lending(Expression access)
    {
        return access switch
        {
            IndexExpression { Indexer: { ParametersList: [var key], Modifiers: { IsIntrinsic: false, IsClrProjected: false } } indexer, ParameterType: not null } index
                when !AsyncPromotion.IsPromoted(indexer.Getter) && !AsyncPromotion.IsPromoted(indexer.Setter) && !RefStructs.Is(TypeNameEmitter.Closed(indexer.Type)) =>
                Lending(index.Receiver.Type, indexer.DeclaringType, indexer, UnknownReturns.Of(indexer.Modifiers, index.Type, isConditional: false), (key, index.Index)),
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