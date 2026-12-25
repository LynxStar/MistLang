using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The optional of an associated type slot in the abstract that declares it. Where every conformer fills the slot with a
/// reference, the bare C# type parameter spells it and its <c>default</c> is the empty value. Where one does not, C# has
/// no spelling over the slot's parameter that is both types, so the interface lifts a second parameter for the optional
/// (<see cref="Lifted"/>), which each conformer closes with its own. No C# conversion joins the two parameters, so a
/// default that touches the optional keeps no body in the interface and each conformer states it closed.
/// Where a struct would have left the default to the interface, it runs that body on one boxed copy, as C# would have.
/// A generic that holds the optional is then emitted once per closing, so none of this happens in a program C# runs with
/// the bare parameter (<see cref="BareSlotOptionals"/>).
/// </summary>
internal sealed class SlotOptionals : IDisposable
{
    [ThreadStatic]
    private static SlotOptionals? current;

    private readonly Dictionary<TypeSlot, TypeSlot> lifted = new(ReferenceEqualityComparer.Instance);

    private readonly HashSet<TypeSlot> valued = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<Method, bool> closing = new(ReferenceEqualityComparer.Instance);

    private readonly List<(TypeSlot Slot, IMistType Filler)> filled = [];

    private readonly Dictionary<TypeSlot, UnionType> optionals = new(ReferenceEqualityComparer.Instance);

    private readonly ProgramModelClass model;

    private bool lifts;

    private SlotOptionals(ProgramModelClass model)
    {
        this.model = model;
        var named = new HashSet<TypeSlot>(ReferenceEqualityComparer.Instance);
        foreach(var union in model.TypeInterner.UnionTypes)
        {
            var inner = OptionalUnion.InnerType(union);
            if((inner as TypeSlot ?? (inner as AssociatedType)?.Slot) is { TypeParametersList.Count: 0 } slot && !TypeNameEmitter.IsValueKind(slot) && !TypeNameEmitter.IsHeldByReference(slot))
            {
                _ = named.Add(slot);
                if(inner is TypeSlot)
                {
                    _ = optionals.TryAdd(slot, union);
                }
            }
        }

        if(named.Count > 0)
        {
            filled.AddRange(EmittedSources.Types(model).OfType<ConcreteType>().SelectMany(Filled).Where(pair => named.Contains(pair.Slot)));
            valued.UnionWith(filled.Where(pair => !TypeNameEmitter.IsHeldByReference(pair.Filler)).Select(pair => pair.Slot));
        }
    }

    public static IDisposable Enter(ProgramModelClass model)
    {
        current = new SlotOptionals(model);
        return current;
    }

    public static bool Lift(ProgramModelClass model)
    {
        if(current is not { lifts: false, valued.Count: > 0 } scope || !new BareSlotOptionals(model, scope.valued).Fail())
        {
            return false;
        }

        scope.lifts = true;
        foreach(var slot in scope.valued.Where(scope.optionals.ContainsKey))
        {
            _ = scope.lifted.TryAdd(slot, new TypeSlot(IdentifierSpelling.Generated(slot.Name, "optional"), slot.Ordinal, slot.Scope, slot.DeclaringType) { Optional = scope.optionals[slot] });
        }

        foreach(var (slot, filler) in scope.filled.Where(pair => scope.lifted.ContainsKey(pair.Slot)))
        {
            _ = TypeSubstitution.ForParameters([slot], [filler]).Apply(scope.optionals[slot], model.TypeInterner);
        }

        return true;
    }

    private bool IsValued(IMistType? present)
    {
        return (present as TypeSlot ?? (present as AssociatedType)?.Slot) is { } slot && valued.Contains(slot);
    }

    public static TypeSlot? Lifted(TypeSlot slot)
    {
        return current?.lifted.GetValueOrDefault(slot);
    }

    public static TypeParameter Closing(TypeParameter carried)
    {
        return carried is AssociatedType { Arguments.Count: 0 } associated && current is { lifts: true } scope && scope.IsValued(associated) ? associated.Receiver : carried;
    }

    public static TypeParameter? Parameter(IMistType present)
    {
        return present switch
        {
            TypeSlot slot => Lifted(slot),
            AssociatedType { Arguments.Count: 0 } associated when Lifted(associated.Slot) is { } slot => new AssociatedType(associated.Receiver, slot, associated.Closing, []),
            _ => null,
        };
    }

    public static bool Copies(AbstractType owner)
    {
        return current is { lifts: true } scope && owner.TypeSlotsList.Exists(scope.valued.Contains);
    }

    public static string Empty(IMistType optional)
    {
        return OptionalUnion.InnerType(optional) is TypeSlot { TypeParametersList.Count: 0 } slot && current is { } scope
            && (scope.lifts || !scope.IsValued(slot)) && !TypeNameEmitter.IsValueKind(slot) && !TypeNameEmitter.IsHeldByReference(slot)
            ? $"default({TypeNameEmitter.Emit(Lifted(slot) ?? slot)})!"
            : "null";
    }

    public static bool Closes(Method method)
    {
        if(UnionSpecialization.NamesCopyAtSlot(method))
        {
            return true;
        }

        if(current is not { lifted.Count: > 0 } scope || method is not { Body: { } body, DeclaringType: AbstractType })
        {
            return false;
        }

        if(!scope.closing.TryGetValue(method, out var closes))
        {
            closes = MethodEmitter.SignatureTypes(method).Concat(BodyWalker.DescendantsAndSelf(body).SelectMany(scope.Named)).Any(type => Mentions(type, slot => Lifted(slot) is not null));
            scope.closing.Add(method, closes);
        }

        return closes;
    }

    // A present value converts to the optional where it is handed over, with no expression of the optional's own type.
    private IEnumerable<IMistType> Named(object node)
    {
        var own = node switch
        {
            Expression expression => expression.Type,
            LocalDeclarationStatement declaration => declaration.Local.Type,
            ForEachStatement loop => loop.Variable.Type,
            _ => null,
        };
        var taken = ValueTargets.Of(node, model.TypeInterner).Select(target => target.To);
        return own is null ? taken : taken.Prepend(own);
    }

    public static bool Mentions(IMistType type, Func<TypeSlot, bool> asked)
    {
        return type switch
        {
            UnionType union => (OptionalUnion.InnerType(union) is TypeSlot slot && asked(slot)) || union.Constituents.Any(each => Mentions(each, asked)),
            ConstructedType constructed => constructed.TypeArguments.Any(each => Mentions(each, asked)),
            ITupleType tuple => tuple.ElementTypes.Any(each => Mentions(each, asked)),
            FunctionType function => function.ParameterTypes.Append(function.ReturnType).Any(each => Mentions(each, asked)),
            _ => false,
        };
    }

    private static IEnumerable<(TypeSlot Slot, IMistType Filler)> Filled(ConcreteType conformer)
    {
        foreach(var slot in AbstractInheritance.Reached(SlotLift.Reached(conformer), interner: null).SelectMany(reached => reached.Definition.TypeSlotsList))
        {
            if(slot.TypeParametersList.Count == 0 && TypeSlots.Filler(slot, conformer) is { } filler)
            {
                yield return (slot, filler);
            }
        }
    }

    public void Dispose()
    {
        current = null;
    }
}