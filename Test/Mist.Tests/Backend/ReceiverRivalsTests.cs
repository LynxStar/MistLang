using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationFragments;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class ReceiverRivalsTests
{
    private readonly HandBuiltModel model = new();
    private readonly IMistType integer;
    private readonly IMistType wide;
    private readonly AbstractType contract = new("ICount", "Probe", new Scope(null), null, null) { Modifiers = Public };
    private readonly StructType conformer = Struct("Taking");

    public ReceiverRivalsTests()
    {
        integer = model.Type("Int32");
        wide = model.Type("Int64");
        conformer.BaseAbstractTypes.Add(contract);
    }

    [Theory]
    [InlineData("Int64", "", true)]
    [InlineData("Int64", "Int32", false)]
    [InlineData("Int64", "Byte", false)]
    [InlineData("Int64", "Object", false)]
    [InlineData("Int64", "String", true)]
    [InlineData("Int64", "Boolean", true)]
    [InlineData("Int64", "Int32,Int32", true)]
    [InlineData("Int32", "Int64", true)]
    public void ADefaultRunsOnTheStructOnlyWhereItsCallStillReachesTheMemberMistBound(string slotTakes, string rivalTakes, bool runs)
    {
        var slot = Method(contract, "Add", integer, model.Type(slotTakes));
        _ = Method(conformer, "Add", integer, model.Type(slotTakes));

        if(rivalTakes.Length > 0)
        {
            _ = Method(conformer, "Add", integer, [.. rivalTakes.Split(',').Select(model.Type)]);
        }

        Assert.Equal(runs, Runs(Call(slot)));
    }

    [Theory]
    [InlineData("private")]
    [InlineData("static")]
    [InlineData("params")]
    [InlineData("generic")]
    [InlineData("declared by a base struct")]
    [InlineData("a default of another abstract")]
    [InlineData("declared by a parent abstract")]
    public void ARivalCountsWhereverTheStructGetsIt(string rival)
    {
        var slot = Method(contract, "Add", integer, wide);
        var parent = new AbstractType("IOther", "Probe", new Scope(null), null, null) { Modifiers = Public };
        var root = Struct("Root");
        _ = Method(conformer, "Add", integer, wide);

        switch(rival)
        {
            case "generic":
                var generic = Method(conformer, "Add", integer);
                generic.ParametersList.Add(new Parameter("p0", Parameter(generic, generic.Scope!, "T")));
                break;
            case "declared by a base struct":
                conformer.BaseType = root;
                _ = Method(root, "Add", integer, integer);
                break;
            case "a default of another abstract":
                conformer.BaseAbstractTypes.Add(parent);
                parent.MethodsList.Add(Default(parent, "Add", integer));
                break;
            case "declared by a parent abstract":
                contract.BaseAbstractTypes.Add(parent);
                _ = Method(parent, "Add", integer, integer);
                _ = Method(conformer, "Add", integer, integer);
                break;
            default:
                conformer.MethodsList.Add(new Method("Add", integer, [new Parameter("p0", integer) { IsFlattened = rival == "params" }], Public with
                {
                    Accessibility = rival == "private" ? Accessibility.Private : Accessibility.Public,
                    IsStatic = rival == "static",
                })
                { DeclaringType = conformer });
                break;
        }

        Assert.False(Runs(Call(slot)));
    }

    [Fact]
    public void AMemberOfTheParentAbstractYieldsToOneTheDefaultsOwnAbstractDeclares()
    {
        var parent = new AbstractType("IParent", "Probe", new Scope(null), null, null) { Modifiers = Public };
        contract.BaseAbstractTypes.Add(parent);
        var slot = Method(parent, "Add", integer, integer);
        _ = Method(contract, "Add", integer, wide);
        _ = Method(conformer, "Add", integer, integer);
        _ = Method(conformer, "Add", integer, wide);

        Assert.False(Runs(Call(slot)));
    }

    [Fact]
    public void AnOverloadTheAbstractDeclaresTooIsNoRival()
    {
        var slot = Method(contract, "Add", integer, wide);
        _ = Method(contract, "Add", integer, integer);
        _ = Method(conformer, "Add", integer, wide);
        _ = Method(conformer, "Add", integer, integer);

        Assert.True(Runs(Call(slot)));
    }

    [Fact]
    public void ACallThatSpellsItsTypeArgumentsCannotTakeAMemberWithoutAny()
    {
        var slot = generic(contract);
        _ = generic(conformer);
        _ = Method(conformer, "Pick", integer, integer);

        Assert.True(Runs(Call(slot)));

        Method generic(MemberType owner)
        {
            var method = Method(owner, "Pick", integer);
            method.ParametersList.Add(new Parameter("p0", Parameter(method, method.Scope!, "T")));
            return method;
        }
    }

    [Fact]
    public void ACallAQualifiedMemberAnswersGoesByItsOwnNameAndHasNoRival()
    {
        var slot = Method(contract, "Add", integer, wide);
        conformer.MethodsList.Add(new Method("Add", integer, [new Parameter("p0", wide)], Public) { DeclaringType = conformer, ImplementedClosing = contract });
        _ = Method(conformer, "Add", integer, integer);

        Assert.True(Runs(Call(slot)));
    }

    [Fact]
    public void ACallOfADefaultTwoAbstractsGiveGoesByAGeneratedNameAndHasNoRival()
    {
        var other = new AbstractType("IOther", "Probe", new Scope(null), null, null) { Modifiers = Public };
        conformer.BaseAbstractTypes.Add(other);
        var slot = Default(contract, "Tail", wide);
        contract.MethodsList.Add(slot);
        other.MethodsList.Add(Default(other, "Tail", wide));
        _ = Method(conformer, "Tail", integer, integer);

        Assert.True(Runs(Call(slot)));
    }

    [Theory]
    [InlineData("Int32", false)]
    [InlineData("String", true)]
    public void AnIndexIsJudgedAsACallIs(string rivalTakes, bool runs)
    {
        var slot = Indexed(contract, wide);
        _ = Indexed(conformer, wide);
        _ = Indexed(conformer, model.Type(rivalTakes));

        Assert.Equal(runs, Runs(new IndexExpression(Node(), new ThisExpression(Node(), contract), Literal(integer, 1L), integer) { Indexer = slot, ParameterType = wide }));
    }

    [Theory]
    [InlineData("Size", true)]
    [InlineData("Length", false)]
    public void AnIndexFromTheEndCountsByTheMemberMistBound(string other, bool runs)
    {
        var slot = Indexed(contract, integer);
        var count = Counted(contract, "Count");
        _ = Indexed(conformer, integer);
        _ = Counted(conformer, "Count");
        _ = Counted(conformer, other);

        Assert.Equal(runs, Runs(new IndexExpression(Node(), new ThisExpression(Node(), contract), Literal(integer, 1L), integer) { FromEnd = new CountedIndexer(slot, integer, count) }));
    }

    private bool Runs(Expression value)
    {
        return ReceiverDefaults.RunOn(conformer, Default(contract, "Label", null, value), contract);
    }

    private InvocationExpression Call(Method slot)
    {
        return new InvocationExpression(Node(), new MethodReferenceExpression(Node(), slot), [Literal(integer, 1L)], integer, slot, [slot.ParametersList[0].Type]);
    }

    private Method Default(AbstractType owner, string name, IMistType? takes, params Expression[] values)
    {
        return new Method(name, integer, takes is null ? [] : [new Parameter("p0", takes)], Public)
        {
            DeclaringType = owner,
            Body = Block([.. values.Select(value => new ExpressionStatement(value))]),
        };
    }

    private Indexer Indexed(MemberType owner, IMistType takes)
    {
        var indexer = new Indexer(integer, [new Parameter("p0", takes)], Public) { DeclaringType = owner, Getter = new PropertyAccessor() };
        owner.IndexersList.Add(indexer);
        return indexer;
    }

    private Property Counted(MemberType owner, string name)
    {
        var property = new Property(name, integer, Public) { DeclaringType = owner, Getter = new PropertyAccessor() };
        owner.PropertiesList.Add(property);
        return property;
    }
}