using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;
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

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ConstructorRefArgumentsAreConsumedBeforeObjectInitialization(bool hasInitializer, bool argumentAwaits)
    {
        var integer = model.Type("Int32");
        var lender = new LocalVariable("n", integer);
        var alias = new LocalVariable("r", integer) { IsRef = true, DeclarationNode = HandBuiltModel.Node(3) };
        var box = HandBuiltModel.Class("Box");
        var parameter = new Parameter("value", integer, new ParameterModifier(false, true, default, ByRefDirection.Ref));
        var constructor = new Constructor("Box", box,
            argumentAwaits ? [parameter, new Parameter("initial", integer)] : [parameter], Public);
        var field = new Field("V", integer, default, Public) { DeclaringType = box };
        var next = Static("Next", integer);
        model.Model.TaskDrops.RecordDrop(next);
        var allocation = new NewExpression(HandBuiltModel.Node(), box,
            argumentAwaits ? [Ref(alias), Call(next, null, 0)] : [Ref(alias)], constructor,
            hasInitializer ? [new ObjectInitializerAssignment(HandBuiltModel.Node(), "V",
                argumentAwaits ? HandBuiltModel.Literal(integer, 2L) : Call(next, null, 0), integer,
                member: new FieldResult(field, box, []))] : [],
            argumentAwaits ? [integer, integer] : [integer]);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(alias, Ref(lender)),
            new LocalDeclarationStatement(new LocalVariable("box", box), allocation), Return(Ref(lender)));

        using var promotion = AsyncPromotion.Enter(model.Model);
        var (code, diagnostics) = Emit(body, LocalTiers.Declared);

        if(argumentAwaits)
        {
            AssertLeaseReason(diagnostics, "it is used in the same expression as an await");
            Assert.Equal(3, Assert.IsType<SourceRange>(Assert.Single(diagnostics).Location).Offset);
        }
        else
        {
            Assert.Empty(diagnostics);
            Assert.Contains("ref int r = ref n;", code, StringComparison.Ordinal);
            Assert.Contains("new Box(ref r) { V = await Next() }", code, StringComparison.Ordinal);
        }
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

    [Theory]
    [InlineData("property", false, true)]
    [InlineData("list", false, true)]
    [InlineData("switch", false, true)]
    [InlineData("foreach", false, true)]
    [InlineData("property", true, true)]
    [InlineData("list", true, true)]
    [InlineData("switch", true, true)]
    [InlineData("foreach", true, true)]
    [InlineData("property", true, false)]
    [InlineData("list", true, false)]
    [InlineData("switch", true, false)]
    [InlineData("foreach", true, false)]
    public void ReadonlyImplicitReceiverUsesAreCheckedThroughoutTheReplayedScope(string form, bool beforeAwait, bool resumed)
    {
        var structure = HandBuiltModel.Struct("Counter");
        var lender = new LocalVariable("n", structure);
        var alias = new LocalVariable("r", structure) { IsRef = true, IsReadonly = true, DeclarationNode = HandBuiltModel.Node(3) };
        var use = RefLocalUses.ImplicitReceiver(form, Ref(alias), model) switch
        {
            IsPatternExpression test => (Statement)new IfStatement(test, HandBuiltModel.Block(), null),
            SwitchExpression selection => new LocalDeclarationStatement(new LocalVariable("chosen", selection.Type), selection),
            ForEachStatement loop => loop,
            _ => throw new ArgumentOutOfRangeException(nameof(form)),
        };
        var read = Return(Access(Ref(resumed ? alias : lender), IntegerField(structure)));
        var body = HandBuiltModel.Block([new LocalDeclarationStatement(alias, Ref(lender)),
            .. beforeAwait ? new Statement[] { use, EmitAwait() } : [EmitAwait(), use], read]);

        var (code, diagnostics) = Emit(body, LocalTiers.Declared);

        if(resumed)
        {
            AssertLeaseReason(diagnostics, "replay of a readonly ref used as a value-type pattern or iteration receiver is not supported");
            Assert.Equal(3, Assert.IsType<SourceRange>(Assert.Single(diagnostics).Location).Offset);
        }
        else
        {
            Assert.Empty(diagnostics);
            Assert.Contains("ref readonly Counter r = ref n;", code, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AReadonlyRefPassedByLocationIsRefusedOnlyWhenReplayed(bool resumed)
    {
        var integer = model.Type("Int32");
        var lender = new LocalVariable("n", integer);
        var alias = new LocalVariable("r", integer) { IsRef = true, IsReadonly = true, DeclarationNode = HandBuiltModel.Node(3) };
        var parameter = new Parameter("value", integer, new ParameterModifier(true, true, default, ByRefDirection.In));
        var read = new ExpressionStatement(Call(Static("Read", model.Type("Void"), parameter), null, 0, Ref(alias)));
        var body = HandBuiltModel.Block([new LocalDeclarationStatement(alias, Ref(lender)),
            .. resumed ? new Statement[] { EmitAwait(), read } : [read, EmitAwait()], Return(Ref(lender))]);

        var (code, diagnostics) = Emit(body, LocalTiers.Declared);

        if(resumed)
        {
            AssertLeaseReason(diagnostics, "replay of a readonly ref passed by location is not supported");
            Assert.Equal(3, Assert.IsType<SourceRange>(Assert.Single(diagnostics).Location).Offset);
        }
        else
        {
            Assert.Empty(diagnostics);
            Assert.Contains("Read(in r);", code, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(false, true, "ref (new int[] { r })[0], await Next()")]
    [InlineData(true, false, "ref (new int[] { n })[0], 2")]
    [InlineData(false, false, "ref (new int[] { r })[0], 2")]
    public void AGenericBorrowKeepsOnlyTheStorageRequiredAtTheCall(bool readOnly, bool awaitArgument, string expected)
    {
        var integer = model.Type("Int32");
        var alias = new LocalVariable("r", integer) { IsRef = true, IsReadonly = readOnly, DeclarationNode = HandBuiltModel.Node(3) };
        var box = HandBuiltModel.Class("Box");
        var field = new Field("N", integer, default, Public) { DeclaringType = box };
        Expression source = readOnly ? Ref(new LocalVariable("n", integer)) : Access(Ref(new LocalVariable("box", box)), field);
        var next = Static("Next", integer);
        model.Model.TaskDrops.RecordDrop(next);
        var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
        var read = Static("Read", integer, LendingConventionTests.Declared(open, "borrowed"), new Parameter("suffix", integer));
        read.TypeParametersList.Add(open);
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), read),
            [Ref(alias), awaitArgument ? Call(next, null, 0) : HandBuiltModel.Literal(integer, 2L)], integer, read, [integer, integer]);
        var body = HandBuiltModel.Block([new LocalDeclarationStatement(alias, source),
            .. readOnly ? new Statement[] { EmitAwait() } : [], Return(call)]);

        using var promotion = AsyncPromotion.Enter(model.Model);
        var (code, diagnostics) = Emit(body, LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Contains($"({expected})", code, StringComparison.Ordinal);
    }

    private static ExpressionStatement Set(LocalVariable local, long value)
    {
        return new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), Ref(local), HandBuiltModel.Literal(local.Type, value), local.Type));
    }
}