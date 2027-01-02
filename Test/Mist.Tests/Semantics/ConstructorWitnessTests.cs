using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ConstructorWitnessTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType a = HandBuiltModel.Class("A");
    private readonly ClassType b = HandBuiltModel.Class("B");
    private readonly ClassType c = HandBuiltModel.Class("C");
    private readonly ClassType made;

    public ConstructorWitnessTests()
    {
        made = HandBuiltModel.Class("Made<>");
        Demand(DeclarationFragments.Parameter(made, made.Scope, "T"), Integer);
    }

    private ClassType Integer => model.Type("Int32");

    private ClassType Text => model.Type("String");

    [Theory]
    [InlineData("tuple", "A B")]
    [InlineData("union", "A B")]
    [InlineData("function", "A B C")]
    [InlineData("refined", "A")]
    [InlineData("argument", "Made<A> A")]
    [InlineData("nested", "C A B")]
    [InlineData("alias", "A")]
    [InlineData("parameter", "")]
    [InlineData("plain", "")]
    public void AShapeIsWalkedFromTheOutsideInAndEachApplicationBeforeItsParts(string shape, string expected)
    {
        var inner = HandBuiltModel.Class("Inner<,>");
        Demand(DeclarationFragments.Parameter(inner, inner.Scope, "T"), Integer);
        _ = DeclarationFragments.Parameter(inner, inner.Scope, "U");
        var alias = new TypeAlias("Short<>", "Probe", inner.Scope, null, new Generated.TypeAliasDeclarationNode());
        Demand(DeclarationFragments.Parameter(alias, alias.Scope, "T"), Integer);
        IMistType subject = shape switch
        {
            "tuple" => new TupleType([Make(a), Integer, Make(b)]),
            "union" => new UnionType([Make(a), Make(b)]),
            "function" => new FunctionType([Make(a), Make(b)], Make(c)),
            "refined" => HandBuiltModel.Refined(Make(a)),
            "argument" => Make(Make(a)),
            "nested" => new ConstructedType(inner, [c, Make(a)], Make(b)),
            "alias" => new ConstructedType(alias, [a]),
            "parameter" => made.TypeParametersList[0],
            _ => a,
        };

        var node = HandBuiltModel.Node();
        var witnesses = Walk(new WitnessWalk(subject, node, ClosingEntities.Uninterned));

        Assert.Equal(expected, string.Join(" ", witnesses.Select(witness => witness.TypeArgument.Name)));
        Assert.All(witnesses, witness => Assert.Same(node, witness.Node));
    }

    [Fact]
    public void ALaterPartIsReadOnlyWhenItsWitnessIsAskedFor()
    {
        var late = HandBuiltModel.Class("Late<>");
        var parameter = DeclarationFragments.Parameter(late, late.Scope, "T");
        var walk = new WitnessWalk(new TupleType([Make(a), new ConstructedType(late, [b])]), HandBuiltModel.Node(), ClosingEntities.Uninterned);

        Assert.Same(a, walk.Next()?.TypeArgument);
        Demand(parameter, Integer);

        Assert.Same(b, walk.Next()?.TypeArgument);
        Assert.Null(walk.Next());
        Assert.Null(walk.Next());
    }

    [Theory]
    [InlineData(2, 1, "A:Int32 A:String")]
    [InlineData(1, 2, "A:Int32 A:String")]
    [InlineData(2, 2, "A:Int32 A:String B:Int32 B:String")]
    [InlineData(0, 2, "")]
    public void EachParameterizedConstraintIsSuppliedInOrderForThePairsThatExist(int parameters, int arguments, string expected)
    {
        var owner = HandBuiltModel.Class("Owner");
        for(var i = 0; i < parameters; i++)
        {
            var parameter = DeclarationFragments.Parameter(owner, owner.Scope, $"T{i}");
            Demand(parameter);
            Demand(parameter, Integer);
            parameter.ConstraintsList.Add(new TypeConstraint(c));
            Demand(parameter, Text);
        }

        var witnesses = Supplied(owner, [.. new IMistType[] { a, b }.Take(arguments)]);

        Assert.Equal(expected, string.Join(" ", witnesses.Select(witness => $"{witness.TypeArgument.Name}:{Assert.Single(witness.Signature).Name}")));
    }

    [Fact]
    public void AnOpenOrFailedArgumentSuppliesNothingAndTheNextOneStillDoes()
    {
        var owner = HandBuiltModel.Class("Owner");
        for(var i = 0; i < 3; i++)
        {
            Demand(DeclarationFragments.Parameter(owner, owner.Scope, $"T{i}"), Integer);
        }

        var witness = Assert.Single(Supplied(owner, [made.TypeParametersList[0], ErrorType.Instance, a]));

        Assert.Same(a, witness.TypeArgument);
        Assert.Same(owner.TypeParametersList[2], Assert.Single(witness.Parameters));
    }

    [Fact]
    public void ASlotWithTypeParametersIsClosedByItsFillerAndBoundedByItsOwnBound()
    {
        var bound = new AbstractType("IBound<>", "Probe", HandBuiltModel.Class("Root").Scope, null, null);
        _ = DeclarationFragments.Parameter(bound, bound.Scope, "B");
        var kind = new AbstractType("IKind", "Probe", bound.Scope, null, null);
        var slot = new TypeSlot("Held<>", 0, kind.Scope, kind);
        var item = new TypeParameter("TItem", 0, slot.Scope, null);
        slot.TypeParametersList.Add(item);
        slot.ConstraintsList.Add(new TypeConstraint(new ConstructedType(bound, [item])));
        kind.TypeSlotsList.Add(slot);
        var filler = HandBuiltModel.Struct("Filled<>");
        _ = DeclarationFragments.Parameter(filler, filler.Scope, "F");
        var conformer = HandBuiltModel.Class("Conformer");
        var held = new TypeAlias("Held<>", "Probe", conformer.Scope, conformer, new Generated.TypeAliasDeclarationNode());
        var aliased = DeclarationFragments.Parameter(held, held.Scope, "H");
        held.AliasedType = new ConstructedType(filler, [aliased]);
        conformer.NestedTypes.Add(held);
        conformer.BaseAbstractTypes.Add(kind);
        var owner = HandBuiltModel.Class("Owner");
        var made = DeclarationFragments.Parameter(owner, owner.Scope, "T");
        var free = DeclarationFragments.Parameter(owner, owner.Scope, "U");
        Demand(made, new ConstructedType(slot, [free]), new ConstructedType(filler, [new ConstructedType(slot, [free])]));

        var open = Supplied(owner, [a, Integer])[0];
        var closed = Supplied(owner, [a, Integer], new SlotFilling(kind, conformer))[0];

        Assert.Equal(["Held<Int32>", "Filled<Held<Int32>>"], open.Closed.Select(type => type.Name));
        Assert.Equal(["Filled<Int32>", "Filled<Held<Int32>>"], closed.Closed.Select(type => type.Name));
        Assert.All([open, closed], witness => Assert.Equal(["IBound<Int32>", "Filled<Held<Int32>>"], witness.Bounds.Select(type => type.Name)));
    }

    [Fact]
    public void ATableRecordsAParameterOnceAndJoinsEveryRepeat()
    {
        var (first, second) = (Witness(a, made.TypeParametersList[0]), Witness(a, made.TypeParametersList[0]));
        var other = Witness(b, made.TypeParametersList[0]);
        var (recorded, joined) = (new WitnessTable(), new WitnessTable());
        foreach(var witness in new[] { first, other, second })
        {
            recorded.Record(witness);
            joined.Join(witness);
        }

        Assert.Equal([1, 1], recorded.Witnesses().Select(witness => witness.Parameters.Count));
        Assert.Equal([2, 1], joined.Witnesses().Select(witness => witness.Parameters.Count));
        Assert.Same(first.Node, recorded.Witnesses()[0].Node);
        Assert.Same(first.Node, joined.Witnesses()[0].Node);
    }

    [Theory]
    [InlineData("argument")]
    [InlineData("signature")]
    [InlineData("closed")]
    [InlineData("boundary")]
    public void AWitnessThatDiffersInOnePartOfItsKeyStaysApart(string part)
    {
        var parameter = made.TypeParametersList[0];
        var table = new WitnessTable();
        table.Record(Witness(a, parameter));

        table.Record(part switch
        {
            "argument" => Witness(HandBuiltModel.Class("A"), parameter),
            "signature" => Witness(a, parameter, [Text]),
            "closed" => Witness(a, parameter, closed: [Text]),
            _ => Witness(a, parameter, [new ClassType("Int32Standard.Int32", "Standard", new Scope(null), null, null)], []),
        });

        Assert.Equal(2, table.Witnesses().Count);
    }

    [Fact]
    public void TheSelectedTargetHoldsTheRules()
    {
        var target = GetType().Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        Assert.All(
            [typeof(ClosingLog), typeof(WitnessWalk), typeof(ApplicationWitnesses), typeof(WitnessTable), typeof(ConstructorWitness),
                typeof(TypeApplications), typeof(ClosingSite), typeof(IClosingReading), typeof(IClosingRecords)],
            type => Assert.Equal(target, type.Assembly.GetName().Name));
    }

    private ConstructedType Make(IMistType argument)
    {
        return new ConstructedType(made, [argument]);
    }

    private static void Demand(TypeParameter parameter, params IMistType[] signature)
    {
        parameter.ConstraintsList.Add(new ConstructorConstraint(signature));
    }

    private ConstructorWitness Witness(
        IMistType argument, TypeParameter parameter, IReadOnlyList<IMistType>? signature = null, IReadOnlyList<IMistType>? closed = null)
    {
        return new ConstructorWitness(argument, signature ?? [Integer], closed ?? [Integer], [], HandBuiltModel.Node(), [parameter]);
    }

    private static List<ConstructorWitness> Supplied(ClassType owner, IReadOnlyList<IMistType> arguments, SlotFilling? filling = null)
    {
        var supplied = new ApplicationWitnesses(owner.TypeParametersList, arguments,
            TypeSubstitution.ForParameters(owner.TypeParametersList, arguments), HandBuiltModel.Node(), filling, ClosingEntities.Uninterned);
        var witnesses = new List<ConstructorWitness>();
        while(supplied.Next() is { } witness)
        {
            witnesses.Add(witness);
        }

        Assert.Null(supplied.Next());
        return witnesses;
    }

    private static List<ConstructorWitness> Walk(WitnessWalk walk)
    {
        var witnesses = new List<ConstructorWitness>();
        while(walk.Next() is { } witness)
        {
            witnesses.Add(witness);
        }

        return witnesses;
    }
}