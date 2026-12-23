using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed record UnknownPlaceRelay(ConcreteType Owner, IReadOnlyList<MemberAccessExpression> Path, IMistType Stored, string Name);

internal sealed record UnknownPlaceRoute(Expression Root, IMistType? As, UnknownPlaceRelay? Relay, bool IsStored = false);

/// <summary>
/// A field of a struct or a tuple read through a <c>dynamic</c> receiver is a boxed copy, so a write to it, or by one of its
/// members, would be lost, and no <c>ref</c> to it can be taken. Where <see cref="UnknownViewPlaces"/> finds such a write the
/// receiver is cast to the type C# can name, or else to an interface the declaration implements that answers the
/// outermost field with a named type by reference. A struct closed with <c>unknown</c> is held boxed, and an interface reaches it in its
/// box. A field that is only read, or stored whole, is left to the runtime binder. A route with neither a type nor a relay is a
/// write nothing reaches, which is refused. One that is stored takes a value that awaits, before it reaches the place.
/// </summary>
internal static class UnknownPlaceRelays
{
    [ThreadStatic]
    private static Dictionary<Expression, UnknownPlaceRoute>? routes;

    [ThreadStatic]
    private static List<UnknownPlaceRelay>? current;

    public static bool Used => current is { Count: > 0 };

    public static IDisposable Enter(IEnumerable<object> nodes)
    {
        var scope = new Scope(routes, current);
        (routes, current) = (new(ReferenceEqualityComparer.Instance), []);

        foreach(var written in nodes.SelectMany(node => UnknownViewPlaces.Written(node).Select(place => (Node: node, Place: place))))
        {
            Plan(written.Node, written.Place);
        }

        return scope;
    }

    public static UnknownPlaceRoute? Of(Expression place)
    {
        return routes?.GetValueOrDefault(place) is { } route && !(route.Root is LocalReferenceExpression { Local: var local } && ViewedStructs.IsUnboxed(local)) ? route : null;
    }

    public static bool IsRelayed(Expression place)
    {
        return Of(place) is { Relay: not null, IsStored: false };
    }

    public static MemberAccessExpression? Within(Expression target)
    {
        return UnknownViewPlaces.PathOf(target).Fields.FirstOrDefault(IsRelayed);
    }

    public static IEnumerable<string> Bases(MemberType type)
    {
        return Answered(type).Select(Spelled);
    }

    public static string Spelled(UnknownPlaceRelay relay)
    {
        return Spelled(relay, relay.Stored);
    }

    public static string Spelled(UnknownPlaceRelay relay, IMistType stored)
    {
        return $"{TypeNames.Of(relay.Name)}<{TypeNameEmitter.Emit(stored)}>";
    }

    public static void EmitAnswers(MemberType type, CSharpWriter writer, ref bool anyEmitted)
    {
        foreach(var relay in Answered(type))
        {
            var place = $"this.{string.Join(".", relay.Path.Select(field => IdentifierSpelling.Of(TupleMemberNames.For(field))))}";
            var location = type is StructType ? $"{TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in {place})" : place;
            writer.WriteLine($"ref {TypeNameEmitter.Emit(relay.Stored)} {Spelled(relay)}.At => ref {location};");
            anyEmitted = true;
        }
    }

    public static void Emit(CSharpWriter writer)
    {
        foreach(var relay in current ?? [])
        {
            writer.WriteLine($"internal interface {relay.Name}<TValue> {{ ref TValue At {{ get; }} TValue Store(TValue value) => At = value; }}");
        }
    }

    private static IEnumerable<UnknownPlaceRelay> Answered(MemberType type)
    {
        return current?.Where(relay => ReferenceEquals(relay.Owner, type)) ?? [];
    }

    private static void Plan(object node, WrittenPlace written)
    {
        if(!written.IsLost && node is InvocationExpression call && ReferenceEquals(Operands.ReceiverOf(call), written.Place) && call.Arguments.Any(BodyEmitter.ContainsAwait))
        {
            return;
        }

        var (root, fields) = UnknownViewPlaces.PathOf(written.Place);
        if(root is IndexExpression { Indexer: null, Slice: null } element && StorageLocations.HoldsElements(element.Receiver.Type) && TypeNameEmitter.IsNamed(root.Type))
        {
            if((fields.Count > 0 || !IsStored(node, written.Place)) && IsLeft(element.Receiver))
            {
                _ = routes!.TryAdd(element, new UnknownPlaceRoute(element.Receiver, element.Receiver.Type, null));
            }

            return;
        }

        if(fields.Count == 0 || (fields.Count == 1 && IsStored(node, written.Place)))
        {
            return;
        }

        if(TypeNameEmitter.IsNamed(root.Type))
        {
            if(IsLeft(root) && !OwnedTypes.IsValueHolder(root.Type))
            {
                _ = routes!.TryAdd(fields[0], new UnknownPlaceRoute(root, root.Type, null));
            }

            return;
        }

        if(DefaultSlots.ConcreteReceiver(root.Type) is not ConstructedType { Definition: ConcreteType viewed } view || viewed is StructType { IsRef: true }
            || fields[0].Member is not FieldResult { Field: { DeclaringType: { } declaring } outer } found)
        {
            return;
        }

        if(viewed is ClassType && !ReferenceEquals(declaring, viewed) && outer.Modifiers.Accessibility != Accessibility.Protected && Named(view, declaring) is { } inherited)
        {
            _ = routes!.TryAdd(fields[0], new UnknownPlaceRoute(root, inherited, null));
            return;
        }

        var stores = node is AssignmentExpression { IsCoalescing: false } assignment && ReferenceEquals(assignment.Target, fields[^1])
            && BodyEmitter.ContainsAwait(assignment.Value) && TypeNameEmitter.IsNamed(fields[^1].Type) && !BodyEmitter.NeedsLocation(assignment);
        var at = stores ? fields.Count - 1 : fields.ToList().FindIndex(field => TypeNameEmitter.IsNamed(field.Type));
        if(SlotBases.Answered(root.Type) is not null && TypeNameEmitter.IsNamed(fields[0].Type))
        {
            return;
        }

        var path = fields.Take(at + 1).ToList();
        if(at < 0 || !path.TrueForAll(IsWritable) || (viewed is StructType ? viewed : declaring as ClassType) is not { Assembly.HasMistSource: true } owner)
        {
            if(written.IsLost && fields.All(IsWritable))
            {
                _ = routes!.TryAdd(fields[^1], new UnknownPlaceRoute(root, null, null));
            }

            return;
        }

        var stored = owner is StructType ? BaseMembers.Inner(owner, found.BaseConstructions).Apply(outer.Type, interner: null) : outer.Type;
        stored = path.Skip(1).Aggregate(stored, Held);
        var relay = current!.Find(each => ReferenceEquals(each.Owner, owner) && each.Path.Select(Key).SequenceEqual(path.Select(Key)));
        if(relay is null)
        {
            relay = new UnknownPlaceRelay(owner, path, stored, $"MistǀPlace{current.Count}");
            current.Add(relay);
        }

        _ = routes!.TryAdd(path[^1], new UnknownPlaceRoute(root, null, relay, stores));
    }

    private static bool IsStored(object node, Expression place)
    {
        return node switch
        {
            AssignmentExpression assignment => ReferenceEquals(assignment.Target, place) && !BodyEmitter.RebindsCapturedStorage(place),
            CompoundAssignmentExpression compound => ReferenceEquals(compound.Target, place),
            _ => false,
        };
    }

    private static bool IsLeft(Expression receiver)
    {
        return TypeNameEmitter.IsNamed(receiver.Type) && RuntimeBinding.MayReach([receiver]);
    }

    private static bool IsWritable(MemberAccessExpression field)
    {
        return field.Member is FieldResult { Field: var stored } && BaseMembers.IsWritable(stored);
    }

    private static (object, string) Key(MemberAccessExpression field)
    {
        return (field.Member is FieldResult { Field.DeclaringType: { } declaring } ? declaring : "", field.MemberName);
    }

    private static IMistType? Named(ConstructedType view, MemberType declaring)
    {
        var open = declaring.TypeParametersList.Count == 0 ? (IMistType)declaring : new ConstructedType(declaring, [.. declaring.TypeParametersList]);
        return Ancestry.SubstitutionTo(view, declaring, interner: null)?.Apply(open, interner: null) is { } closed && TypeNameEmitter.IsNamed(closed) ? closed : null;
    }

    private static IMistType Held(IMistType holder, MemberAccessExpression field)
    {
        var (found, unwrapped) = ((FieldResult)field.Member!, Ancestry.Unwrap(holder));
        return unwrapped is ITupleType tuple
            ? ((unwrapped as NamedTupleType)?.Underlying ?? (TupleType)unwrapped).DeclaredIndex(found.Field, (unwrapped as NamedTupleType)?.ElementNames) is { } index
                ? tuple.ElementTypes[index]
                : field.Type
            : TypeSubstitution.ForMember(unwrapped as ConstructedType, found, interner: null).Apply(found.Field.Type, interner: null);
    }

    private sealed class Scope(Dictionary<Expression, UnknownPlaceRoute>? enclosingRoutes, List<UnknownPlaceRelay>? enclosing) : IDisposable
    {
        public void Dispose()
        {
            (routes, current) = (enclosingRoutes, enclosing);
        }
    }
}