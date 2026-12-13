using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;
using static Mist.Tests.Helpers.CloneFragments;

namespace Mist.Tests.Backend;

public sealed partial class StructLeaseEmissionTests
{
    [Theory]
    [InlineData("optional", OwnershipKind.Owned)]
    [InlineData("optional", OwnershipKind.Unrestricted)]
    [InlineData("tuple", OwnershipKind.Owned)]
    [InlineData("tuple", OwnershipKind.Unrestricted)]
    public void AnOptionalOrTupleOfAnOwnedStructIsLentByTheLendersLocation(string shape, OwnershipKind written)
    {
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        IMistType composite = shape == "optional"
            ? new UnionType([gauge, model.Type("Void")])
            : new TupleType([gauge, LendingConventionTests.Type("readonly owned struct")]);
        var lender = Ref(new LocalVariable("held", composite) { Ownership = written });

        var (code, diagnostics) = Emit(HandBuiltModel.Block(new ExpressionStatement(Call(Bump(composite), null, 0, lender))), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Equal("Bump(ref held);\n", code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AKeywordFreeTupleCopiedOrBoundByAPatternHoldsItsOwnValue(bool pattern)
    {
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var pair = new TupleType([gauge, model.Type("Int32")]);
        var held = new LocalVariable("held", pair);
        var named = new LocalVariable("copy", pair) { DeclarationNode = HandBuiltModel.Node(3) };
        var lend = new ExpressionStatement(Call(Bump(pair), null, 0, Ref(named)));
        Statement statement = pattern
            ? new IfStatement(new IsPatternExpression(HandBuiltModel.Node(), Ref(held), new TypeTestPattern(HandBuiltModel.Node(), pair, named, pair), model.Type("Boolean")), HandBuiltModel.Block(lend), null)
            : new LocalDeclarationStatement(named, Ref(held));
        var body = pattern ? HandBuiltModel.Block(statement) : HandBuiltModel.Block(statement, lend);

        var (code, diagnostics) = Emit(body, Tiers(named, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Equal(pattern
            ? "if (held is System.ValueTuple<Gauge, int> copy)\n{\n    Bump(ref copy);\n}\n"
            : "(Gauge, int) copy = held;\nBump(ref copy);\n", code);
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

    [Fact]
    public void TwoMembersFilledByOneArgumentEachGetBackTheirOwnCarrier()
    {
        var (gauge, optional, union) = Composites();
        var integer = model.Type("Int32");
        var two = Static("Two", integer, Borrowed("a", optional), Borrowed("b", union), new Parameter("k", integer));
        var first = new LocalVariable("first", gauge) { Ownership = OwnershipKind.Owned };
        var second = new LocalVariable("second", gauge) { Ownership = OwnershipKind.Owned };

        var (code, diagnostics) = Emit(HandBuiltModel.Block(Return(Call(two, null, 0, Ref(first), Ref(second), HandBuiltModel.Literal(integer, 0L)))), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Equal("return MistOwnership.Restored(MistOwnership.Restored(Two(ref MistOwnership.Held(new Gauge?[1], out var __e1)[0], ref MistOwnership.Held(new Union_Gauge_Meter[1], out var __e2)[0], MistOwnership.Filled<int, Union_Gauge_Meter>(MistOwnership.Filled<int, Gauge?>(0, __e1[0] = first), __e2[0] = second)), ref first, MistOwnership.PresentPayload(ref __e1[0])[0]), ref second, __e2[0].StoredGauge);\n", code);
    }

    [Theory]
    [InlineData(ByRefDirection.Ref, "ref")]
    [InlineData(ByRefDirection.Out, "out")]
    [InlineData(ByRefDirection.In, "in")]
    public void AByReferenceArgumentBesideALentMemberNeverFillsItsCarrier(ByRefDirection direction, string keyword)
    {
        var (gauge, optional, _) = Composites();
        var integer = model.Type("Int32");
        var slot = new Parameter("slot", integer, new ParameterModifier(direction == ByRefDirection.In, true, OwnershipKind.Unrestricted, direction));
        var last = Static("Last", integer, Borrowed("a", optional), slot);
        var filled = Static("Filled", integer, Borrowed("a", optional), slot, new Parameter("k", integer));
        var lender = new LocalVariable("gauge", gauge) { Ownership = OwnershipKind.Owned };
        var n = Ref(new LocalVariable("n", integer));

        var (alone, refused) = Emit(HandBuiltModel.Block(Return(Call(last, null, 0, Ref(lender), n))), LocalTiers.Declared);
        var (beside, diagnostics) = Emit(HandBuiltModel.Block(Return(Call(filled, null, 0, Ref(lender), n, HandBuiltModel.Literal(integer, 4L)))), LocalTiers.Declared);

        Assert.Empty(refused);
        Assert.Empty(diagnostics);
        Assert.Equal($"return MistOwnership.Restored(Last(ref MistOwnership.Held(new Gauge?[] {{ gauge }}, out var __e1)[0], {keyword} n), ref gauge, MistOwnership.PresentPayload(ref __e1[0])[0]);\n", alone);
        Assert.Equal($"return MistOwnership.Restored(Filled(ref MistOwnership.Held(new Gauge?[1], out var __e1)[0], {keyword} n, MistOwnership.Filled<int, Gauge?>(4, __e1[0] = gauge)), ref gauge, MistOwnership.PresentPayload(ref __e1[0])[0]);\n", beside);
    }

    [Fact]
    public void AnArgumentAfterAValuePackFillsTheCarrierAndThePackNever()
    {
        var (gauge, _, union) = Composites();
        var integer = model.Type("Int32");
        var rest = new Parameter("rest", new TupleType([integer, integer])) { IsFlattened = true };
        var pack = Static("Pack", integer, Borrowed("u", union), rest, new Parameter("k", integer));
        var lender = new LocalVariable("gauge", gauge) { Ownership = OwnershipKind.Owned };
        var call = Call(pack, null, 0, Ref(lender), HandBuiltModel.Literal(integer, 1L), HandBuiltModel.Literal(integer, 2L), HandBuiltModel.Literal(integer, 3L));

        var (code, diagnostics) = Emit(HandBuiltModel.Block(Return(call)), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Equal("return MistOwnership.Restored(Pack(ref MistOwnership.Held(new Union_Gauge_Meter[1], out var __e1)[0], (1, 2), MistOwnership.Filled<int, Union_Gauge_Meter>(3, __e1[0] = gauge)), ref gauge, __e1[0].StoredGauge);\n", code);
    }

    [Fact]
    public void AVoidCallInALoopInitializerStoresTheMemberBackInTheInitializer()
    {
        var (gauge, _, union) = Composites();
        var lender = new LocalVariable("gauge", gauge) { Ownership = OwnershipKind.Owned };
        var loop = new ForStatement(new ExpressionStatement(Call(VoidBump(union), null, 0, Ref(lender))), null, null, HandBuiltModel.Block());

        var (code, diagnostics) = Emit(HandBuiltModel.Block(loop), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Equal("for (Bump(ref MistOwnership.Held(new Union_Gauge_Meter[] { gauge }, out var __e1)[0]), gauge = __e1[0].StoredGauge; ; )\n{\n}\n", code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConditionalCallDeclaresItsCellBeforeTheReceiverIsTestedAndRestoresOnlyWhatItFilled(bool valued)
    {
        var (gauge, optional, _) = Composites();
        var tool = HandBuiltModel.Class("Tool");
        var returned = valued ? model.Type("Int32") : model.Type("Void");
        IMistType called = valued ? new UnionType([returned, model.Type("Void")]) : returned;
        var nudge = new Method("Nudge", returned, [Borrowed("a", optional)], Public) { DeclaringType = tool };
        var receiver = Ref(new LocalVariable("tool", new UnionType([tool, model.Type("Void")])));
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, nudge.Name, called, isConditional: true);
        var lender = new LocalVariable("gauge", gauge) { Ownership = OwnershipKind.Owned };
        var call = new InvocationExpression(HandBuiltModel.Node(), callee, [Ref(lender)], called, nudge, [optional]);
        Statement statement = valued ? new LocalDeclarationStatement(new LocalVariable("r", call.Type), call) : new ExpressionStatement(call);

        var (code, diagnostics) = Emit(HandBuiltModel.Block(statement), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Equal(valued
            ? "int? r = MistOwnership.Restored(MistOwnership.Unheld(out Gauge?[]? __e1), tool?.Nudge(ref MistOwnership.Held(new Gauge?[] { gauge }, out __e1)[0]), ref gauge, __e1 is null ? gauge : MistOwnership.PresentPayload(ref __e1[0])[0]);\n"
            : "MistOwnership.Unheld(out Gauge?[]? __e1); tool?.Nudge(ref MistOwnership.Held(new Gauge?[] { gauge }, out __e1)[0]);\ngauge = __e1 is null ? gauge : MistOwnership.PresentPayload(ref __e1[0])[0];\n", code);
    }

    [Fact]
    public void AnElementLenderIsSelectedOnceWhereItIsLent()
    {
        var (gauge, optional, _) = Composites();
        var integer = model.Type("Int32");
        var array = model.Interner.GetOrCreateConstructedType(model.Type("Array<,>"), [gauge, model.Interner.GetOrCreateUnknownValue(integer)]);
        var next = Static("Next", integer);
        var read = Static("Read", integer, Borrowed("a", optional), new Parameter("k", integer));
        var element = new IndexExpression(HandBuiltModel.Node(), Ref(new LocalVariable("gauges", array)), Call(next, null, 0), gauge);

        var (code, diagnostics) = Emit(HandBuiltModel.Block(Return(Call(read, null, 0, element, HandBuiltModel.Literal(integer, 1L)))), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Equal("return MistOwnership.Restored(Read(ref MistOwnership.Held(((gauges, Next()) is var __e2 ? new Gauge?[1] : null!), out var __e1)[0], MistOwnership.Filled<int, Gauge?>(1, __e1[0] = __e2.Item1[__e2.Item2])), ref __e2.Item1[__e2.Item2], MistOwnership.PresentPayload(ref __e1[0])[0]);\n", code);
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