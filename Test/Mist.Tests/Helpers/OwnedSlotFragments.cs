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
        Rev = Method(Engine, "Rev", ThisTier.Borrowed);

        Ticket = Class("Ticket", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        Id = Hold(Ticket, "Id", Int32);
        Original = Hold(Ticket, "Original", Int32);

        Pass = Class("Pass", new MemberModifiers { Discipline = SubstructuralDiscipline.Affine });
        Held = Hold(Pass, "Held", Engine);

        Animal = Class("Animal", new MemberModifiers { IsOwned = true });
        Legs = Hold(Animal, "Legs", Int32);
        Dog = Class("Dog", default);
        Dog.BaseType = Animal;
        Age = Hold(Dog, "Age", Int32);
        Collar = Hold(Dog, "Collar", Engine);

        Rig = Class("Rig", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        First = Hold(Rig, "First", Engine);
        Second = Hold(Rig, "Second", Engine);

        Shelf = Class("Shelf<>", new MemberModifiers { IsOwned = true });
        var item = DeclarationFragments.Parameter(Shelf, Shelf.Scope, "T");
        item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        Item = Hold(Shelf, "Item", item);

        Counter = Class("Counter", default);
        Count = Hold(Counter, "Count", Int32);
        Bump = Method(Counter, "Bump", ThisTier.None);

        Vec2 = new StructType("Vec2", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsOwned = true },
        };
        _ = Hold(Vec2, "X", Int32);

        Margin = new StructType("Margin", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsOwned = true },
        };
        _ = Hold(Margin, "Edge", Engine);
    }

    public HandBuiltModel Model { get; } = new();

    public StructType Int32 { get; }

    public StructType Void { get; }

    public ClassType Engine { get; }

    public Field Rpm { get; }

    public Method Rev { get; }

    public ClassType Ticket { get; }

    public Field Id { get; }

    public Field Original { get; }

    public ClassType Pass { get; }

    public Field Held { get; }

    public ClassType Animal { get; }

    public Field Legs { get; }

    public ClassType Dog { get; }

    public Field Age { get; }

    public Field Collar { get; }

    public ClassType Rig { get; }

    public Field First { get; }

    public Field Second { get; }

    public ClassType Shelf { get; }

    public Field Item { get; }

    public ClassType Counter { get; }

    public Field Count { get; }

    public Method Bump { get; }

    public StructType Vec2 { get; }

    public StructType Margin { get; }

    public IReadOnlyList<MistType> Types => [Engine, Ticket, Pass, Animal, Dog, Rig, Shelf, Counter, Vec2, Margin];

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

    public Method Method(ConcreteType owner, string name, ThisTier? tier, params Parameter[] parameters)
    {
        var method = new Method(name, Void, [.. parameters], DeclarationFragments.Public) { DeclaringType = owner, DeclaredThisTier = tier };
        owner.MethodsList.Add(method);
        return method;
    }

    public Method Body(ConcreteType owner, string name, ThisTier? tier, params Statement[] statements)
    {
        var method = new Method(name, Void, [], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            DeclaredThisTier = tier,
            Body = HandBuiltModel.Block(statements),
        };
        owner.MethodsList.Add(method);
        return method;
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

    public static LocalVariable Bound(Parameter parameter)
    {
        return new LocalVariable(parameter.Name, parameter.Type) { Ownership = parameter.Modifier.Ownership, Parameter = parameter };
    }

    public static LocalReferenceExpression Ref(LocalVariable local, int offset = 0)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(offset), local);
    }

    public static ThisExpression This(IMistType type)
    {
        return new ThisExpression(HandBuiltModel.Node(), type);
    }

    public static MemberAccessExpression Access(Expression receiver, Field field, int offset = 0)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(offset), receiver, field.Name, field.Type, member: new FieldResult(field, receiver.Type, []));
    }

    public static FieldReferenceExpression Read(Field field)
    {
        return new FieldReferenceExpression(HandBuiltModel.Node(), field);
    }

    public static NewExpression New(IMistType type)
    {
        return new NewExpression(HandBuiltModel.Node(), type, [], null, [], []);
    }

    public static InvocationExpression Call(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method, []);
    }

    public static InvocationExpression CallOn(Expression receiver, Method method, int offset = 0, params Expression[] arguments)
    {
        var access = new MemberAccessExpression(HandBuiltModel.Node(offset), receiver, method.Name, method.ReturnType);
        return new InvocationExpression(HandBuiltModel.Node(offset), access, arguments, method.ReturnType, method, []);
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