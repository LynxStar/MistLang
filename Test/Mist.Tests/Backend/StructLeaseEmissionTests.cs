using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;
using static Mist.Tests.Helpers.CloneFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class StructLeaseEmissionTests
{
    private readonly HandBuiltModel model = new();

    [Fact]
    public void AnInferredBorrowClonesAStoredStructAndReachesItsOwnedCopy()
    {
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        var structure = (StructType)type;
        structure.Modifiers = structure.Modifiers with { IsOwned = true };
        model.Model.Clones = clones;
        var lender = Ref(new LocalVariable("lender", type) { Ownership = OwnershipKind.Owned });
        var lease = Binding(type);
        var field = IntegerField(structure);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, lender), Write(lender, field), Return(Access(Ref(lease), field)));
        var tiers = Tiers(lease, Holder.Borrowed);
        var assembly = model.Model.AddSelfAssembly("Probe");
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        assembly.CompilationUnits.Add(unit);
        unit.Types.Add(structure);
        structure.Assembly = assembly;
        structure.MethodsList.Add(new Method("Probe", field.Type, [], Public with { IsStatic = true }) { Body = body, DeclaringType = structure });

        using var demand = CloneDemand.Enter(model.Model, tiers: tiers);
        var (code, diagnostics) = Emit(body, tiers);

        Assert.Empty(diagnostics);
        Assert.True(CloneDemand.Constructs(structure));
        Assert.Contains("Probe.Mixed lease = lender.__CopyOwned();\nlender.N = 2;\nreturn lease.N;", code, StringComparison.Ordinal);
    }

    [Fact]
    public void AReadonlyFieldLeaseObservesAnInPlaceLenderWrite()
    {
        var structure = Affine();
        var box = HandBuiltModel.Class("Box");
        var field = new Field("Field", structure, default, Public) { DeclaringType = box };
        var lender = Access(new ThisExpression(HandBuiltModel.Node(), box), field);
        var lease = Binding(structure);
        var parameter = new Parameter("value", structure, new ParameterModifier(true, true, default, ByRefDirection.In));
        var peek = Static("Peek", model.Type("Void"), parameter);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, lender), Write(lender, IntegerField(structure)),
            new ExpressionStatement(Call(peek, null, 0, Ref(lease))));

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.ReadonlyRef));

        Assert.Empty(diagnostics);
        Assert.Contains("ref readonly Chit lease = ref this.Field;\nthis.Field.N = 2;\nPeek(in lease);", code, StringComparison.Ordinal);
    }

    [Fact]
    public void AWrittenAffineBorrowWritesThroughToItsLenderParameter()
    {
        var structure = Affine();
        var lender = new LocalVariable("lender", structure) { Parameter = new Parameter("lender", structure) };
        var lease = new LocalVariable("lease", structure) { Ownership = OwnershipKind.Borrowed };
        var field = IntegerField(structure);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, Ref(lender)), Write(Ref(lease), field), Return(Access(Ref(lease), field)));

        var (code, diagnostics) = Emit(body, LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Contains("ref Chit lease = ref lender;\nlease.N = 2;\nreturn lease.N;", code, StringComparison.Ordinal);
    }

    [Fact]
    public void AParenthesizedLenderBindsAsTheOriginalLocation()
    {
        var structure = Affine();
        var lease = Binding(structure);
        var lender = Ref(new LocalVariable("lender", structure));
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, lender));

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Equal("ref Chit lease = ref lender;\n", code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnIdentityCastLeaseLendsTheLocationItConverts(bool awaitThenRead)
    {
        var structure = Affine();
        var lease = Binding(structure);
        var lender = Ref(new LocalVariable("lender", structure));
        var cast = new CastExpression(HandBuiltModel.Node(), lender, structure, [], structure);
        Statement[] after = awaitThenRead ? [EmitAwait(), Return(Access(Ref(lease), IntegerField(structure)))] : [];
        var body = HandBuiltModel.Block([new LocalDeclarationStatement(lease, cast), .. after]);

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        if(awaitThenRead)
        {
            Assert.Equal("MIST0581", Assert.Single(diagnostics).Number.Value);
        }
        else
        {
            Assert.Empty(diagnostics);
            Assert.Equal("ref Chit lease = ref lender;\n", code);
        }
    }

    [Fact]
    public void AnIdentityCastArgumentLendsTheLocationItConverts()
    {
        var structure = Affine();
        var lender = Ref(new LocalVariable("lender", structure));
        var cast = new CastExpression(HandBuiltModel.Node(), lender, structure, [], structure);

        var (code, diagnostics) = Emit(HandBuiltModel.Block(new ExpressionStatement(Call(Bump(structure), null, 0, cast))), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Equal("Bump(ref lender);\n", code);
    }

    [Theory]
    [InlineData(false, "ref Chit lease = ref box.Inner;\n")]
    [InlineData(true, "Bump(ref box.Inner);\n")]
    public void AFieldReachedThroughAnIdentityCastReceiverNamesTheReceiversField(bool argument, string expected)
    {
        var structure = Affine();
        var box = HandBuiltModel.OwnedStruct("Box");
        var inner = new Field("Inner", structure, default, Public) { DeclaringType = box };
        var cast = new CastExpression(HandBuiltModel.Node(), Ref(new LocalVariable("box", box)), box, [], box);
        var lease = Binding(structure);
        Statement statement = argument
            ? new ExpressionStatement(Call(Bump(structure), null, 0, Access(cast, inner)))
            : new LocalDeclarationStatement(lease, Access(cast, inner));

        var (code, diagnostics) = Emit(HandBuiltModel.Block(statement), Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Equal(expected, code);
    }

    [Theory]
    [InlineData(true, false, "ref Chit lease = ref (box is { } __e1 ? ref __e1.Field : ref lender);\nlease.N = 2;\n")]
    [InlineData(false, false, "ref Chit lease = ref (box is { } __e1 ? ref __e1.Field : ref MistOwnership.Lent(ref (new Chit[1])[0], Make()));\nlease.N = 2;\n")]
    [InlineData(true, true, "Bump(ref (box is { } __e1 ? ref __e1.Field : ref lender));\n")]
    public void AConditionalFieldAccessOfAClassLendsTheFieldItReaches(bool hasLender, bool argument, string expected)
    {
        var structure = Affine();
        var lease = Binding(structure);
        var box = HandBuiltModel.Class("Box");
        var optionalBox = new UnionType([box, model.Type("Void")]);
        var optionalChit = new UnionType([structure, model.Type("Void")]);
        var receiver = Ref(new LocalVariable("box", optionalBox));
        var field = new Field("Field", structure, default, Public) { DeclaringType = box };
        var conditional = new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, optionalChit,
            isConditional: true, member: new FieldResult(field, box, []));
        Expression fallback = hasLender ? Ref(new LocalVariable("lender", structure)) : Call(Static("Make", structure), null, 0);
        var source = new CoalesceExpression(HandBuiltModel.Node(), conditional, fallback, structure);
        var body = argument
            ? HandBuiltModel.Block(new ExpressionStatement(Call(Bump(structure), null, 0, source)))
            : HandBuiltModel.Block(new LocalDeclarationStatement(lease, source), Write(Ref(lease), IntegerField(structure)));

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Equal(expected, code);
    }

    [Fact]
    public void ARefReturningCallProvidesTheReadonlyLeaseLocation()
    {
        var structure = Affine();
        var lease = Binding(structure);
        var get = new Method("Get", structure, [], Public with { IsStatic = true, IsRef = true, IsReadonly = true })
        {
            DeclaringType = HandBuiltModel.Class("Program"),
        };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, Call(get, null, 0)));

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.ReadonlyRef));

        Assert.Empty(diagnostics);
        Assert.Equal("ref readonly Chit lease = ref Get();\n", code);
    }

    [Theory]
    [InlineData(false, "box.Current")]
    [InlineData(true, "box[0]")]
    public void ARefReturningAccessorProvidesTheWritableLeaseLocation(bool indexed, string expected)
    {
        var structure = Affine();
        var lease = Binding(structure);
        var box = HandBuiltModel.Class("Box");
        var receiver = Ref(new LocalVariable("box", box));
        var integer = model.Type("Int32");
        var modifiers = Public with { IsRef = true };
        var property = new Property("Current", structure, modifiers) { DeclaringType = box };
        Expression source = indexed
            ? new IndexExpression(HandBuiltModel.Node(), receiver, HandBuiltModel.Literal(integer, 0L), structure)
            {
                Indexer = new Indexer(structure, [new Parameter("i", integer)], modifiers) { DeclaringType = box },
                ParameterType = integer,
            }
            : new MemberAccessExpression(HandBuiltModel.Node(), receiver, property.Name, structure, member: new PropertyResult(property, box, []));
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, source));

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Equal($"ref Chit lease = ref {expected};\n", code);
    }

    [Theory]
    [InlineData(true, "ref Chit lease = ref")]
    [InlineData(false, "Chit lease =")]
    public void AFieldOfAStructResultKeepsStorageOnlyThroughARefReturningReceiver(bool returnsRef, string expected)
    {
        var structure = Affine();
        var lease = Binding(structure);
        var box = HandBuiltModel.Struct("Box");
        var get = new Method("Get", box, [], Public with { IsStatic = true, IsRef = returnsRef })
        {
            DeclaringType = HandBuiltModel.Class("Program"),
        };
        var field = new Field("Field", structure, default, Public) { DeclaringType = box };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, Access(Call(get, null, 0), field)));

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Equal($"{expected} Get().Field;\n", code);
    }

    [Fact]
    public void AReadonlySwitchLeaseObservesAnInPlaceWriteToTheSelectedField()
    {
        var structure = Affine();
        var box = HandBuiltModel.Class("Box");
        var self = new ThisExpression(HandBuiltModel.Node(), box);
        var lender = Access(self, new Field("Field", structure, default, Public) { DeclaringType = box });
        var other = Access(self, new Field("Other", structure, default, Public) { DeclaringType = box });
        var lease = Binding(structure);
        var field = IntegerField(structure);
        var selector = Call(Static("Select", model.Type("Boolean")), null, 0);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, Select(selector, lender, other)),
            Write(lender, field), Return(Access(Ref(lease), field)));

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.ReadonlyRef));

        Assert.Empty(diagnostics);
        Assert.Equal("ref readonly Chit lease = ref (Select() is var __e1 && __e1 is true ? ref this.Field : ref (__e1 is var _ ? ref this.Other : ref MistOwnership.NoMatchingLocation<Chit>()));\n"
            + "this.Field.N = 2;\nreturn lease.N;\n", code);
    }

    [Fact]
    public void AWritableSwitchLeaseUpdatesTheSelectedLenderBeforeItsScopeEnds()
    {
        var structure = Affine();
        var lender = Ref(new LocalVariable("lender", structure));
        var other = Ref(new LocalVariable("other", structure));
        var lease = new LocalVariable("lease", structure) { Ownership = OwnershipKind.Borrowed };
        var field = IntegerField(structure);
        var selector = Ref(new LocalVariable("first", model.Type("Boolean")));
        var inner = HandBuiltModel.Block(new LocalDeclarationStatement(lease, Select(selector, lender, other)), Write(Ref(lease), field));
        var body = HandBuiltModel.Block(inner, Return(Access(lender, field)));

        var (code, diagnostics) = Emit(body, LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Equal("{\n    ref Chit lease = ref (first is var __e1 && __e1 is true ? ref lender : ref (__e1 is var _ ? ref other : ref MistOwnership.NoMatchingLocation<Chit>()));\n"
            + "    lease.N = 2;\n}\nreturn lender.N;\n", code);
    }

    [Fact]
    public void ALeaseSwitchKeepsTheLenderWhenTheOtherArmProducesATemporary()
    {
        var structure = Affine();
        var lease = Binding(structure);
        var lender = Ref(new LocalVariable("lender", structure));
        var selector = Ref(new LocalVariable("first", model.Type("Boolean")));
        var source = Select(selector, lender, Call(Static("Make", structure), null, 0));
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, source), Write(Ref(lease), IntegerField(structure)));

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Equal("ref Chit lease = ref (first is var __e1 && __e1 is true ? ref lender : ref (__e1 is var _ "
            + "? ref MistOwnership.Lent(ref (new Chit[1])[0], Make()) : ref MistOwnership.NoMatchingLocation<Chit>()));\nlease.N = 2;\n", code);
    }

    [Fact]
    public void ACoalescedLeaseKeepsThePayloadWhenTheFallbackProducesATemporary()
    {
        var structure = Affine();
        var lease = Binding(structure);
        var source = Coalesce(Call(Static("Make", structure), null, 0));
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, source), Write(Ref(lease), IntegerField(structure)));

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Equal("ref Chit lease = ref (MistOwnership.PresentPayload(ref maybe) is { IsEmpty: false } __e1 "
            + "? ref __e1[0] : ref MistOwnership.Lent(ref (new Chit[1])[0], Make()));\nlease.N = 2;\n", code);
    }

    [Fact]
    public void AWritableCoalescedLeaseUpdatesThePayloadOrRunsTheFallbackStore()
    {
        var structure = Affine();
        var lease = Binding(structure);
        var other = Ref(new LocalVariable("other", structure));
        var store = new AssignmentExpression(HandBuiltModel.Node(), other, Call(Static("Make", structure), null, 0), structure);
        var inner = HandBuiltModel.Block(new LocalDeclarationStatement(lease, Coalesce(store)), Write(Ref(lease), IntegerField(structure)));

        var (code, diagnostics) = Emit(HandBuiltModel.Block(inner), Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Equal("{\n    ref Chit lease = ref (MistOwnership.PresentPayload(ref maybe) is { IsEmpty: false } __e1 "
            + "? ref __e1[0] : ref MistOwnership.Lent(ref other, Make()));\n    lease.N = 2;\n}\n", code);
    }

    [Fact]
    public void AnAssignmentResultLeaseEvaluatesTheTargetBeforeTheValueAndKeepsTheLocation()
    {
        var structure = Affine();
        var box = HandBuiltModel.Class("Box");
        var target = Access(Call(Static("GetBox", box), null, 0), new Field("Field", structure, default, Public) { DeclaringType = box });
        var store = new AssignmentExpression(HandBuiltModel.Node(), target, Call(Static("Make", structure), null, 0), structure);
        var lease = new LocalVariable("lease", structure) { Ownership = OwnershipKind.Borrowed };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, store), Write(Ref(lease), IntegerField(structure)));

        var (code, diagnostics) = Emit(body, LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Equal("ref Chit lease = ref MistOwnership.Lent(ref GetBox().Field, Make());\nlease.N = 2;\n", code);
    }

    [Fact]
    public void ACompoundAssignmentResultLeaseKeepsTheUpdatedLender()
    {
        var structure = Affine();
        var integer = model.Type("Int32");
        var lender = Ref(new LocalVariable("lender", structure));
        var left = new Parameter("left", structure, new ParameterModifier(false, false, OwnershipKind.Borrowed));
        var plus = new Operator(OperatorKind.Plus, structure, [left, new Parameter("step", integer)], Public with { IsStatic = true })
        {
            DeclaringType = structure,
        };
        var compound = new CompoundAssignmentExpression(HandBuiltModel.Node(), lender, BinaryOperatorKind.Add,
            HandBuiltModel.Literal(integer, 1L), structure, plus, IncrementForm.None);
        var lease = Binding(structure);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, compound), Write(Ref(lease), IntegerField(structure)));

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Equal("ref Chit lease = ref ((lender = Chit.op_Addition(ref lender, 1)) is var _ ? ref lender "
            + ": ref MistOwnership.NoMatchingLocation<Chit>());\nlease.N = 2;\n", code);
    }

    [Fact]
    public void AChainedCoalescedLeaseKeepsTheSelectedOptionalUntilItUnwrapsThePayload()
    {
        var structure = Affine();
        var optional = new UnionType([structure, model.Type("Void")]);
        var first = Ref(new LocalVariable("first", optional));
        var second = Ref(new LocalVariable("second", optional));
        var fallback = Ref(new LocalVariable("fallback", structure));
        var node = HandBuiltModel.Node();
        var source = new CoalesceExpression(node, new CoalesceExpression(node, first, second, optional), fallback, structure);
        var lease = Binding(structure);

        var (code, diagnostics) = Emit(HandBuiltModel.Block(new LocalDeclarationStatement(lease, source)), Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Equal("ref Chit lease = ref (MistOwnership.PresentPayload(ref (MistOwnership.PresentLocation(ref first) "
            + "is { IsEmpty: false } __e2 ? ref __e2[0] : ref second)) is { IsEmpty: false } __e1 ? ref __e1[0] : ref fallback);\n", code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReadonlyCoalescedLeaseKeepsTheSelectedLocationReadonly(bool sequenced)
    {
        var structure = Affine();
        var lease = Binding(structure);
        Expression fallback = Ref(new LocalVariable("other", structure) { IsRef = true, IsReadonly = true });
        if(sequenced)
        {
            var unit = new StructType("Void", "Standard", null, null, null) { Assembly = model.Model.AddStandardAssembly() };
            var effect = Call(Static("RunEffect", unit), null, 0);
            var get = new Method("Get", structure, [new Parameter("unit", unit)], Public with { IsStatic = true, IsRef = true, IsReadonly = true })
            {
                DeclaringType = HandBuiltModel.Class("Program"),
            };
            fallback = Call(get, null, 1, effect);
        }

        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, Coalesce(fallback)),
            Return(Access(Ref(lease), IntegerField(structure))));

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.ReadonlyRef));

        Assert.Empty(diagnostics);
        if(sequenced)
        {
            Assert.Contains("scoped ref readonly Chit __e1 = ref System.Runtime.CompilerServices.Unsafe.NullRef<Chit>();", code, StringComparison.Ordinal);
            Assert.Contains("if (MistOwnership.PresentReadonlyPayload(in maybe) is { IsEmpty: false } __e2)", code, StringComparison.Ordinal);
            Assert.Contains("RunEffect();\n    __e1 = ref Get(Standard.Void.Instance);", code, StringComparison.Ordinal);
            Assert.Contains("ref readonly Chit lease = ref __e1;", code, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains("ref readonly Chit lease = ref (MistOwnership.PresentReadonlyPayload(in maybe) "
                + "is { IsEmpty: false } __e1 ? ref __e1[0] : ref other);", code, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AnOrdinaryStructKeepsItsWrittenReadonlyAlias()
    {
        var structure = HandBuiltModel.Struct("Counter");
        var lender = Ref(new LocalVariable("lender", structure));
        var lease = new LocalVariable("lease", structure) { IsRef = true, IsReadonly = true };
        var field = IntegerField(structure);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, lender), Write(lender, field), Return(Access(Ref(lease), field)));

        var (code, diagnostics) = Emit(body, LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Contains("ref readonly Counter lease = ref lender;\nlender.N = 2;\nreturn lease.N;", code, StringComparison.Ordinal);
    }

    [Fact]
    public void AFrozenStructLeaseUsesAValueInitializer()
    {
        var structure = Affine();
        var lease = Binding(structure);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, Ref(new LocalVariable("lender", structure))));

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Frozen));

        Assert.Empty(diagnostics);
        Assert.Equal("Chit lease = lender;\n", code);
    }

    [Theory]
    [InlineData(false, "new Chit()")]
    [InlineData(true, "Make()")]
    public void AComputedLenderBecomesAValueLocalEvenWithALaterAwait(bool call, string expected)
    {
        var structure = Affine();
        var lease = Binding(structure);
        Expression value = call ? Call(Static("Make", structure), null, 0)
            : new NewExpression(HandBuiltModel.Node(), structure, [], null, [], []);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, value), EmitAwait(), Return(Access(Ref(lease), IntegerField(structure))));

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Contains($"Chit lease = {expected};\nawait pending;", code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "local")]
    [InlineData(true, "local")]
    [InlineData(false, "switch")]
    [InlineData(false, "coalesce")]
    [InlineData(false, "mixed coalesce")]
    [InlineData(false, "assignment")]
    public void ALocationLeaseWithALaterAwaitIsRefusedAtTheDeclaration(bool promoted, string sourceKind)
    {
        var structure = Affine();
        var lease = Binding(structure);
        var lender = Ref(new LocalVariable("lender", structure));
        var source = sourceKind switch
        {
            "local" => (Expression)lender,
            "switch" => Select(Ref(new LocalVariable("first", model.Type("Boolean"))), lender, Ref(new LocalVariable("other", structure))),
            "coalesce" => Coalesce(lender),
            "mixed coalesce" => Coalesce(Call(Static("Make", structure), null, 0)),
            "assignment" => new AssignmentExpression(HandBuiltModel.Node(), lender, Call(Static("Make", structure), null, 0), structure),
            _ => throw new ArgumentOutOfRangeException(nameof(sourceKind)),
        };
        var declaration = new LocalDeclarationStatement(lease, source);
        var following = Static("Next", model.Type("Int32"));
        model.Model.TaskDrops.RecordDrop(following);
        var wait = promoted ? new ExpressionStatement(Call(following, null, 10)) : EmitAwait();
        var body = HandBuiltModel.Block(declaration, wait, Return(Access(Ref(lease), IntegerField(structure))));

        using var promotion = AsyncPromotion.Enter(model.Model);
        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        Assert.Contains(promoted ? "await Next();" : "await pending;", code, StringComparison.Ordinal);
        var refusal = Assert.Single(diagnostics);
        Assert.Equal("MIST0581", refusal.Number.Value);
        Assert.Equal(DiagnosticCategory.Bck, refusal.Descriptor.Category);
        Assert.Equal(3, Assert.IsType<SourceRange>(refusal.Location).Offset);
    }

    [Fact]
    public void AnAwaitAfterTheLastReadOfTheLeaseKeepsTheRefSpelling()
    {
        var structure = Affine();
        var lease = Binding(structure);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, Ref(new LocalVariable("lender", structure))),
            Write(Ref(lease), IntegerField(structure)), EmitAwait());

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Contains("ref Chit lease = ref lender;\nlease.N = 2;\nawait pending;", code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AForInitializerLeaseIsRefusedOnlyWhenTheLoopAwaitsAndReadsIt(bool awaits)
    {
        var structure = Affine();
        var lease = Binding(structure);
        var initializer = new LocalDeclarationStatement(lease, Ref(new LocalVariable("lender", structure)));
        Statement[] waits = awaits ? [EmitAwait()] : [];
        var loop = new ForStatement(initializer, null, null, HandBuiltModel.Block([.. waits, Write(Ref(lease), IntegerField(structure)), new BreakStatement()]));

        var (code, diagnostics) = Emit(HandBuiltModel.Block(loop), Tiers(lease, Holder.Borrowed));

        Assert.Equal(awaits ? ["MIST0581"] : [], diagnostics.Select(diagnostic => diagnostic.Number.Value));
        Assert.Equal(!awaits, code.Contains("ref Chit lease = ref lender;", StringComparison.Ordinal));
    }

    [Fact]
    public void AwaitBeforeTheDeclarationOrOutsideItsScopeKeepsTheRefSpelling()
    {
        var structure = Affine();
        var lease = Binding(structure);
        var declaration = new LocalDeclarationStatement(lease, Ref(new LocalVariable("lender", structure)));
        var inner = HandBuiltModel.Block(declaration, Write(Ref(lease), IntegerField(structure)));
        var nested = new Method("Nested", model.Type("Void"), [], new MemberModifiers { IsAsync = true }) { Body = HandBuiltModel.Block(EmitAwait()) };
        inner.Statements = [.. inner.Statements, new LocalFunctionStatement(nested, [])];
        var body = HandBuiltModel.Block(EmitAwait(), inner, EmitAwait());

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Contains("ref Chit lease = ref lender;", code, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAffineForInitializerHoldsARefWithinTheLoopScope()
    {
        var structure = Affine();
        var lease = Binding(structure);
        var initializer = new LocalDeclarationStatement(lease, Ref(new LocalVariable("lender", structure)));
        var loop = new ForStatement(initializer, null, null, HandBuiltModel.Block(Write(Ref(lease), IntegerField(structure)), new BreakStatement()));

        var (code, diagnostics) = Emit(HandBuiltModel.Block(loop), Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Contains("    ref Chit lease = ref lender;\n    for (;", code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AForInitializerLeaseHoldsTheFreshArmBesideALocationAndReleasesItOnce(bool conversion)
    {
        var structure = Linear();
        var lease = Binding(structure);
        var fresh = conversion ? Converted(structure) : (Expression)Call(Static("Make", structure), null, 0);
        var source = Select(Ref(new LocalVariable("first", model.Type("Boolean"))), Ref(new LocalVariable("lender", structure)), fresh);
        var loop = new ForStatement(new LocalDeclarationStatement(lease, source), null, null, HandBuiltModel.Block(new BreakStatement()));

        var (code, diagnostics) = Emit(HandBuiltModel.Block(loop), Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Contains("MistOwnership.Lent(ref __e", code, StringComparison.Ordinal);
        Assert.DoesNotContain("new Ticket[1]", code, StringComparison.Ordinal);
        Assert.DoesNotContain("lease.Drop()", code, StringComparison.Ordinal);
        Assert.Equal(2, code.Split(".Drop()").Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALeaseOfAFreshLinearValueLendsTheHeldTemporaryAndLeavesItsReleaseToIt(bool selected)
    {
        var structure = Linear();
        var lease = Binding(structure);
        var make = Static("Make", structure);
        Expression source = selected
            ? Select(Ref(new LocalVariable("first", model.Type("Boolean"))), Call(make, null, 0), Call(make, null, 1))
            : Call(make, null, 0);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(lease, source), Write(Ref(lease), IntegerField(structure)));

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Contains(selected
            ? "ref Ticket lease = ref (first is var __e5 && __e5 is true ? ref MistOwnership.Lent(ref __e1, Make(), ref __e2) "
                + ": ref (__e5 is var _ ? ref MistOwnership.Lent(ref __e3, Make(), ref __e4) : ref MistOwnership.NoMatchingLocation<Ticket>()));"
            : "ref Ticket lease = ref MistOwnership.Lent(ref __e1, Make(), ref __e2);", code, StringComparison.Ordinal);
        Assert.DoesNotContain("lease.Drop()", code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("an await, then a write")]
    [InlineData("a default arm")]
    public void AFreshLinearLeaseTheLoweringCannotHoldWhollyOwnsAndReleasesItsOwnValue(string shape)
    {
        var structure = Linear();
        var lease = Binding(structure);
        var field = IntegerField(structure);
        var make = Call(Static("Make", structure), null, 0);
        var first = Ref(new LocalVariable("first", model.Type("Boolean")));
        Expression source = shape switch
        {
            "an await, then a write" => make,
            "a default arm" => Select(first, make, new DefaultExpression(HandBuiltModel.Node(), structure)),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
        Statement[] after = shape == "an await, then a write" ? [EmitAwait(), Write(Ref(lease), field)] : [Write(Ref(lease), field)];
        var body = HandBuiltModel.Block([new LocalDeclarationStatement(lease, source), .. after]);

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Contains(source is SwitchExpression ? "Ticket lease = first switch" : "Ticket lease = ", code, StringComparison.Ordinal);
        Assert.DoesNotContain("ref Ticket lease", code, StringComparison.Ordinal);
        Assert.DoesNotContain("MistOwnership.Taken", code, StringComparison.Ordinal);
        Assert.Contains("lease.Drop()", code, StringComparison.Ordinal);
        Assert.Equal(2, code.Split(".Drop()").Length);
    }

    [Theory]
    [InlineData(false, "a conversion")]
    [InlineData(true, "a conversion")]
    [InlineData(false, "a conversion arm beside a call")]
    [InlineData(true, "a conversion arm beside a call")]
    [InlineData(false, "a conversion arm beside a location")]
    [InlineData(true, "a conversion arm beside a location")]
    public void AUserDeclaredConversionLentByLocationIsHeldAndReleasedOnce(bool argument, string shape)
    {
        var structure = Linear();
        var lease = Binding(structure);
        var first = Ref(new LocalVariable("first", model.Type("Boolean")));
        var converted = Converted(structure);
        Expression source = shape switch
        {
            "a conversion" => converted,
            "a conversion arm beside a call" => Select(first, Call(Static("Make", structure), null, 0), converted),
            "a conversion arm beside a location" => Select(first, Ref(new LocalVariable("lender", structure)), converted),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
        Statement statement = argument
            ? new ExpressionStatement(Call(Bump(structure), null, 0, source))
            : new LocalDeclarationStatement(lease, source);

        Statement[] body = argument ? [statement] : [statement, Write(Ref(lease), IntegerField(structure))];

        var (code, diagnostics) = Emit(HandBuiltModel.Block(body), Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Contains("MistOwnership.Lent(ref __e", code, StringComparison.Ordinal);
        Assert.DoesNotContain("new Ticket[1]", code, StringComparison.Ordinal);
        Assert.DoesNotContain("lease.Drop()", code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "switch", "ref Chit lease = ref (first is var __e1 && __e1 is true ? ref lender : ref (__e1 is var _ ? ref other : ref MistOwnership.NoMatchingLocation<Chit>()));\n")]
    [InlineData(true, "switch", "Bump(ref (first is var __e1 && __e1 is true ? ref lender : ref (__e1 is var _ ? ref other : ref MistOwnership.NoMatchingLocation<Chit>())));\n")]
    [InlineData(false, "assignment", "ref Chit lease = ref MistOwnership.Lent(ref lender, Make());\n")]
    [InlineData(true, "assignment", "Bump(ref MistOwnership.Lent(ref lender, Make()));\n")]
    public void AnIdentityCastLendsTheLocationItsOperandSelects(bool argument, string operand, string expected)
    {
        var structure = Affine();
        var lender = Ref(new LocalVariable("lender", structure));
        var selected = operand == "switch"
            ? (Expression)Select(Ref(new LocalVariable("first", model.Type("Boolean"))), lender, Ref(new LocalVariable("other", structure)))
            : new AssignmentExpression(HandBuiltModel.Node(), lender, Call(Static("Make", structure), null, 0), structure);
        var cast = new CastExpression(HandBuiltModel.Node(), selected, structure, [], structure);
        var lease = Binding(structure);
        Statement statement = argument
            ? new ExpressionStatement(Call(Bump(structure), null, 0, cast))
            : new LocalDeclarationStatement(lease, cast);

        var (code, diagnostics) = Emit(HandBuiltModel.Block(statement), Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Equal(expected, code);
    }

    [Theory]
    [InlineData(false, "switch")]
    [InlineData(true, "switch")]
    [InlineData(false, "coalesce")]
    [InlineData(true, "coalesce")]
    public void AnIdentityCastOverAHoistedSelectionLendsTheLocationTheUncastSelectionLends(bool argument, string operand)
    {
        var structure = Affine();
        var unit = new StructType("Void", "Standard", null, null, null) { Assembly = model.Model.AddStandardAssembly() };
        var effect = Call(Static("RunEffect", unit), null, 0);
        var made = Call(Static("Make", structure, new Parameter("unit", unit)), null, 1, effect);
        var lender = Ref(new LocalVariable("lender", structure));
        var selected = operand == "switch"
            ? (Expression)Select(Ref(new LocalVariable("first", model.Type("Boolean"))), lender, made)
            : Coalesce(made);
        var lease = Binding(structure);

        string emitted(Expression source)
        {
            Statement statement = argument
                ? new ExpressionStatement(Call(Bump(structure), null, 0, source))
                : new LocalDeclarationStatement(lease, source);
            var (code, diagnostics) = Emit(HandBuiltModel.Block(statement), Tiers(lease, Holder.Borrowed));
            Assert.Empty(diagnostics);
            return code;
        }

        var uncast = emitted(selected);
        var cast = emitted(new CastExpression(HandBuiltModel.Node(), selected, structure, [], structure));

        Assert.Contains(operand == "switch" ? "= ref lender;" : "= ref __e", uncast, StringComparison.Ordinal);
        Assert.Equal(uncast, cast);
    }

    [Theory]
    [InlineData(false, "ref Chit lease = ref (MistOwnership.PresentPayload(ref box) is { IsEmpty: false } __e1 ? ref __e1[0].Inner : ref fallback);\n")]
    [InlineData(true, "Bump(ref (MistOwnership.PresentPayload(ref box) is { IsEmpty: false } __e1 ? ref __e1[0].Inner : ref fallback));\n")]
    public void AConditionalFieldAccessOfAnOptionalStructLendsTheFieldInPlace(bool argument, string expected)
    {
        var structure = Affine();
        var box = HandBuiltModel.Struct("Box");
        var inner = new Field("Inner", structure, default, Public) { DeclaringType = box };
        var receiver = Ref(new LocalVariable("box", new UnionType([box, model.Type("Void")])));
        var conditional = new MemberAccessExpression(HandBuiltModel.Node(), receiver, inner.Name, new UnionType([structure, model.Type("Void")]),
            isConditional: true, member: new FieldResult(inner, box, []));
        var source = new CoalesceExpression(HandBuiltModel.Node(), conditional, Ref(new LocalVariable("fallback", structure)), structure);
        var lease = Binding(structure);
        Statement statement = argument
            ? new ExpressionStatement(Call(Bump(structure), null, 0, source))
            : new LocalDeclarationStatement(lease, source);

        var (code, diagnostics) = Emit(HandBuiltModel.Block(statement), Tiers(lease, Holder.Borrowed));

        Assert.Empty(diagnostics);
        Assert.Equal(expected, code);
    }

    [Theory]
    [InlineData("read in the condition, await in the branch", false)]
    [InlineData("read then await in the branch", false)]
    [InlineData("await then read in the branch", true)]
    [InlineData("read after a branch that awaits", true)]
    [InlineData("discarded task, then read", false)]
    [InlineData("task local, then read", false)]
    [InlineData("nested task local, then read", true)]
    [InlineData("nested discarded task, then read", true)]
    [InlineData("loop that reads, then awaits", true)]
    [InlineData("read after an else branch that awaits", true)]
    [InlineData("await then read in the else branch", true)]
    [InlineData("await, then a discarded task that reads", true)]
    [InlineData("await, then a task local that reads", true)]
    [InlineData("discarded lift lending the lease", true)]
    [InlineData("task local lift lending the lease", true)]
    [InlineData("nested discarded lift lending the lease", true)]
    public void ALocationLeaseIsRefusedOnlyWhenARunAfterAnAwaitReadsIt(string shape, bool refused)
    {
        var structure = Affine();
        var lease = Binding(structure);
        var field = IntegerField(structure);
        var task = new LifetimeFragments().Task;
        var ready = Ref(new LocalVariable("ready", model.Type("Boolean")));
        var condition = Call(Static("Positive", model.Type("Boolean"), new Parameter("n", field.Type)), null, 0, Access(Ref(lease), field));
        var discarded = new ExpressionStatement(Call(Static("Log", task), null, 0));
        var local = new LocalDeclarationStatement(new LocalVariable("ticking", task), Call(Static("Tick", task), null, 0));
        var reading = Call(Static("Log", task, new Parameter("n", field.Type)), null, 0, Access(Ref(lease), field));
        var lift = new AsyncExpression(HandBuiltModel.Node(), Call(Bump(structure), null, 0, Ref(lease)), task, isLift: true);
        Statement[] after = shape switch
        {
            "read after an else branch that awaits" => [new IfStatement(ready, HandBuiltModel.Block(), HandBuiltModel.Block(EmitAwait())), Write(Ref(lease), field)],
            "await then read in the else branch" => [new IfStatement(ready, HandBuiltModel.Block(), HandBuiltModel.Block(EmitAwait(), Write(Ref(lease), field)))],
            "await, then a discarded task that reads" => [EmitAwait(), new ExpressionStatement(reading)],
            "await, then a task local that reads" => [EmitAwait(), new LocalDeclarationStatement(new LocalVariable("ticking", task), reading)],
            "discarded lift lending the lease" => [new ExpressionStatement(lift)],
            "task local lift lending the lease" => [new LocalDeclarationStatement(new LocalVariable("ticking", task), lift)],
            "nested discarded lift lending the lease" => [HandBuiltModel.Block(new ExpressionStatement(lift))],
            "read in the condition, await in the branch" => [new IfStatement(condition, HandBuiltModel.Block(EmitAwait()), null)],
            "read then await in the branch" => [new IfStatement(Ref(new LocalVariable("ready", model.Type("Boolean"))),
                HandBuiltModel.Block(Write(Ref(lease), field), EmitAwait()), null)],
            "await then read in the branch" => [new IfStatement(Ref(new LocalVariable("ready", model.Type("Boolean"))),
                HandBuiltModel.Block(EmitAwait(), Write(Ref(lease), field)), null)],
            "read after a branch that awaits" => [new IfStatement(Ref(new LocalVariable("ready", model.Type("Boolean"))),
                HandBuiltModel.Block(EmitAwait()), null), Write(Ref(lease), field)],
            "discarded task, then read" => [discarded, Write(Ref(lease), field)],
            "task local, then read" => [local, Write(Ref(lease), field)],
            "nested task local, then read" => [HandBuiltModel.Block(local), Write(Ref(lease), field)],
            "nested discarded task, then read" => [HandBuiltModel.Block(discarded), Write(Ref(lease), field)],
            "loop that reads, then awaits" => [new WhileStatement(Ref(new LocalVariable("ready", model.Type("Boolean"))),
                HandBuiltModel.Block(Write(Ref(lease), field), EmitAwait(), new BreakStatement()))],
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
        var body = HandBuiltModel.Block([new LocalDeclarationStatement(lease, Ref(new LocalVariable("lender", structure))), .. after]);

        var (code, diagnostics) = Emit(body, Tiers(lease, Holder.Borrowed));

        Assert.Equal(refused ? ["MIST0581"] : [], diagnostics.Select(diagnostic => diagnostic.Number.Value));
        Assert.Equal(!refused, code.Contains("ref Chit lease = ref lender;", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AForInitializerLeaseReadInTheLoopHeaderIsRefusedWhenOnlyTheBodyAwaits(bool iterator)
    {
        var structure = Affine();
        var lease = Binding(structure);
        var field = IntegerField(structure);
        var initializer = new LocalDeclarationStatement(lease, Ref(new LocalVariable("lender", structure)));
        var read = Call(Static("Positive", model.Type("Boolean"), new Parameter("n", field.Type)), null, 0, Access(Ref(lease), field));
        var loop = new ForStatement(initializer, iterator ? null : read, iterator ? read : null, HandBuiltModel.Block(EmitAwait(), new BreakStatement()));

        var (code, diagnostics) = Emit(HandBuiltModel.Block(loop), Tiers(lease, Holder.Borrowed));

        Assert.Equal(["MIST0581"], diagnostics.Select(diagnostic => diagnostic.Number.Value));
        Assert.DoesNotContain("ref Chit lease = ref lender;", code, StringComparison.Ordinal);
    }

    private static (string Code, IReadOnlyList<Diagnostic> Diagnostics) Emit(Block body, LocalTiers tiers)
    {
        using var lifetime = LifetimeLowering.Enter(body, tiers: tiers);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitBlock(body, writer, diagnostics);
        return (writer.ToString().ReplaceLineEndings("\n"), diagnostics.ToImmutableArray());
    }

    private static Method Bump(IMistType type)
    {
        return Static("Bump", HandBuiltModel.Struct("Void"), new Parameter("c", type, new ParameterModifier(false, false, OwnershipKind.Borrowed)));
    }

    private static SwitchExpression Select(Expression selector, Expression left, Expression right)
    {
        var node = HandBuiltModel.Node();
        var boolean = selector.Type;
        return new SwitchExpression(node, selector,
        [
            new SwitchArm(node, new ComparisonPattern(node, boolean, ComparisonKind.Equal, HandBuiltModel.Literal(boolean, true)), null, left),
            new SwitchArm(node, new CatchAllPattern(node, boolean, null), null, right),
        ], left.Type);
    }

    private CoalesceExpression Coalesce(Expression fallback)
    {
        var optional = new UnionType([fallback.Type, model.Type("Void")]);
        return new CoalesceExpression(HandBuiltModel.Node(), Ref(new LocalVariable("maybe", optional)), fallback, fallback.Type);
    }

    private CastExpression Converted(StructType structure)
    {
        var integer = model.Type("Int32");
        var conversion = new CastOperator(structure, new Parameter("n", integer), false, Public with { IsStatic = true }) { DeclaringType = structure };
        return new CastExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(integer, 6L), structure,
            [new ConversionFunction(conversion, integer, structure)], structure);
    }

    private StructType Linear()
    {
        var structure = (StructType)LendingConventionTests.Type("linear struct");
        structure.MethodsList.Add(new Method("Drop", model.Type("Void"), [], Public) { DeclaringType = structure });
        return structure;
    }

    private static StructType Affine()
    {
        return (StructType)LendingConventionTests.Type("affine struct");
    }

    private static LocalVariable Binding(IMistType type)
    {
        return new LocalVariable("lease", type) { InfersOwnership = true, DeclarationNode = HandBuiltModel.Node(3) };
    }

    private LocalTiers Tiers(LocalVariable lease, Holder holder)
    {
        return new LocalTiers(asked => ReferenceEquals(asked, lease) ? holder : null, _ => null, model.Model.Clones);
    }

    private static Method Static(string name, IMistType type, params Parameter[] parameters)
    {
        return new Method(name, type, [.. parameters], Public with { IsStatic = true }) { DeclaringType = HandBuiltModel.Class("Program") };
    }

    private Field IntegerField(StructType owner)
    {
        return new Field("N", model.Type("Int32"), default, Public) { DeclaringType = owner };
    }

    private static MemberAccessExpression Access(Expression receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, field.DeclaringType!, []));
    }

    private static ExpressionStatement Write(Expression target, Field field)
    {
        return new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), Access(target, field), HandBuiltModel.Literal(field.Type, 2L), field.Type));
    }

    private static ExpressionStatement EmitAwait()
    {
        var task = (ConstructedType)new LifetimeFragments().Task;
        var pending = Ref(new LocalVariable("pending", task));
        var drop = ((MemberType)task.Definition).MethodsList.Single(method => method.Name == "Drop");
        return new ExpressionStatement(Call(drop, pending, 10));
    }
}