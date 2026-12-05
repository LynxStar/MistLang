using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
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
        Void = new StructType("Void", "Standard", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()) { Modifiers = DeclarationFragments.Public };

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

    public StructType Void { get; }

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

    public static Method Static(string name, IMistType returns, params Parameter[] parameters)
    {
        return new Method(name, returns, [.. parameters], new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public });
    }

    public static Parameter Parameter(string name, IMistType type, OwnershipKind ownership, bool isRef = false)
    {
        return new Parameter(name, type, new ParameterModifier(IsReadonly: false, IsRef: isRef, ownership));
    }

    public static LocalVariable Local(string name, IMistType type, OwnershipKind ownership = OwnershipKind.Unrestricted, bool infers = false)
    {
        return new LocalVariable(name, type) { Ownership = ownership, InfersOwnership = infers };
    }

    public static LocalReferenceExpression Ref(LocalVariable local)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }

    public static MemberAccessExpression Access(Expression receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, receiver.Type, []));
    }

    public static InvocationExpression Call(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method, []);
    }

    public static AssignmentExpression Assign(Expression target, Expression value)
    {
        return new AssignmentExpression(HandBuiltModel.Node(), target, value, target.Type);
    }

    public static LocalDeclarationStatement Declare(LocalVariable local, Expression? initializer)
    {
        return new LocalDeclarationStatement(local, initializer);
    }

    public static ExpressionStatement Run(Expression expression)
    {
        return new ExpressionStatement(expression);
    }

    public static TupleType Tuple(params IMistType[] elements)
    {
        return new TupleType(elements);
    }

    public static TupleLiteralExpression Literal(TupleType type, params Expression[] elements)
    {
        return new TupleLiteralExpression(HandBuiltModel.Node(), elements, [.. elements.Select(_ => (string?)null)], type);
    }

    public CloneDerivation Clones()
    {
        return new CloneDerivation(Types);
    }
}