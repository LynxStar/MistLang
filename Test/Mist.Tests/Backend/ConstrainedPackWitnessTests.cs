using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.GenericDefaultShapes;

namespace Mist.Tests.Backend;

public sealed class ConstrainedPackWitnessTests
{
    private readonly GenericDefaultShapes shapes = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void AnOpenPackPassesItsOwnWitnessesOn(int width)
    {
        var (made, _) = Owner("Made");
        var (maker, pack) = Owner("Maker");
        using var specialization = Monomorph.For(maker.TypeParametersList, [width])!.Enter();

        Assert.Equal(Enumerable.Range(1, width).Select(index => $"__default_T{index}").Prepend("() => \"\""),
            DefaultWitnesses.Arguments(made, Construct(made, Spread(pack, shapes.String))));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void AClosingOfAnotherWidthIsFilledAtItsOwnWidth(int width)
    {
        var (owner, _) = Owner("Made");
        using var specialization = Monomorph.For(owner.TypeParametersList, [1])!.Enter();
        var closed = Construct(owner, new LiftedType(shapes.Integer, new TypePackValue(Enumerable.Repeat<IMistType>(shapes.String, width).ToList())));

        Assert.Equal(Enumerable.Repeat("() => \"\"", width), DefaultWitnesses.Arguments(owner, closed));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ASpecializedParameterIsTheElementItsPackDeclares()
    {
        var (outer, first) = Owner("Outer");
        var (inner, second) = Owner("Inner");
        var around = Monomorph.For(outer.TypeParametersList, [1])!;
        using var enclosing = around.Enter();
        var within = Monomorph.For(inner.TypeParametersList, [2])!;
        using var specialization = within.Enter();
        var unrelated = Parameter(outer, "T");

        Assert.Same(first.ElementAt(0), DefaultWitnesses.Declared(around.Expansion(first)[0]));
        Assert.Same(second.ElementAt(1), DefaultWitnesses.Declared(within.Expansion(second)[1]));
        Assert.Same(unrelated, DefaultWitnesses.Declared(unrelated));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("new")]
    [InlineData("default")]
    [InlineData("holder")]
    public void AnInitializerThatReadsThePacksDefaultWaitsForTheConstructor(string kind)
    {
        var (owner, pack) = Owner("Made");
        using var specialization = Monomorph.For(owner.TypeParametersList, [2])!.Enter();

        Assert.True(DefaultWitnesses.Deferred(Read(kind, pack), owner));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("new")]
    [InlineData("default")]
    [InlineData("holder")]
    public void StaticStorageThatReadsThePacksDefaultIsFoundBeforeItIsSpecialized(string kind)
    {
        var (owner, pack) = Owner("Made");
        _ = Slot(owner, "Unread", shapes.Integer);
        var read = new Field("Shared", Row(pack), OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true });
        owner.FieldsList.Add(read);

        Assert.False(DefaultWitnesses.DefaultsInStaticStorage(owner));
        read.Initializer = Read(kind, pack);
        Assert.True(DefaultWitnesses.DefaultsInStaticStorage(owner));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AStructCopiesOutTheElementWitnessesItsCallHandsOver()
    {
        var (owner, pack) = Owner("Made", isStruct: true);
        using var specialization = Monomorph.For(owner.TypeParametersList, [2])!.Enter();
        var target = new Method("Create", shapes.Integer, [], new MemberModifiers { IsStatic = true });
        var filled = new TypeParameter("Us", 0, owner.Scope, declaringType: null) { PackKind = TypePackKind.Unbracketed, DeclaringMethod = target };
        filled.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Default));
        target.TypeParametersList.Add(filled);
        var call = new FunctionReferenceExpression(HandBuiltModel.Node(), null, target, new FunctionType([], shapes.Integer))
        { TypeArguments = [Spread(pack)] };

        Assert.Equal([pack.ElementAt(0), pack.ElementAt(1)], BodyEmitter.StructDefaultCaptures(call, (StructType)owner));
    }

    private Expression Read(string kind, TypeParameter pack)
    {
        var type = kind == "holder" ? Construct(Owner("Held").Owner, Spread(pack)) : Row(pack);
        return kind == "default" ? new DefaultExpression(HandBuiltModel.Node(), type)
            : new NewExpression(HandBuiltModel.Node(), type, [], null, [], []);
    }

    private (ConcreteType Owner, TypeParameter Pack) Owner(string name, bool isStruct = false)
    {
        var owner = shapes.Type(name, isStruct);
        var pack = Parameter(owner, "Ts", defaultConstrained: true);
        pack.PackKind = TypePackKind.Unbracketed;
        return (owner, pack);
    }

    private ConstructedType Row(TypeParameter filling)
    {
        var row = new TupleNewtype("Row", "Probe", null, null);
        var pack = Parameter(row, "Rs");
        pack.PackKind = TypePackKind.Unbracketed;
        row.Shape = new TupleType([new SpreadType(pack)]);
        row.CloneSourceType = row.Shape;
        return Construct(row, Spread(filling));
    }

    private LiftedType Spread(TypeParameter pack, params IMistType[] before)
    {
        return new LiftedType(shapes.Integer, new TypePackValue([.. before, new SpreadType(pack)]));
    }
}