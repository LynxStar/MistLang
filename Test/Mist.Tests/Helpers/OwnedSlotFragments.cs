using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed class OwnedSlotFragments
{
    public OwnedSlotFragments()
    {
        Int32 = new StructType("Int32", "Standard", new Scope(null), null, null)
        {
            Modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsOwned = true, IsReadonly = true },
        };

        Engine = Class("Engine", new MemberModifiers { IsOwned = true });
        Rpm = Hold(Engine, "Rpm", Int32);

        Ticket = Class("Ticket", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        Id = Hold(Ticket, "Id", Int32);

        Pass = Class("Pass", new MemberModifiers { Discipline = SubstructuralDiscipline.Affine });
        Held = Hold(Pass, "Held", Engine);

        Animal = Class("Animal", new MemberModifiers { IsOwned = true });
        _ = Hold(Animal, "Legs", Int32);
        Dog = Class("Dog", default);
        Dog.BaseType = Animal;
        Age = Hold(Dog, "Age", Int32);
        Collar = Hold(Dog, "Collar", Engine);

        Rig = Class("Rig", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        First = Hold(Rig, "First", Engine);

        Shelf = Class("Shelf<>", new MemberModifiers { IsOwned = true });
        var item = DeclarationFragments.Parameter(Shelf, Shelf.Scope, "T");
        item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        Item = Hold(Shelf, "Item", item);

        Counter = Class("Counter", default);
        Count = Hold(Counter, "Count", Int32);
    }

    public HandBuiltModel Model { get; } = new();

    public StructType Int32 { get; }

    public ClassType Engine { get; }

    public Field Rpm { get; }

    public ClassType Ticket { get; }

    public Field Id { get; }

    public ClassType Pass { get; }

    public Field Held { get; }

    public ClassType Animal { get; }

    public ClassType Dog { get; }

    public Field Age { get; }

    public Field Collar { get; }

    public ClassType Rig { get; }

    public Field First { get; }

    public ClassType Shelf { get; }

    public Field Item { get; }

    public ClassType Counter { get; }

    public Field Count { get; }

    public IReadOnlyList<MistType> Types => [Engine, Ticket, Pass, Animal, Dog, Rig, Shelf, Counter];

    public static ClassType Class(string name, MemberModifiers modifiers)
    {
        return new ClassType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = modifiers with { Accessibility = Accessibility.Public },
        };
    }

    public static Field Hold(ConcreteType holder, string name, IMistType type)
    {
        var field = new Field(name, type, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = holder };
        holder.FieldsList.Add(field);
        return field;
    }

    public static LocalVariable Local(string name, IMistType type)
    {
        return new LocalVariable(name, type);
    }

    public static LocalReferenceExpression Ref(LocalVariable local)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }

    public static MemberAccessExpression Access(Expression receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, receiver.Type, []));
    }

    public static TupleType Tuple(params IMistType[] elements)
    {
        return new TupleType(elements);
    }

    public CloneDerivation Clones()
    {
        return new CloneDerivation(Types);
    }
}