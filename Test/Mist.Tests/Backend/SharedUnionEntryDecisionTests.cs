using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class SharedUnionEntryDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType ring;
    private readonly UnionType union;

    public SharedUnionEntryDecisionTests()
    {
        ring = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "N", slots.Int);
        union = new UnionType([slots.Closed(ring, slots.Literal(5)), slots.Closed(ring, slots.Literal(7))]);
    }

    [Fact]
    public void DropReleasesTheSharedPayloadOnce()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        ring.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        ring.MethodsList.Add(new Method("Drop", slots.Refinements.Built.Type("Void"), [], default) { DeclaringType = ring });
        var writer = new CSharpWriter();

        UnionDropEmitter.Emit(union, writer);

        Assert.Equal(["if (_tag == 1)", "((global::Probe.Ring)_value).Drop();"],
            writer.ToString().Split('\n').Select(line => line.Trim()).Where(line => line.StartsWith("if", StringComparison.Ordinal)
                || line.EndsWith(".Drop();", StringComparison.Ordinal)));
    }

    [Fact]
    public void CloneHasOneArmForTheSharedPayload()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var counter = 0;

        Assert.Equal(Copied(), DerivedCloneEmitter.Copy("u", union, Clonable, ref counter));
    }

    [Fact]
    public void OwnedCopyHasOneArmForTheSharedPayload()
    {
        using var routes = SlotRoutes.Enter(ring.TypeParametersList);
        var plan = new OwnedCopy(union, OwnedCopyKind.Union, [],
            [.. union.Constituents.Select(member => new OwnedCopy(member, OwnedCopyKind.Clone, [], []))]);
        var counter = 0;

        Assert.Equal(Copied(), StructCopyEmitter.Copy("u", plan, Clonable, ref counter));
    }

    [Theory]
    [InlineData("same", true)]
    [InlineData("parameter", false)]
    [InlineData("return", false)]
    public void AFunctionTestAdmitsTheOtherTagOnlyWhenItConverts(string shape, bool admits)
    {
        var inner = new FunctionType([], slots.Int);
        var pureInner = new FunctionType([], slots.Int, isPure: true);
        var tested = new FunctionType(shape == "parameter" ? [inner] : [], shape == "return" ? inner : slots.Int);
        var pure = new FunctionType(shape == "parameter" ? [pureInner] : [], shape == "return" ? pureInner : slots.Int, isPure: true);
        var functions = new UnionType([tested, pure]);

        Assert.Equal(admits ? [pure] : Array.Empty<FunctionType>(), UnionStorage.AdmittedPurityVariants(functions, tested).Select(entry => entry.Member));
        Assert.Empty(UnionStorage.AdmittedPurityVariants(functions, pure));
    }

    [Fact]
    public void ATestCanAdmitAPureFunctionThroughATuple()
    {
        var impure = new TupleType([new FunctionType([], slots.Int), slots.Int]);
        var pure = new TupleType([new FunctionType([], slots.Int, isPure: true), slots.Int]);
        var tuples = new UnionType([impure, pure]);

        Assert.Same(pure, Assert.Single(UnionStorage.AdmittedPurityVariants(tuples, impure)).Member);
        Assert.Empty(UnionStorage.AdmittedPurityVariants(tuples, pure));
    }

    [Fact]
    public void NamespaceSeparatorsAndUnderscoresStayDistinctInEntryNames()
    {
        var first = new ClassType("Foo", "A_B", new Scope(null), null, null);
        var second = new ClassType("Foo", "A.B", new Scope(null), null, null);
        var sameName = new UnionType([first, second]);

        Assert.Equal("A__B_dFoo", UnionCarrierNames.ConstituentName(first, sameName));
        Assert.Equal("A_dB_dFoo", UnionCarrierNames.ConstituentName(second, sameName));
    }

    private string Copied()
    {
        return $"(u.IsRing_1_Int32 ? ({UnionCarrierNames.CarrierName(union)})(u.AsRing_1_Int32?.Clone()!) : u)";
    }

    private static CloneVerdict Clonable(IMistType _)
    {
        return new CloneVerdict(CloneKind.Declared);
    }
}