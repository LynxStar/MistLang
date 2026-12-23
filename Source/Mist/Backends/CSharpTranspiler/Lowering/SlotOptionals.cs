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
/// </summary>
internal sealed class SlotOptionals : IDisposable
{
    [ThreadStatic]
    private static SlotOptionals? current;

    private readonly Dictionary<TypeSlot, TypeSlot> lifted = new(ReferenceEqualityComparer.Instance);

    private readonly HashSet<TypeSlot> valued = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<Method, bool> closing = new(ReferenceEqualityComparer.Instance);

    private bool withdrawn;

    private SlotOptionals(ProgramModelClass model)
    {
        var interner = model.TypeInterner;
        var optionals = new Dictionary<TypeSlot, UnionType>(ReferenceEqualityComparer.Instance);
        var named = new HashSet<TypeSlot>(ReferenceEqualityComparer.Instance);
        foreach(var union in interner.UnionTypes)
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

        if(named.Count == 0)
        {
            return;
        }

        var filled = SourceTypes.Of(model).OfType<ConcreteType>().SelectMany(Filled).Where(pair => named.Contains(pair.Slot)).ToList();
        valued.UnionWith(filled.Where(pair => !TypeNameEmitter.IsHeldByReference(pair.Filler)).Select(pair => pair.Slot));
        foreach(var slot in valued.Where(optionals.ContainsKey))
        {
            _ = lifted.TryAdd(slot, new TypeSlot(IdentifierSpelling.Generated(slot.Name, "optional"), slot.Ordinal, slot.Scope, slot.DeclaringType) { Optional = optionals[slot] });
        }

        foreach(var (slot, filler) in filled.Where(pair => lifted.ContainsKey(pair.Slot)))
        {
            _ = TypeSubstitution.ForParameters([slot], [filler]).Apply(optionals[slot], interner);
        }
    }

    public static IDisposable Enter(ProgramModelClass model)
    {
        current = new SlotOptionals(model);
        return current;
    }

    public static bool Withdraw(ProgramModelClass model)
    {
        if(current is not { withdrawn: false, valued.Count: > 0 } scope || SourceBodies.Of(model).SelectMany(root => BodyWalker.DescendantsAndSelf(root.Root))
            .Any(node => node is VoidLiteralExpression { Reading: VoidReading.Absence } empty && scope.IsValued(OptionalUnion.InnerType(empty.Type))))
        {
            return false;
        }

        scope.withdrawn = true;
        scope.lifted.Clear();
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
        return carried is AssociatedType { Arguments.Count: 0 } associated && current is { withdrawn: false } scope && scope.IsValued(associated) ? associated.Receiver : carried;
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
        return current is { withdrawn: false } scope && owner.TypeSlotsList.Exists(scope.valued.Contains);
    }

    public static string Empty(IMistType optional)
    {
        return OptionalUnion.InnerType(optional) is TypeSlot { TypeParametersList.Count: 0 } slot && current is { } scope
            && (!scope.withdrawn || !scope.IsValued(slot)) && !TypeNameEmitter.IsValueKind(slot) && !TypeNameEmitter.IsHeldByReference(slot)
            ? $"default({TypeNameEmitter.Emit(Lifted(slot) ?? slot)})!"
            : "null";
    }

    public static bool Closes(Method method)
    {
        if(current is not { lifted.Count: > 0 } scope || method is not { Body: { } body, DeclaringType: AbstractType })
        {
            return false;
        }

        if(!scope.closing.TryGetValue(method, out var closes))
        {
            closes = MethodEmitter.SignatureTypes(method).Concat(BodyWalker.DescendantsAndSelf(body).Select(Named).OfType<IMistType>()).Any(Mentions);
            scope.closing.Add(method, closes);
        }

        return closes;
    }

    private static IMistType? Named(object node)
    {
        return node switch
        {
            Expression expression => expression.Type,
            LocalDeclarationStatement declaration => declaration.Local.Type,
            ForEachStatement loop => loop.Variable.Type,
            _ => null,
        };
    }

    private static bool Mentions(IMistType type)
    {
        return type switch
        {
            UnionType union => (OptionalUnion.InnerType(union) is TypeSlot slot && Lifted(slot) is not null) || union.Constituents.Any(Mentions),
            ConstructedType constructed => constructed.TypeArguments.Any(Mentions),
            ITupleType tuple => tuple.ElementTypes.Any(Mentions),
            FunctionType function => function.ParameterTypes.Append(function.ReturnType).Any(Mentions),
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