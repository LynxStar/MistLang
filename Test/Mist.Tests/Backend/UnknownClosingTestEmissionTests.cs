using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.Semantics;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnknownClosingTestEmissionTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType held = HandBuiltModel.Class("Base");
    private readonly ClassType pair = UnknownViewDecisionTests.Generic("Pair<,>", null, "A", "B");

    private ConstructedType Asked => new(pair, [UnknownType.Instance, model.Type("String")]);

    [Fact]
    public void ATest_AsksTheObjectWhetherItIsAClosingThatFits()
    {
        Assert.Equal(
            "(held is object __e1 && MistǀUnknownClosing.Is(__e1, typeof(Probe.Pair<object, string>)))",
            Emit(Test(new TypeTestPattern(HandBuiltModel.Node(), Asked, null))));
    }

    [Fact]
    public void ABinding_IsReadThroughTheClosingsOwnSpelling()
    {
        Assert.Equal(
            "(held is object __e1 && MistǀUnknownClosing.Is(__e1, typeof(Probe.Pair<object, string>)) && (dynamic)__e1 is var source)",
            Emit(Test(new TypeTestPattern(HandBuiltModel.Node(), Asked, new LocalVariable("source", Asked)))));
    }

    [Fact]
    public void ANegatedTest_KeepsTheQuestionInsideTheNegation()
    {
        var test = new TypeTestPattern(HandBuiltModel.Node(), Asked, null);
        var actual = Emit(Test(new NegatedPattern(HandBuiltModel.Node(), held, test)));

        Assert.Contains("!((__e1 is object __e2 && MistǀUnknownClosing.Is(__e2, typeof(Probe.Pair<object, string>))))", actual, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAs_AnswersVoidWhereTheTestWouldNotPass()
    {
        var narrowed = new AsExpression(HandBuiltModel.Node(), Held(), Asked, AsConversionKind.Narrowing, null, SizedSequenceTypes.OptionalOf(Asked));

        Assert.Equal(
            "(held is object __as0 && MistǀUnknownClosing.Is(__as0, typeof(Probe.Pair<object, string>)) ? (dynamic)__as0 : default(dynamic?))",
            Emit(narrowed));
    }

    [Fact]
    public void AClosingWithoutUnknown_KeepsItsOwnPattern()
    {
        var known = new ConstructedType(pair, [model.Type("Int32"), model.Type("String")]);

        Assert.Null(UnknownClosings.Of(known));
        Assert.Null(UnknownClosings.Of(UnknownType.Instance));
        Assert.Equal("held is Probe.Pair<int, string> source", Emit(Test(new TypeTestPattern(HandBuiltModel.Node(), known, new LocalVariable("source", known)))));
    }

    [Fact]
    public void AnUnknownDependentSlotAlone_IsLeftToTheNominalBase()
    {
        var ring = UnknownViewDecisionTests.Generic("Ring<>", null, "N");
        ring.TypeParametersList[0].IsDependent = true;
        ring.TypeParametersList[0].Domain = model.Type("Int32");

        Assert.Null(UnknownClosings.Of(new ConstructedType(ring, [UnknownType.Instance])));
        Assert.NotNull(UnknownClosings.Of(Asked));
    }

    [Fact]
    public void ALiteralSlotBesideUnknown_IsComparedAsABooleanSoTheBindingIsAssigned()
    {
        var (cell, slot) = Cell();
        var asked = new ConstructedType(cell, [UnknownType.Instance, new LiftedType(model.Type("Int32"), 3L)]);
        using var routes = SlotRoutes.Enter([slot]);

        Assert.Equal(
            "(held is object __e1 && MistǀUnknownClosing.Is(__e1, typeof(Probe.Cell<object>)) && (bool)(((dynamic)__e1).__N == 3) && (dynamic)__e1 is var source)",
            Emit(Test(new TypeTestPattern(HandBuiltModel.Node(), asked, new LocalVariable("source", asked)))));
    }

    [Fact]
    public void AnInstanceHoldingItsRoutedSlotOpen_IsAskedAboutForEveryLiteral()
    {
        var (cell, slot) = Cell();
        var integer = model.Type("Int32");
        _ = model.Model.RegisterType(cell);
        _ = model.Interner.GetOrCreateUnionType([model.Interner.GetOrCreateConstructedType(cell, [.. cell.TypeParametersList]), model.Type("String")]);
        _ = model.Interner.GetOrCreateConstructedType(cell, [integer, new LiftedType(integer, 3L)]);
        using var routes = SlotRoutes.Enter([slot]);
        using var specialization = UnionSpecialization.Enter(model.Model, new DiagnosticBag());
        var instance = Assert.Single(UnionSpecialization.InstancesOf(cell));

        Assert.Equal(
            $"MistǀUnknownClosing.Is(held, typeof(Probe.{UnionSpecialization.Name(instance)}))",
            UnknownClosings.Test(new ConstructedType(cell, [UnknownType.Instance, new LiftedType(integer, 3L)]), "held"));
    }

    [Fact]
    public void AMemberPatternJoinedToATest_ReadsTheMemberAtItsDeclaredType()
    {
        var joined = new ConjunctionPattern(HandBuiltModel.Node(), Asked, [new TypeTestPattern(HandBuiltModel.Node(), Asked, null), Members()]);

        Assert.Equal(
            "(held is object __e1 and var __e2 && MistǀUnknownClosing.Is(__e1, typeof(Probe.Pair<object, string>)) && (dynamic)__e2 is not null and var __e3 && (int)((dynamic)__e3).Count is var count)",
            Emit(Test(joined)));
    }

    [Fact]
    public void AMemberPatternNamingADependentParameter_ReadsTheSlotTheObjectStores()
    {
        var (cell, slot) = Cell();
        var asked = new ConstructedType(cell, [UnknownType.Instance, new UnknownValueType(model.Type("Int32"))]);
        var read = new CatchAllPattern(HandBuiltModel.Node(), model.Type("Int32"), new LocalVariable("count", model.Type("Int32")));
        var members = new PropertyPattern(HandBuiltModel.Node(), asked, [new PropertySubpattern(HandBuiltModel.Node(), "N", read, read.NarrowedType, new TypeResult(slot, []))]);
        var joined = new ConjunctionPattern(HandBuiltModel.Node(), asked, [new TypeTestPattern(HandBuiltModel.Node(), asked, null), members]);
        using var routes = SlotRoutes.Enter([slot]);

        Assert.EndsWith("&& (int)((dynamic)__e3).__N is var count)", Emit(Test(joined)), StringComparison.Ordinal);
        Assert.EndsWith("&& (int)((dynamic)__e1).__N is var count)", Emit(Test(members)), StringComparison.Ordinal);
    }

    [Fact]
    public void AMemberPatternJoinedToATestUnderANegation_IsComposedOutsideThePattern()
    {
        var joined = new ConjunctionPattern(HandBuiltModel.Node(), Asked, [new TypeTestPattern(HandBuiltModel.Node(), Asked, null), Members()]);
        var actual = Emit(Test(new NegatedPattern(HandBuiltModel.Node(), held, joined)));

        Assert.True(BooleanPatternConditions.ContainsCondition(Members()));
        Assert.Contains("(int)((dynamic)__e3).Count is", actual, StringComparison.Ordinal);
        Assert.DoesNotContain("{ Count", actual, StringComparison.Ordinal);
    }

    [Fact]
    public void ABindingJoinedToATest_KeepsTheClosingsOwnSpelling()
    {
        var joined = new ConjunctionPattern(HandBuiltModel.Node(), Asked,
            [new TypeTestPattern(HandBuiltModel.Node(), Asked, null), new CatchAllPattern(HandBuiltModel.Node(), Asked, new LocalVariable("source", Asked))]);

        Assert.EndsWith("&& (dynamic)__e2 is var source)", Emit(Test(joined)), StringComparison.Ordinal);
    }

    [Fact]
    public void ARefinementOfAClosing_IsReadThroughTheClosingsOwnSpelling()
    {
        var refined = HandBuiltModel.Refined(Asked, "Counted");
        var test = new TypeTestPattern(HandBuiltModel.Node(), refined, new LocalVariable("source", refined), refinement: Members());

        Assert.EndsWith("(int)((dynamic)__e2).Count is var count && (dynamic)__e1 is var source)", Emit(Test(test)), StringComparison.Ordinal);
    }

    [Fact]
    public void ABindingOfAStruct_HoldsACopyOfTheBoxTheTestAsked()
    {
        var asked = Slip();

        Assert.Equal(
            $"(held is object __e1 && MistǀUnknownClosing.Is(__e1, typeof(Probe.Slip<object>)) && {Copied("__e1")} is var source)",
            Emit(Test(new TypeTestPattern(HandBuiltModel.Node(), asked, new LocalVariable("source", asked)))));
    }

    [Fact]
    public void ABindingOfAStructJoinedToATest_HoldsACopyOfTheBoxTheTestAsked()
    {
        var asked = Slip();
        var joined = new ConjunctionPattern(HandBuiltModel.Node(), asked,
            [new TypeTestPattern(HandBuiltModel.Node(), asked, null), new CatchAllPattern(HandBuiltModel.Node(), asked, new LocalVariable("source", asked))]);

        Assert.EndsWith($"&& {Copied("__e2")} is var source)", Emit(Test(joined)), StringComparison.Ordinal);
    }

    [Fact]
    public void AnAsToAStruct_AnswersACopyOfTheBoxTheTestAsked()
    {
        var asked = Slip();
        var narrowed = new AsExpression(HandBuiltModel.Node(), Held(), asked, AsConversionKind.Narrowing, null, SizedSequenceTypes.OptionalOf(asked));

        Assert.Contains($" ? {Copied("__as0")} : ", Emit(narrowed), StringComparison.Ordinal);
    }

    [Fact]
    public void AViewedStruct_IsCopiedWhereItEntersAPlace()
    {
        var asked = Slip();
        var source = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("source", asked));
        var place = new LocalVariable("place", asked);

        Assert.Contains($"place = {Copied("source")};", Emit(new LocalDeclarationStatement(place, source)), StringComparison.Ordinal);
        Assert.Equal($"place = {Copied("source")}", Emit(new AssignmentExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), place), source, asked)));
        Assert.Equal($"{Copied("source")} is var place", Emit(new IsPatternExpression(HandBuiltModel.Node(), source, new CatchAllPattern(HandBuiltModel.Node(), asked, place), model.Type("Boolean"))));
    }

    [Fact]
    public void AViewedStruct_IsNotCopiedWhereItsMemberIsReadOrWritten()
    {
        var asked = Slip();
        var integer = model.Type("Int32");
        var count = new Field("Count", integer, default, default);
        var source = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("source", asked));
        var member = new MemberAccessExpression(HandBuiltModel.Node(), source, count.Name, integer, member: new FieldResult(count, asked, []));

        Assert.DoesNotContain("GetObjectValue", Emit(member), StringComparison.Ordinal);
        Assert.Equal("source.Count = 9", Emit(new AssignmentExpression(HandBuiltModel.Node(), member, HandBuiltModel.Literal(integer, 9L), integer)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABindingReencodedFromAStruct_IsCopiedWhereItEntersAPlaceOnlyIfTheValueTestedIsABox(bool boxed)
    {
        var cell = HandBuiltModel.Struct("Cell<,>");
        cell.TypeParametersList.Add(new TypeParameter("T", 0, cell.Scope, cell));
        var slot = new TypeParameter("N", 1, cell.Scope, cell) { IsDependent = true, Domain = model.Type("Int32") };
        cell.TypeParametersList.Add(slot);
        var sized = new ConstructedType(cell, [UnknownType.Instance, new LiftedType(model.Type("Int32"), 3L)]);
        var asked = new ConstructedType(cell, [sized, new UnknownValueType(model.Type("Int32"))]);
        var source = new LocalVariable("source", asked);
        var subject = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", boxed ? SizedSequenceTypes.OptionalOf(asked) : held));
        using var routes = SlotRoutes.Enter([slot]);

        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var test = new IsPatternExpression(HandBuiltModel.Node(), subject, new TypeTestPattern(HandBuiltModel.Node(), asked, source), model.Type("Boolean"));
        BodyEmitter.EmitBlock(HandBuiltModel.Block(
            new LocalDeclarationStatement(new LocalVariable("fits", model.Type("Boolean")), test),
            new LocalDeclarationStatement(new LocalVariable("place", asked), new LocalReferenceExpression(HandBuiltModel.Node(), source))), writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains($".{SlotAnchors.Reencode}<", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains($"place = {(boxed ? Copied("source") : "source")};", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AViewedClass_IsSharedWhereItEntersAPlace()
    {
        var source = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("source", Asked));

        Assert.Contains("place = source;", Emit(new LocalDeclarationStatement(new LocalVariable("place", Asked), source)), StringComparison.Ordinal);
    }

    private static string Copied(string read)
    {
        return $"((dynamic)System.Runtime.CompilerServices.RuntimeHelpers.GetObjectValue((object){read}))";
    }

    private static ConstructedType Slip()
    {
        var slip = HandBuiltModel.Struct("Slip<>");
        slip.TypeParametersList.Add(new TypeParameter("T", 0, slip.Scope, slip));
        return new ConstructedType(slip, [UnknownType.Instance]);
    }

    private (ClassType Cell, TypeParameter Slot) Cell()
    {
        var cell = UnknownViewDecisionTests.Generic("Cell<,>", null, "T");
        var slot = new TypeParameter("N", 1, cell.Scope, cell) { IsDependent = true, Domain = model.Type("Int32") };
        cell.TypeParametersList.Add(slot);
        return (cell, slot);
    }

    private PropertyPattern Members()
    {
        var count = new Field("Count", model.Type("Int32"), default, default);
        var read = new CatchAllPattern(HandBuiltModel.Node(), count.Type, new LocalVariable("count", count.Type));
        return new PropertyPattern(HandBuiltModel.Node(), Asked, [new PropertySubpattern(HandBuiltModel.Node(), count.Name, read, count.Type, new FieldResult(count, pair, []))]);
    }

    private LocalReferenceExpression Held()
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", held));
    }

    private IsPatternExpression Test(Pattern pattern)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), Held(), pattern, model.Type("Boolean"));
    }

    private static string Emit(Statement statement)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitBlock(HandBuiltModel.Block(statement), writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private static string Emit(Expression expression)
    {
        BodyEmitter.ResetTemporaries();
        var diagnostics = new DiagnosticBag();
        var result = BodyEmitter.Render(expression, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return result;
    }
}