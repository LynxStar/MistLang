using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ConstructorAssignmentAdmissionTests
{
    private readonly HandBuiltRefinements h = new();
    private readonly ClassType dog = HandBuiltModel.Class("Dog");

    [Theory]
    [InlineData("bare read")]
    [InlineData("instance call")]
    [InlineData("this value")]
    [InlineData("lambda")]
    [InlineData("both branches")]
    [InlineData("explicit write")]
    [InlineData("early return")]
    [InlineData("this chain")]
    public void InstanceStorageIsOwedAtExitAndExplicitReadsUseTheCurrentPolicy(string use)
    {
        var owner = HandBuiltModel.Class("Holder");
        var held = Field(owner, "held", dog);
        var self = new ThisExpression(HandBuiltModel.Node(), owner);
        var bare = new FieldReferenceExpression(HandBuiltModel.Node(), held);
        var access = Access(self, held);
        var write = Evaluate(Assign(bare, DogValue()));
        var method = new Method("Describe", dog, [], new MemberModifiers())
        {
            Body = HandBuiltModel.Block(new ReturnStatement(bare, dog)),
            DeclaringType = owner,
        };
        owner.MethodsList.Add(method);
        var call = new InvocationExpression(HandBuiltModel.Node(),
            new MemberAccessExpression(HandBuiltModel.Node(), self, method.Name, dog, member: new MethodGroupResult([method])),
            [], dog, method, []);

        var statements = use switch
        {
            "bare read" => [Evaluate(bare), write],
            "instance call" => [Evaluate(call), write],
            "this value" => [Need(self, owner), write],
            "lambda" => [Evaluate(new LambdaExpression(HandBuiltModel.Node(), [], access, null, false,
                h.Built.Interner.GetOrCreateFunctionType([], dog))), write],
            "both branches" => [new IfStatement(Local(h.Bool), HandBuiltModel.Block(write), HandBuiltModel.Block(Evaluate(Assign(access, DogValue())))), Evaluate(access)],
            "explicit write" => [Evaluate(Assign(access, DogValue())), Evaluate(access)],
            "early return" => AssignOnEitherExit(owner, bare, write),
            "this chain" => [Evaluate(access)],
            _ => throw new InvalidOperationException(use),
        };

        AssertAssigned(owner, use == "this chain" ? ConstructorChainKind.This : ConstructorChainKind.None, statements);
    }

    [Fact]
    public void StorageDefaultsAndComputedGettersCanBeReadInTheConstructor()
    {
        var owner = HandBuiltModel.Class("Holder");
        var baseType = HandBuiltModel.Class("Base");
        owner.BaseType = baseType;
        var inherited = Field(baseType, "inherited", h.Int, h.Literal(1L));
        var count = Field(owner, "count", h.Int);
        var tag = Field(owner, "tag", h.String);
        var maybe = Field(owner, "maybe", new UnionType([dog, h.Built.Type("Void")]));
        var initialized = Field(owner, "initialized", dog, DogValue());
        var self = new ThisExpression(HandBuiltModel.Node(), owner);
        var numeric = Property(owner, "Value", h.Int);
        var pet = Property(owner, "Pet", dog, DogValue());
        var second = Property(owner, "Second", dog);
        var computed = new Property("Computed", h.Int, new MemberModifiers())
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(h.Literal(2L), h.Int)) },
        };
        owner.PropertiesList.Add(computed);

        AssertAssigned(owner, ConstructorChainKind.None,
            Evaluate(Access(self, count)), Evaluate(Access(self, tag)), Evaluate(Access(self, maybe)),
            Evaluate(Access(self, inherited)), Evaluate(Access(self, initialized)), Evaluate(Access(self, numeric)),
            Evaluate(Assign(new PropertyReferenceExpression(HandBuiltModel.Node(), numeric), h.Literal(1L))),
            Evaluate(Access(self, pet)), Evaluate(Assign(new PropertyReferenceExpression(HandBuiltModel.Node(), second), DogValue())),
            Evaluate(Access(self, second)), Evaluate(Access(self, computed)));
    }

    [Fact]
    public void ReferenceStorageInAStructCanBeAssignedAfterAnUnrelatedStep()
    {
        var owner = HandBuiltModel.Struct("Holder");
        var held = Field(owner, "held", dog);
        AssertAssigned(owner, ConstructorChainKind.None, Evaluate(h.Literal(1L)),
            Evaluate(Assign(new FieldReferenceExpression(HandBuiltModel.Node(), held), Local(dog))));
    }

    private Statement[] AssignOnEitherExit(ConcreteType owner, Expression first, Statement write)
    {
        var second = new FieldReferenceExpression(HandBuiltModel.Node(), Field(owner, "second", dog));
        return [write, If(Local(h.Bool), Evaluate(Assign(second, first)), new ReturnStatement(null, null)),
            Evaluate(Assign(second, DogValue()))];
    }

    private void AssertAssigned(ConcreteType owner, ConstructorChainKind chain, params Statement[] statements)
    {
        var body = HandBuiltModel.Block(statements);
        var constructor = new Constructor(owner.Name, owner, [], new MemberModifiers())
        {
            DeclaringType = owner,
            Body = body,
            DeclarationNode = HandBuiltModel.Node(),
            ChainKind = chain,
        };
        owner.ConstructorsList.Add(constructor);
        Assert.Empty(h.Built.Analyze(new DefiniteAssignmentAnalyzer(), body, [owner], owner, constructor));
    }

    private NewExpression DogValue()
    {
        return new(HandBuiltModel.Node(), dog, [], null, [], []);
    }

    private static MemberAccessExpression Access(ThisExpression self, Field field)
    {
        return new(HandBuiltModel.Node(), self, field.Name, field.Type, member: new FieldResult(field, self.Type, []));
    }

    private static MemberAccessExpression Access(ThisExpression self, Property property)
    {
        return new(HandBuiltModel.Node(), self, property.Name, property.Type, member: new PropertyResult(property, self.Type, []));
    }

    private static Field Field(ConcreteType owner, string name, IMistType type, Expression? initializer = null)
    {
        var field = new Field(name, type, default, new MemberModifiers()) { DeclaringType = owner, Initializer = initializer };
        owner.FieldsList.Add(field);
        return field;
    }

    private static Property Property(ConcreteType owner, string name, IMistType type, Expression? initializer = null)
    {
        var property = new Property(name, type, new MemberModifiers())
        {
            DeclaringType = owner,
            Initializer = initializer,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        owner.PropertiesList.Add(property);
        return property;
    }
}