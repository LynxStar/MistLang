using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;
using static Mist.Tests.Helpers.CloneFragments;

namespace Mist.Tests.Backend;

public sealed partial class StructLeaseEmissionTests
{
    [Theory]
    [InlineData("optional")]
    [InlineData("tuple")]
    public void AnOptionalOrTupleOfAnOwnedStructIsLentByTheLendersLocation(string shape)
    {
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        IMistType composite = shape == "optional"
            ? new UnionType([gauge, model.Type("Void")])
            : new TupleType([gauge, LendingConventionTests.Type("readonly owned struct")]);
        var lender = Ref(new LocalVariable("held", composite) { Ownership = OwnershipKind.Owned });

        var (code, diagnostics) = Emit(HandBuiltModel.Block(new ExpressionStatement(Call(Bump(composite), null, 0, lender))), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Equal("Bump(ref held);\n", code);
    }

    [Fact]
    public void AMemberLentToAUnionParameterIsStoredBackIntoItsLenderAfterTheCall()
    {
        var ticket = Linear();
        var union = new UnionType([ticket, Affine()]);
        var lender = Ref(new LocalVariable("lender", ticket) { Ownership = OwnershipKind.Owned });

        var bump = Static("Bump", model.Type("Void"), new Parameter("c", union, new ParameterModifier(false, false, OwnershipKind.Borrowed)));

        var (code, diagnostics) = Emit(HandBuiltModel.Block(new ExpressionStatement(Call(bump, null, 0, lender))), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Equal("Bump(ref MistOwnership.Held(new Union_Chit_Ticket[] { lender }, out var __e1)[0]);\nlender = __e1[0].StoredTicket;\n", code);
    }

    [Fact]
    public void AMemberLentToAValuedCallIsStoredBackBeforeTheResultIsUsed()
    {
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var optional = new UnionType([gauge, model.Type("Void")]);
        var integer = model.Type("Int32");
        var read = Static("Read", integer, new Parameter("o", optional, new ParameterModifier(false, false, OwnershipKind.Borrowed)));
        var lender = Ref(new LocalVariable("gauge", gauge) { Ownership = OwnershipKind.Owned });

        var (code, diagnostics) = Emit(HandBuiltModel.Block(Return(Call(read, null, 0, lender))), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Equal("return MistOwnership.Restored(Read(ref MistOwnership.Held(new Gauge?[] { gauge }, out var __e1)[0]), ref gauge, MistOwnership.PresentPayload(ref __e1[0])[0]);\n", code);
    }

    [Fact]
    public void ACarrierIsFilledByTheLastValueArgumentSoItSeesWhatAnEarlierArgumentWrote()
    {
        var (gauge, optional, union) = Composites();
        var integer = model.Type("Int32");
        var twice = Static("Twice", integer, Borrowed("a", optional), new Parameter("k", integer));
        var test = Static("Test", integer, Borrowed("u", union));
        var lender = new LocalVariable("gauge", gauge) { Ownership = OwnershipKind.Owned };

        var (code, diagnostics) = Emit(HandBuiltModel.Block(Return(Call(twice, null, 0, Ref(lender), Call(test, null, 1, Ref(lender))))), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Equal("return MistOwnership.Restored(Twice(ref MistOwnership.Held(new Gauge?[1], out var __e1)[0], MistOwnership.Filled<int, Gauge?>(MistOwnership.Restored(Test(ref MistOwnership.Held(new Union_Gauge_Meter[] { gauge }, out var __e2)[0]), ref gauge, __e2[0].StoredGauge), __e1[0] = gauge)), ref gauge, MistOwnership.PresentPayload(ref __e1[0])[0]);\n", code);
    }

    [Fact]
    public void AVoidCallInALoopStepStoresTheMemberBackInTheStep()
    {
        var (gauge, _, union) = Composites();
        var lender = new LocalVariable("gauge", gauge) { Ownership = OwnershipKind.Owned };
        var loop = new ForStatement(null, null, Call(VoidBump(union), null, 0, Ref(lender)), HandBuiltModel.Block());

        var (code, diagnostics) = Emit(HandBuiltModel.Block(loop), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Equal("for (; ; Bump(ref MistOwnership.Held(new Union_Gauge_Meter[] { gauge }, out var __e1)[0]), gauge = __e1[0].StoredGauge)\n{\n}\n", code);
    }

    [Fact]
    public void AVoidCallAsALambdaResultStoresTheMemberBackInABlockBody()
    {
        var (gauge, _, union) = Composites();
        var lender = new LocalVariable("gauge", gauge) { Ownership = OwnershipKind.Owned };
        var action = new FunctionType([], model.Type("Void"));
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], Call(VoidBump(union), null, 0, Ref(lender)), null, false, action);

        var (code, diagnostics) = Emit(HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("act", action), lambda)), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Equal("System.Action act = () =>\n{\n    Bump(ref MistOwnership.Held(new Union_Gauge_Meter[] { gauge }, out var __e1)[0]);\n    gauge = __e1[0].StoredGauge;\n}\n;\n", code);
    }

    [Fact]
    public void ACallThatReturnsByReferenceStoresTheMemberBackAndKeepsItsReference()
    {
        var (gauge, _, union) = Composites();
        var integer = model.Type("Int32");
        var pick = new Method("Pick", integer, [Borrowed("u", union)], Public with { IsStatic = true, IsRef = true }) { DeclaringType = HandBuiltModel.Class("Program") };
        var lender = new LocalVariable("gauge", gauge) { Ownership = OwnershipKind.Owned };

        var (code, diagnostics) = Emit(HandBuiltModel.Block(Return(Call(pick, null, 0, Ref(lender)))), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Equal("return MistOwnership.RestoredLocation(ref Pick(ref MistOwnership.Held(new Union_Gauge_Meter[] { gauge }, out var __e1)[0]), ref gauge, __e1[0].StoredGauge);\n", code);
    }

    [Fact]
    public void AMemberLentBesideAValuePackIsStoredBack()
    {
        var (gauge, _, union) = Composites();
        var integer = model.Type("Int32");
        var rest = new Parameter("rest", new TupleType([integer, integer])) { IsFlattened = true };
        var pack = Static("Pack", integer, Borrowed("u", union), rest);
        var lender = new LocalVariable("gauge", gauge) { Ownership = OwnershipKind.Owned };
        var call = Call(pack, null, 0, Ref(lender), HandBuiltModel.Literal(integer, 1L), HandBuiltModel.Literal(integer, 2L));

        var (code, diagnostics) = Emit(HandBuiltModel.Block(Return(call)), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Equal("return MistOwnership.Restored(Pack(ref MistOwnership.Held(new Union_Gauge_Meter[] { gauge }, out var __e1)[0], (1, 2)), ref gauge, __e1[0].StoredGauge);\n", code);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void AParamsArrayElementBesideALentMemberIsPassedAsItIs(int elements)
    {
        var (gauge, _, union) = Composites();
        var integer = model.Type("Int32");
        var array = model.Interner.GetOrCreateConstructedType(model.Type("Array<,>"), [integer, model.Interner.GetOrCreateUnknownValue(integer)]);
        var rest = new Parameter("xs", array) { IsFlattened = true };
        var pack = Static("Pack", integer, Borrowed("u", union), rest);
        var lender = new LocalVariable("gauge", gauge) { Ownership = OwnershipKind.Owned };
        var values = Enumerable.Range(1, elements).Select(value => (Expression)HandBuiltModel.Literal(integer, (long)value));
        var call = Call(pack, null, 0, [Ref(lender), .. values]);

        var (code, diagnostics) = Emit(HandBuiltModel.Block(Return(call)), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        var passed = string.Join(", ", Enumerable.Range(1, elements));
        Assert.Equal($"return MistOwnership.Restored(Pack(ref MistOwnership.Held(new Union_Gauge_Meter[] {{ gauge }}, out var __e1)[0], {passed}), ref gauge, __e1[0].StoredGauge);\n", code);
    }

    [Fact]
    public void AUnionLentToAWiderUnionGetsBackTheMemberItHolds()
    {
        var (_, _, union) = Composites();
        var integer = model.Type("Int32");
        var wide = new UnionType([.. union.Constituents, HandBuiltModel.Class("Box")]);
        var read = Static("Read", integer, Borrowed("u", wide));
        var lender = new LocalVariable("held", union) { Ownership = OwnershipKind.Owned };

        var (code, diagnostics) = Emit(HandBuiltModel.Block(Return(Call(read, null, 0, Ref(lender)))), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Equal("return MistOwnership.Restored(Read(ref MistOwnership.Held(new Union_Box_Gauge_Meter[] { held }, out var __e1)[0]), ref held, (__e1[0].IsGauge ? __e1[0].StoredGauge : __e1[0].IsMeter ? __e1[0].StoredMeter : held));\n", code);
    }

    [Fact]
    public void ANarrowedLenderGetsTheMemberBackThroughItsPayload()
    {
        var (gauge, optional, union) = Composites();
        var integer = model.Type("Int32");
        var read = Static("Read", integer, Borrowed("u", union));
        var lender = new LocalVariable("maybe", optional) { Ownership = OwnershipKind.Owned };

        var (code, diagnostics) = Emit(HandBuiltModel.Block(Return(Call(read, null, 0, new LocalReferenceExpression(HandBuiltModel.Node(), lender, gauge)))), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Equal("return MistOwnership.Restored(Read(ref MistOwnership.Held(new Union_Gauge_Meter[] { maybe.Value }, out var __e1)[0]), ref MistOwnership.NarrowedPayload(in maybe), __e1[0].StoredGauge);\n", code);
    }

    private (StructType Gauge, UnionType Optional, UnionType Union) Composites()
    {
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        return (gauge, new UnionType([gauge, model.Type("Void")]), new UnionType([gauge, HandBuiltModel.OwnedStruct("Meter")]));
    }

    private Method VoidBump(IMistType type)
    {
        return Static("Bump", model.Type("Void"), Borrowed("c", type));
    }

    private static Parameter Borrowed(string name, IMistType type)
    {
        return new Parameter(name, type, new ParameterModifier(false, false, OwnershipKind.Borrowed));
    }
}