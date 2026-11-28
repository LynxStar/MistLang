using Mist.Backends.CSharpTranspiler.Emitter;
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
    /// <summary>
    /// Whether a container gets a drop it never declared, built from the fields that have one. A type
    /// under an obligation cannot honour it without releasing what it holds, so a linear container of
    /// linear handles must drop them; the author writing no Drop is not declining, there being nothing
    /// to write that the fields do not already say.
    /// </summary>
    public static bool SynthesizesDrop(IMistType type)
    {
        if(Declares(type) || Definition(type) is not ConcreteType concrete)
        {
            return false;
        }

        deciding ??= new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance);
        if(!deciding.Add(concrete))
        {
            return false;
        }

        try
        {
            return (HoldsDrops(concrete) && HoldsDroppable(concrete))
                || (concrete is ClassType { IsSealed: false } && InheritedDrop(concrete) is null && Extended(concrete));
        }
        finally
        {
            _ = deciding.Remove(concrete);
        }
    }

    [ThreadStatic]
    private static HashSet<ConcreteType>? deciding;

    /// <summary>
    /// The modifier of a class's own <c>Drop</c>. Every other member of a class hierarchy dispatches on the declared type
    /// (class-inheritance Requirement 6), but a value held in a slot typed as its base must still release every droppable
    /// field of its runtime type exactly once, so the drops of a hierarchy that has more than one dispatch on the receiver:
    /// the topmost is virtual (an empty one where only a subclass has fields to release, see <see cref="SynthesizesDrop"/>),
    /// and each below it overrides and ends with its base's.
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
        return method is { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false, DeclaringType: ClassType declaring } && InheritedDrop(declaring) is not null;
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

    private static bool OwnsDrop(ConcreteType type)
    {
        return Declares(type) || (HoldsDrops(type) && HoldsDroppable(type));
    }

    /// <summary>
    /// A type under any discipline, or owned, releases what it holds when it is released itself (drop-semantics 10.1); an
    /// ordinary type has no single holder to do it.
    /// </summary>
    private static bool HoldsDrops(ConcreteType type)
    {
        return DropsAtScopeExit(type) || OwnedDeclarations.IsOwned(type);
    }

    private static bool ReturnsValue(ConcreteType type)
    {
        return type.MethodsList.Find(method => method.Name == "Drop" && method.ParametersList.Count == 0) is { } drop && !OptionalUnion.IsVoid(drop.ReturnType);
    }

    /// <summary>
    /// The instance fields a synthesized drop releases, in DECLARATION order -- the reverse of the
    /// order locals drop in, because these are parts of one value rather than a sequence of bindings
    /// and the declaration is the only order they have.
    /// </summary>
    public static List<Field> DroppableFields(ConcreteType type)
    {
        return type.FieldsList.Where(field => !field.Modifiers.IsStatic && Droppable(field.Type)).ToList();
    }

    public static List<InstanceStorage> DroppableProperties(ConcreteType type)
    {
        return [.. InstanceStorage.Of(type).Where(slot => slot.Property is not null && Droppable(slot.Type))];
    }

    public static List<InstanceStorage> DroppableStorage(ConcreteType type)
    {
        return [.. InstanceStorage.Of(type).Where(slot => Droppable(slot.Type)).OrderBy(slot => slot.DeclarationNode?.Span.Start ?? int.MaxValue)];
    }

    public static string StorageDrop(InstanceStorage slot)
    {
        return slot.Field is { } field ? FieldDrop(field) : PropertyDrop(slot);
    }

    private static bool HoldsDroppable(ConcreteType type)
    {
        return DroppableFields(type).Count > 0 || DroppableProperties(type).Count > 0;
    }

    private static bool Droppable(IMistType type)
    {
        return ExitAction(type) is not null || IsDroppableParameter(type) || IsOwnedParameter(type) || TaskResult.Awaits(type);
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

    /// <summary>
    /// A generic field is released through the runtime, which is the cost of a discipline constraint
    /// carrying no member: nothing in the emitted C# says a T has a Drop, so nothing but the runtime
    /// can find it, and a linear type with nothing to release has none.
    /// </summary>
    public static string FieldDrop(Field field)
    {
        return SlotDrop($"this.{IdentifierSpelling.Of(field.Name)}", field.Type);
    }

    public static string PropertyDrop(InstanceStorage slot)
    {
        return SlotDrop($"this.{BackingStorage.Slot(slot)}", slot.Type);
    }

    private static string SlotDrop(string held, IMistType type)
    {
        if(TaskResult.Awaits(type) && UnionDropEmitter.Carrier(type) is null)
        {
            var present = BodyEmitter.TemporaryName();
            return TaskResult.IsTask(type)
                ? $"if ({held} is {{ }} {present}) {{ {TaskReleases.Completion(present, type, blocking: true)} }}"
                : TaskReleases.Completion(held, type, blocking: true);
        }

        return $"{DropChain(held, type)};";
    }
}