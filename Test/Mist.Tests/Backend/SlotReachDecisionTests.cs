using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class SlotReachDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType ring;
    private readonly TypeParameter capacity;

    public SlotReachDecisionTests()
    {
        ring = (ClassType)HandBuiltSlots.Generic(new ClassType("Ring<>", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode()), "Capacity", slots.Int);
        TypeParameterDomainResolver.ProjectValues(ring);
        capacity = ring.TypeParametersList[0];
    }

    [Fact]
    public void AnOwnerIsTheDeclaringMethodTheDeclaringTypeOrTheExtensionBlockWithItsReceiver()
    {
        var scope = new ExtensionScope(null);
        var block = new ExtensionBlock("self", "Probe", scope, null);
        var t = new TypeParameter("T", 0, scope, null);
        block.TypeParametersList.Add(t);
        block.ResolvedReceiverType = slots.Closed(ring, t);
        var same = new Method("Same", slots.Int, [], default) { Scope = new Scope(null) };
        var u = new TypeParameter("U", 0, new Scope(null), null) { DeclaringMethod = same };

        Assert.Equal("Ring", SlotReach.Owner(capacity));
        Assert.Equal("Same", SlotReach.Owner(u));
        Assert.Equal("extension(Ring<T> self)", SlotReach.Owner(t));
    }

    [Fact]
    public void AReadOutsideAnyReachIsTheHiddenName()
    {
        using var routes = SlotRoutes.Enter([capacity]);

        Assert.Equal("__Capacity", SlotReach.Read(capacity));
        Assert.Equal("__Capacity", DependentCarrierNames.ValueRead(capacity));
    }

    [Fact]
    public void AnOperatorReachReadsTheSlotFromTheFirstOperandThatCarriesIt()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        var closing = slots.Closed(ring, capacity);
        var plus = Operator(new Parameter("k", slots.Int), new Parameter("a", closing), new Parameter("b", closing));
        var sized = Operator(new Parameter("a", slots.ArrayOf(capacity)), new Parameter("b", closing));

        using(SlotReach.OfOperator(plus))
        {
            Assert.Equal("a.__Capacity", SlotReach.Read(capacity));
        }

        using(SlotReach.OfOperator(sized))
        {
            Assert.Equal("a.Length", SlotReach.Read(capacity));
        }

        Assert.Equal("__Capacity", SlotReach.Read(capacity));
    }

    [Fact]
    public void AConversionWithNoCarryingOperandTakesNoReachAndItsReadIsTheHiddenParameter()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        var from = new CastOperator(slots.Closed(ring, capacity), new Parameter("v", slots.Int), isImplicit: true, new MemberModifiers { IsStatic = true }) { DeclaringType = ring };

        Assert.True(OperatorMethods.Applies(from));
        Assert.Equal("__Capacity", SlotReach.Read(capacity));
    }

    [Fact]
    public void AnOperandThatCarriesTheSlotKeepsTheOperatorWhereADerivedStructClosesIt()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        var into = new CastOperator(slots.Int, new Parameter("a", slots.Closed(ring, capacity)), isImplicit: false, new MemberModifiers { IsStatic = true }) { DeclaringType = ring };
        using var absorbed = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([capacity], [slots.Literal(3)]));

        Assert.False(OperatorMethods.Applies(into));
    }

    [Fact]
    public void ATypeNestedInTheDeclaringTypeCarriesItsSlotsAndReadsThemAsItsOwn()
    {
        var inner = (ClassType)HandBuiltSlots.Generic(new ClassType("Inner<>", "Probe", new Scope(ring.Scope), ring, new BodyTypeTypeDeclarationNode()), "M", slots.Int);
        var m = inner.TypeParametersList[0];
        using var routes = SlotRoutes.Enter([capacity, m]);

        Assert.Equal([capacity, m], SlotRoutes.ValueRouted(inner));
        Assert.Equal("__M", SlotReach.Read(m));
        Assert.Equal("__Capacity", SlotReach.Read(capacity));
        Assert.Same(capacity, SlotRoutes.Argument(inner, capacity));
        Assert.Same(m, SlotRoutes.Argument(inner, m));
        var five = slots.Literal(5);
        var two = slots.Literal(2);
        var closing = new ConstructedType(inner, [two], slots.Closed(ring, five));
        Assert.Same(five, SlotRoutes.Argument(closing, capacity));
        Assert.Same(two, SlotRoutes.Argument(closing, m));
        Assert.Null(SlotRoutes.Argument(slots.Closed(ring, five), m));
    }

    [Fact]
    public void AnAttributeArgumentReachRefusesEverySlot()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        var diagnostics = new DiagnosticBag();
        using var emission = EmissionDiagnostics.Enter(diagnostics, new BodyTypeTypeDeclarationNode());

        using(SlotReach.OfAttributeArgument())
        {
            Assert.Equal("default", SlotReach.Read(capacity));
        }

        var refusal = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal("MIST0499", refusal.Number.Value);
        Assert.Contains("cannot be read in an attribute argument, which is a constant", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ACopyRefusesAValueItsTypeArgumentCapturedWhereTheCopyCannotReadIt()
    {
        var holder = HandBuiltModel.Class("Hold<>");
        holder.TypeParametersList.Add(new TypeParameter("T", 0, holder.Scope, holder));
        var config = HandBuiltModel.Class("Cfg");
        config.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        var size = new Field("Size", slots.Int, default, new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true }) { DeclaringType = config };
        var local = slots.Capture(new LocalVariable("n", slots.Int));
        var shared = new SlotCapture("Size", slots.Int, slots.Int, new FieldReferenceExpression(HandBuiltModel.Node(), size, slots.Int), 9);
        using var routes = SlotRoutes.Enter([capacity]);
        var diagnostics = new DiagnosticBag();
        using var emission = EmissionDiagnostics.Enter(diagnostics, new BodyTypeTypeDeclarationNode());

        Assert.Equal("n", ReadInCopy(null, local));
        Assert.Equal("Cfg.Size", ReadInCopy(slots.Closed(holder, slots.Closed(ring, shared.Value)), shared));
        Assert.Empty(diagnostics.ToImmutableArray());

        Assert.Equal("default", ReadInCopy(slots.Closed(holder, slots.Closed(ring, local.Value)), local));
        var refusal = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal("MIST0499", refusal.Number.Value);
        Assert.Contains("'Capacity' of 'Ring' cannot be read in the copy of 'Hold'", refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "__c1")]
    [InlineData(true, "default")]
    public void ACopyKeepsNoLocalForAValueItsTypeArgumentCapturedOutsideIt(bool copied, string read)
    {
        var holder = HandBuiltModel.Class("Hold<>");
        holder.TypeParametersList.Add(new TypeParameter("T", 0, holder.Scope, holder));
        var closed = slots.Closed(ring, slots.Capture(new LocalVariable("n", slots.Int)).Value);
        using var routes = SlotRoutes.Enter([capacity]);
        using var reach = copied ? SlotReach.OfSpecialized(slots.Closed(holder, closed)).Reach : null;
        BodyEmitter.ResetTemporaries();
        using var locals = BodyEmitter.EnterCaptureLocals(HandBuiltModel.Block(new ExpressionStatement(new DefaultExpression(HandBuiltModel.Node(), closed))));

        Assert.Equal([read], BodyEmitter.FactorySlots(closed, null));
    }

    [Fact]
    public void ARestatedDefaultReachReadsTheImplementingClosingsValue()
    {
        var sized = (AbstractType)HandBuiltSlots.Generic(new AbstractType("ISized<>", "Probe", new Scope(null), null, null), "N", slots.Int);
        var n = sized.TypeParametersList[0];
        var twice = new Method("Twice", slots.Int, [], default) { DeclaringType = sized };
        var flex = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Flex<>"), "M", slots.Int);
        using var routes = SlotRoutes.Enter([n, flex.TypeParametersList[0]]);

        using(SlotReach.OfRestated(twice, [slots.Closed(sized, slots.Literal(8))], new DiagnosticBag()))
        {
            Assert.Equal("8", SlotReach.Read(n));
        }

        using(SlotReach.OfRestated(twice, [slots.Closed(sized, flex.TypeParametersList[0])], new DiagnosticBag()))
        {
            Assert.Equal("__M", SlotReach.Read(n));
        }
    }

    [Theory]
    [InlineData("", "() => 0")]
    [InlineData("factory", "__construct_R_0")]
    [InlineData("default lambda", "__default_T switch { var __default_Tǀheld => () => __default_Tǀheld }")]
    [InlineData("default factory lambda", "(__default_T, __construct_R_0) switch { var (__default_Tǀheld, __construct_R_0ǀheld) => () => __default_Tǀheld + __construct_R_0ǀheld }")]
    public void AStructMemberOutsideABodyCopiesOutOnlyTheHiddenFieldsItsLambdaReads(string reads, string expected)
    {
        var owner = new StructType("Kept<,>", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode());
        var defaulted = new TypeParameter("T", 0, owner.Scope, owner);
        defaulted.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Default));
        var made = new TypeParameter("R", 1, owner.Scope, owner);
        made.ConstraintsList.Add(new ConstructorConstraint([slots.Int]));
        owner.TypeParametersList.AddRange([defaulted, made]);

        var written = SlotReach.HeldOutside(owner, () => reads switch
        {
            "" => "() => 0",
            "factory" => factory(),
            "default lambda" => $"() => {BodyEmitter.ReadDefault(defaulted)}",
            _ => $"() => {BodyEmitter.ReadDefault(defaulted)} + {factory()}",
        });

        Assert.Equal(expected, written);

        string factory()
        {
            return BodyEmitter.ReadFactory(ConstructorWitnesses.Of([made])[0]);
        }
    }

    private static string? ReadInCopy(ConstructedType? copy, SlotCapture capture)
    {
        using var reach = copy is null ? null : SlotReach.OfSpecialized(copy).Reach;
        return BodyEmitter.SlotValue(capture.Value, new DiagnosticBag());
    }

    private Operator Operator(params Parameter[] parameters)
    {
        return new Operator(OperatorKind.Plus, slots.Int, [.. parameters], new MemberModifiers { IsStatic = true }) { DeclaringType = ring };
    }
}