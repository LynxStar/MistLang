using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class StampRepresentationDecisionTests
{
    private readonly GenericDefaultShapes shapes = new();

    [Fact]
    public void AParameterFilledWithAStructKeepingAFactory_IsManagedAndSoIsWhatItIsForwardedTo()
    {
        var (outer, forwarded) = Stampable("Outer");
        var (blank, element) = Stampable("Blank");

        var managed = StampRepresentation.Decide([(outer, [Factoried()]), (blank, [forwarded])], [], []);

        Assert.Equal([forwarded, element], managed.OrderBy(parameter => parameter == element));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AParameterFilledWithAStructKeepingAWitness_IsManagedThoughItTakesAWitnessItself(bool defaults)
    {
        var (blank, element) = Stampable("Blank");
        var (stacked, allocated) = Stampable("Stacked");
        var keep = shapes.Type("Keep", isStruct: true);
        var kept = GenericDefaultShapes.Parameter(keep);
        using var witnesses = ClosingWitnesses.Enter(defaults ? [element] : [element, kept]);
        kept.ConstraintsList.AddRange(defaults ? [new KeywordConstraint(TypeParameterConstraintKind.Default)] : []);
        var closed = GenericDefaultShapes.Construct(keep, shapes.Type("Plain", isStruct: true));

        Assert.Equal([element], StampRepresentation.Decide([(blank, [closed]), (stacked, [closed])], [], [allocated]));

        using(StampRepresentation.Enter([element]))
        {
            Assert.False(StampRepresentation.Supplies(closed));
        }

        using(StampRepresentation.Enter([element], holdsWitnesses: true))
        {
            Assert.True(StampRepresentation.Supplies(closed));
        }
    }

    [Fact]
    public void AParameterFilledOnlyWithPlainStorage_KeepsUnmanaged()
    {
        var (blank, _) = Stampable("Blank");
        var plain = shapes.Type("Plain", isStruct: true);
        _ = GenericDefaultShapes.Slot(plain, "Y", shapes.Integer);

        Assert.Empty(StampRepresentation.Decide([(blank, [plain])], [], []));
    }

    [Fact]
    public void AParameterReachingAStackAllocation_KeepsUnmanagedAlongWithItsCallers()
    {
        var (outer, forwarded) = Stampable("Outer");
        var (stacked, element) = Stampable("Stacked");
        var (apart, alone) = Stampable("Apart");
        var box = Factoried();

        var managed = StampRepresentation.Decide([(outer, [box]), (stacked, [forwarded]), (apart, [box])], [], [element]);

        Assert.Equal([alone], managed);
    }

    [Fact]
    public void AnAbstractSlotAndItsAnswer_AreManagedTogether()
    {
        var (slot, declared) = Stampable("Make");
        var (answer, answering) = Stampable("Make");

        var managed = StampRepresentation.Decide([(slot, [Factoried()])], [(slot, answer)], []);

        Assert.Equal([declared, answering], managed.OrderBy(parameter => parameter == answering));
    }

    [Fact]
    public void AProductThatNestsItselfWithoutEnd_LeavesTheParameterUnmanaged()
    {
        var (blank, _) = Stampable("Blank");
        var deep = Method("Deep", new ConstructorConstraint([]));
        var product = deep.TypeParametersList[0];
        var box = shapes.Type("Box", isStruct: true);
        GenericDefaultShapes.Parameter(box).ConstraintsList.Add(new ConstructorConstraint([]));
        var nested = GenericDefaultShapes.Construct(box, product);

        Assert.NotEmpty(StampRepresentation.Decide([(blank, [nested])], [], []));
        Assert.Empty(StampRepresentation.Decide([(blank, [nested]), (deep, [nested])], [], []));
    }

    [Fact]
    public void AManagedParameter_IsBoundedByStructInTheEmittedConstraint()
    {
        var (_, element) = Stampable("Blank");

        Assert.Equal(["unmanaged"], ConstraintEmitter.Parts(element, liftSlots: false));

        using(StampRepresentation.Enter([element]))
        {
            Assert.Equal(["struct"], ConstraintEmitter.Parts(element, liftSlots: false));
        }
    }

    private ConstructedType Factoried()
    {
        var box = shapes.Type("Box", isStruct: true);
        GenericDefaultShapes.Parameter(box).ConstraintsList.Add(new ConstructorConstraint([]));
        return GenericDefaultShapes.Construct(box, shapes.Type("Plain", isStruct: true));
    }

    private (Method Method, TypeParameter Parameter) Stampable(string name)
    {
        var method = Method(name, new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        return (method, method.TypeParametersList[0]);
    }

    private Method Method(string name, TypeParameterConstraint constraint)
    {
        var method = new Method(name, shapes.Integer, [], new MemberModifiers { IsStatic = true });
        var parameter = new TypeParameter("T", 0, new Scope(null), null) { DeclaringMethod = method };
        parameter.ConstraintsList.Add(constraint);
        method.TypeParametersList.Add(parameter);
        return method;
    }
}