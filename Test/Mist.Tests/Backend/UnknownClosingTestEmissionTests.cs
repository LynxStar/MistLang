using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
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

        Assert.Null(UnknownClosings.Of(new ConstructedType(ring, [UnknownType.Instance])));
        Assert.NotNull(UnknownClosings.Of(Asked));
    }

    private LocalReferenceExpression Held()
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", held));
    }

    private IsPatternExpression Test(Pattern pattern)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), Held(), pattern, model.Type("Boolean"));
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