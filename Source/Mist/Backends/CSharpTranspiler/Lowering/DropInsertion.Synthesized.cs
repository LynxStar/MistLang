using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static partial class DropInsertion
{
    public static bool SynthesizesDrop(IMistType type)
    {
        return !Declares(type) && Definition(type) is ConcreteType { IsTargetStored: false } concrete
            && (DropSynthesis.Synthesizes(concrete) || SynthesizesStoredDrop(concrete));
    }

    private static bool SynthesizesStoredDrop(ConcreteType type)
    {
        return type is ClassType { BaseType: { } parent }
            && Definition(BodyEmitter.Unaliased(parent)) is ClassType { IsTargetStored: true }
            && StoredLists.OwnedElement(parent) is { } element
            && (DropsAtScopeExit(element) || IsOwnedParameter(element) || IsDroppableParameter(element))
            && OwnedTypes.DisciplineOf(element) != SubstructuralDiscipline.Affine;
    }

    /// <summary>
    /// The modifier of a class's own <c>Drop</c>. Every other member of a class hierarchy dispatches on the declared type
    /// (class-inheritance Requirement 6), but a value held in a slot typed as its base must still release every droppable
    /// field of its runtime type exactly once, so the drops of a hierarchy that has more than one dispatch on the receiver:
    /// the topmost is virtual (an empty one where only a subclass has fields to release), and each below it overrides and
    /// ends with its base's.
    /// </summary>
    public static string DropModifier(ConcreteType type)
    {
        if(type is not ClassType)
        {
            return "";
        }

        if(InheritedDrop(type) is { } inherited)
        {
            return Extended(inherited) ? "override " : "new ";
        }

        return !type.IsSealed && Extended(type) ? "virtual " : "";
    }

    public static ConcreteType? UnsharedDrop(ConcreteType type)
    {
        return type is ClassType && OwnsDrop(type) && InheritedDrop(type) is { } inherited && (ReturnsValue(type) || ReturnsValue(inherited)) ? inherited : null;
    }

    public static bool ChainsBaseDrop(Method method)
    {
        return method is { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false, DeclaringType: ClassType declaring }
            && (InheritedDrop(declaring) is not null || StoredBase(declaring) is not null);
    }

    public static string? BaseDrop(ConcreteType type, bool awaits)
    {
        if(type is not ClassType)
        {
            return null;
        }

        if(InheritedDrop(type) is not null)
        {
            return awaits ? "await base.Drop();" : "base.Drop();";
        }

        if(StoredBase(type) is not { } stored)
        {
            return null;
        }

        var receiver = $"(({TypeNameEmitter.Emit(stored.List)}){ReceiverSpelling.This})";
        var release = StoredDrop(receiver, stored.List, stored.Element, absentable: false, dispatch: false);
        return awaits ? $"await {TypeNames.Of("System.Threading.Tasks.Task")}.Run(() => {{ {release}; }});" : $"{release};";
    }

    private static (IMistType List, IMistType Element)? StoredBase(ConcreteType type)
    {
        return type.BaseType is { } parent && StoredLists.Storage(parent) is { } list && StoredElementToDrop(list) is { } element ? (list, element) : null;
    }

    private static bool Extended(ConcreteType type)
    {
        var seen = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<ConcreteType>(CloneDemand.SubclassesOf(type));

        while(pending.TryPop(out var subclass))
        {
            if(!seen.Add(subclass))
            {
                continue;
            }

            if(OwnsDrop(subclass))
            {
                return true;
            }

            foreach(var deeper in CloneDemand.SubclassesOf(subclass))
            {
                pending.Push(deeper);
            }
        }

        return false;
    }

    public static bool OwnsDrop(ConcreteType type)
    {
        return Declares(type) || SynthesizesDrop(type);
    }

    public static bool DispatchesStoredDrop(MemberType type)
    {
        // The CLR List base has no Drop slot. The first Mist Drop supplies dispatch for releases through that base.
        return type is ClassType declaring && StoredLists.Is(type) && OwnsDrop(declaring) && InheritedDrop(declaring) is null;
    }

    private static bool ReturnsValue(ConcreteType type)
    {
        return type.MethodsList.Find(method => method.Name == "Drop" && method.ParametersList.Count == 0) is { } drop && !OptionalUnion.IsVoid(drop.ReturnType);
    }

    public static List<Field> DroppableFields(ConcreteType type)
    {
        return type.FieldsList.Where(field => !field.Modifiers.IsStatic && Droppable(field.Type)).ToList();
    }

    public static List<InstanceStorage> DroppableStorage(ConcreteType type)
    {
        return [.. InDeclarationOrder(InstanceStorage.Of(type).Where(slot => Droppable(TypeNameEmitter.Closed(slot.Type))), slot => slot)];
    }

    private static IEnumerable<T> InDeclarationOrder<T>(IEnumerable<T> released, Func<T, InstanceStorage> slotOf)
    {
        return released.OrderBy(item => slotOf(item).DeclarationNode?.Span.Start ?? int.MaxValue);
    }

    public static string StorageDrop(InstanceStorage slot, string? ownerState = null, bool awaits = false)
    {
        if(slot.Field is { } field)
        {
            return FieldDrop(field, ownerState, awaits);
        }

        var value = $"{ReceiverSpelling.This}.{BackingStorage.Slot(slot)}";
        if(slot.Property is { } property && PropertyDropState(property, ownerState) is { } state)
        {
            return $"if ({state}) {{ {SlotDrop(value, slot.Type, state, awaits)} }}";
        }

        return SlotDrop(value, slot.Type, awaits: awaits);
    }

    private static string? PropertyDropState(Property property, string? ownerState)
    {
        if(ConstructionLowering.TracksStructProperty(property))
        {
            return ownerState is null ? null : $"{ownerState}.Field({ConstructionLowering.PropertyKey(property)})";
        }

        return ConstructionLowering.TracksPropertyStorage(property) ? $"{ReceiverSpelling.This}.{ConstructionLowering.PropertyState(property)}" : null;
    }

    private static bool Droppable(IMistType type)
    {
        return (ExitAction(type) is not null && !LeftByHolder(type)) || IsDroppableParameter(type) || IsOwnedParameter(type) || TaskResult.Awaits(type)
            || (Collapsed(type) is { } one && Droppable(one));
    }

    private static bool LeftByHolder(IMistType type)
    {
        type = TypeNameEmitter.Closed(type);
        return UnionMembers.Of(type) is { } members
            ? members.Any(DropSynthesis.InheritsDisposal)
                && members.All(member => DropSynthesis.InheritsDisposal(member) || (ExitAction(member) is null && !TaskResult.IsTask(member)))
            : DropSynthesis.InheritsDisposal(type);
    }

    public static bool IsDroppableParameter(IMistType type)
    {
        return (type as TypeParameter ?? Optional(type) as TypeParameter) is { } parameter
            && parameter.ConstraintsList.Exists(constraint => constraint is KeywordConstraint
            {
                Kind: TypeParameterConstraintKind.Linear
                    or TypeParameterConstraintKind.Affine
                    or TypeParameterConstraintKind.Relevant,
            });
    }

    public static string FieldDrop(Field field)
    {
        return FieldDrop(field, null, awaits: false);
    }

    public static string FieldDrop(Field field, string? ownerState, bool awaits = false)
    {
        var value = $"{ReceiverSpelling.This}.{IdentifierSpelling.Of(field.Name)}";
        var type = TypeNameEmitter.Closed(field.Type);
        var state = ConstructionLowering.TracksInstance(field, type)
            ? $"{ReceiverSpelling.This}.{ConstructionLowering.FieldName(field)}"
            : ownerState is not null && (ConstructionLowering.Carries(type) || ConstructionLowering.TracksStackOwner(type))
                ? $"{ownerState}.Field({ConstructionLowering.FieldKey(field)})" : null;
        var release = SlotDrop(value, field.Type, state, awaits);
        return state is null ? release : $"if ({state}) {{ {release} }}";
    }

    private static string SlotDrop(string held, IMistType type, string? state = null, bool awaits = false)
    {
        if(TaskResult.Awaits(type) && UnionDropEmitter.Carrier(type) is null)
        {
            var present = BodyEmitter.TemporaryName();
            return TaskResult.IsTask(type)
                ? $"if ({held} is {{ }} {present}) {{ {TaskReleases.Completion(present, type, blocking: true)} }}"
                : TaskReleases.Completion(held, type, blocking: true);
        }

        var closed = TypeNameEmitter.Closed(type);
        if(UnionDropEmitter.Carrier(closed) is not null)
        {
            return $"{HeldChain(held, type, state)};";
        }

        return awaits && CanAwait(closed, state)
            ? AwaitedDrop(held, closed, state)
            : OwedDrop(held, closed, state) ?? $"{HeldChain(held, type, state)};";
    }
}