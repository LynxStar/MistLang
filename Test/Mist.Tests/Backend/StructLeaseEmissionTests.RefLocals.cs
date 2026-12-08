using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CloneFragments;

namespace Mist.Tests.Backend;

public sealed partial class StructLeaseEmissionTests
{
    [Fact]
    public void AnOrdinaryStructReadonlyRefNamesTheLenderAcrossAnAwait()
    {
        AssertResumedStruct(HandBuiltModel.Struct("Counter"));
    }

    [Fact]
    public void AnOwnedStructReadonlyRefNamesTheLenderAcrossAnAwait()
    {
        AssertResumedStruct(HandBuiltModel.OwnedStruct("Counter"));
    }

    private void AssertResumedStruct(StructType structure)
    {
        var lender = new LocalVariable("lender", structure);
        var alias = new LocalVariable("view", structure) { IsRef = true, IsReadonly = true, DeclarationNode = HandBuiltModel.Node(3) };
        var field = IntegerField(structure);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(alias, Ref(lender)), EmitAwait(),
            Write(Ref(lender), field), Return(Access(Ref(alias), field)));

        var (code, diagnostics) = Emit(body, LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Contains("await pending;\nlender.N = 2;\nreturn lender.N;", code, StringComparison.Ordinal);
        Assert.DoesNotContain("ref readonly", code, StringComparison.Ordinal);
        Assert.DoesNotContain("view", code, StringComparison.Ordinal);
    }

    [Fact]
    public void AResumedRefIntWritesTheLendersStorageEvenAfterItsValueChanges()
    {
        var integer = model.Type("Int32");
        var lender = new LocalVariable("n", integer);
        var alias = new LocalVariable("r", integer) { IsRef = true, DeclarationNode = HandBuiltModel.Node(3) };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(alias, Ref(lender)), EmitAwait(),
            Set(lender, 7), Set(alias, 8), Return(Ref(alias)));

        var (code, diagnostics) = Emit(body, LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Equal("await pending;\nn = 7;\nn = 8;\nreturn n;\n", code);
    }

    [Fact]
    public void ARefLocalAlsoReplaysAcrossAnAwaitIntroducedByPromotion()
    {
        var integer = model.Type("Int32");
        var lender = new LocalVariable("n", integer);
        var alias = new LocalVariable("r", integer) { IsRef = true, DeclarationNode = HandBuiltModel.Node(3) };
        var next = Static("Next", integer);
        model.Model.TaskDrops.RecordDrop(next);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(alias, Ref(lender)),
            new LocalDeclarationStatement(new LocalVariable("t", integer), Call(next, null, 0)),
            Set(alias, 5), Return(Ref(alias)));

        using var promotion = AsyncPromotion.Enter(model.Model);
        var (code, diagnostics) = Emit(body, LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Contains("int t = await Next();\nn = 5;\nreturn n;", code, StringComparison.Ordinal);
        Assert.DoesNotContain("ref int r", code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("field", LenderReason)]
    [InlineData("element", LenderReason)]
    [InlineData("alias", LenderReason)]
    [InlineData("lease", LenderReason)]
    [InlineData("parameter", LenderReason)]
    [InlineData("computed", LenderReason)]
    [InlineData("loop", "it is used in a loop that awaits")]
    [InlineData("loop backedge", "it is used in a loop that awaits")]
    [InlineData("same expression", "it is used in the same expression as an await")]
    [InlineData("readonly receiver", "it is used where replay cannot retain the readonly qualification of its storage")]
    public void AResumedRefThatCannotBeReplayedReportsItsDeclaration(string form, string reason)
    {
        var integer = model.Type("Int32");
        var box = HandBuiltModel.Class("Box");
        var structure = HandBuiltModel.OwnedClass("Chit");
        IMistType type = form switch
        {
            "lease" => structure,
            "readonly receiver" => HandBuiltModel.Struct("Counter"),
            _ => integer,
        };
        var alias = new LocalVariable("r", type) { IsRef = true, IsReadonly = form == "readonly receiver", DeclarationNode = HandBuiltModel.Node(3) };
        var lender = new LocalVariable("n", type)
        {
            IsRef = form == "alias",
            Parameter = form == "parameter" ? new Parameter("n", type) : null,
            Ownership = form == "lease" ? OwnershipKind.Borrowed : OwnershipKind.Unrestricted,
        };
        var receiver = Ref(new LocalVariable("box", box));
        var field = new Field("N", integer, default, Public) { DeclaringType = box };
        var getter = new Method("Where", integer, [], Public with { IsStatic = true, IsRef = true }) { DeclaringType = box };
        var array = Ref(new LocalVariable("items", SizedSequenceTypes.ArrayOf(integer, 1)));
        var source = form switch
        {
            "field" => (Expression)Access(receiver, field),
            "element" => new IndexExpression(HandBuiltModel.Node(), array, HandBuiltModel.Literal(integer, 0L), integer),
            "computed" => Call(getter, null, 0),
            _ => Ref(lender),
        };
        var next = Static("Next", integer);
        model.Model.TaskDrops.RecordDrop(next);
        Statement[] after = form switch
        {
            "loop" => [new WhileStatement(Ref(new LocalVariable("ready", model.Type("Boolean"))), HandBuiltModel.Block(EmitAwait(), Set(alias, 4)))],
            "loop backedge" => [new WhileStatement(Ref(new LocalVariable("ready", model.Type("Boolean"))), HandBuiltModel.Block(Set(alias, 4), EmitAwait()))],
            "same expression" => [Return(new BinaryExpression(HandBuiltModel.Node(), Call(next, null, 0), BinaryOperatorKind.Add, Ref(alias), integer))],
            "readonly receiver" => [EmitAwait(), Return(new MemberAccessExpression(HandBuiltModel.Node(), Ref(alias), "Value", integer))],
            _ => [EmitAwait(), Return(Ref(alias))],
        };
        var body = HandBuiltModel.Block([new LocalDeclarationStatement(alias, source), .. after]);

        using var promotion = AsyncPromotion.Enter(model.Model);
        var (_, diagnostics) = Emit(body, Tiers(lender, Holder.Borrowed));

        AssertLeaseReason(diagnostics, reason);
        Assert.Equal(3, Assert.IsType<SourceRange>(Assert.Single(diagnostics).Location).Offset);
    }

    [Theory]
    [InlineData("before await")]
    [InlineData("before await in expression")]
    [InlineData("before await then break")]
    [InlineData("discarded task before read")]
    [InlineData("break before a deferred task")]
    public void ARefToAFieldNotLiveAcrossSuspensionKeepsItsOriginalSpelling(string shape)
    {
        var integer = model.Type("Int32");
        var box = HandBuiltModel.Class("Box");
        var field = new Field("N", integer, default, Public) { DeclaringType = box };
        var alias = new LocalVariable("r", integer) { IsRef = true, DeclarationNode = HandBuiltModel.Node(3) };
        var next = Static("Next", integer);
        model.Model.TaskDrops.RecordDrop(next);
        Statement[] after = shape switch
        {
            "before await" => [Set(alias, 4), EmitAwait()],
            "before await in expression" => [Return(new BinaryExpression(HandBuiltModel.Node(), Ref(alias), BinaryOperatorKind.Add, Call(next, null, 0), integer))],
            "before await then break" => [new WhileStatement(HandBuiltModel.Literal(model.Type("Boolean"), true), HandBuiltModel.Block(Set(alias, 4), EmitAwait(), new BreakStatement()))],
            "discarded task before read" => [new ExpressionStatement(Call(Static("Tick", new LifetimeFragments().Task), null, 0)), Set(alias, 4)],
            "break before a deferred task" => [new WhileStatement(HandBuiltModel.Literal(model.Type("Boolean"), true),
                HandBuiltModel.Block(new BreakStatement(), new ExpressionStatement(Call(Static("Tick", new LifetimeFragments().Task), null, 0)))), Set(alias, 4)],
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
        var body = HandBuiltModel.Block([new LocalDeclarationStatement(alias, Access(Ref(new LocalVariable("box", box)), field)), .. after]);

        using var promotion = AsyncPromotion.Enter(model.Model);
        var (code, diagnostics) = Emit(body, LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Contains("ref int r = ref box.N;", code, StringComparison.Ordinal);
    }

    [Fact]
    public void ARefLocalReplaysAfterAnAwaitAtAnInnerScopesExit()
    {
        var integer = model.Type("Int32");
        var lender = new LocalVariable("n", integer);
        var alias = new LocalVariable("r", integer) { IsRef = true, DeclarationNode = HandBuiltModel.Node(3) };
        var task = new ExpressionStatement(Call(Static("Tick", new LifetimeFragments().Task), null, 0));
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(alias, Ref(lender)), HandBuiltModel.Block(task), Return(Ref(alias)));

        var (code, diagnostics) = Emit(body, LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Contains("await ", code, StringComparison.Ordinal);
        Assert.Contains("return n;", code, StringComparison.Ordinal);
        Assert.DoesNotContain("ref int r", code, StringComparison.Ordinal);
    }

    private static ExpressionStatement Set(LocalVariable local, long value)
    {
        return new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), Ref(local), HandBuiltModel.Literal(local.Type, value), local.Type));
    }
}