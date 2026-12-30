using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CallFragments;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed partial class OverloadSelectionTests
{
    private const string NoOverloadId = "MIST0385";
    private const string AmbiguousId = "MIST0386";
    private const string UnresolvableId = "MIST0390";
    private const string MethodGroupId = "MIST0387";
    private const string UnresolvedIdentifierId = "MIST0296";
    private const string UnresolvedMemberId = "MIST0301";
    private const string ForEachElementId = "MIST0373";

    [Theory]
    [InlineData("i", "Standard.Int32")]
    [InlineData("b", "Standard.Boolean")]
    [InlineData("d", "Standard.Double")]
    [InlineData("s", "Standard.String")]
    public void SameArityOverloads_SelectByArgumentType(string argument, string expectedParameterType)
    {
        var f = StandardOverloads();
        var invocation = f.Initializer<InvocationExpression>($"var chosen = p.Format({argument});");

        AssertCallNotRefused(f);
        Assert.NotNull(invocation.Method);
        var parameter = Assert.Single(invocation.Method.ParametersList);
        Assert.Equal(expectedParameterType, parameter.Type.FullyQualifiedName);
    }

    [Fact]
    public void ALiteralArgument_SelectsTheMatchingOverload()
    {
        var invocation = StandardOverloads().Initializer<InvocationExpression>("var chosen = p.Format(\"text\");");

        Assert.NotNull(invocation.Method);
        var parameter = Assert.Single(invocation.Method.ParametersList);
        Assert.Equal("Standard.String", parameter.Type.FullyQualifiedName);
    }

    [Fact]
    public void TheSelectedOverloadsReturnType_FlowsIntoAnInferredLocal()
    {
        var f = StandardOverloads();
        var widen = f.Class("Widen");
        _ = Method(widen, "Pick", f.String, true, f.String);
        _ = Method(widen, "Pick", f.Int, true, f.Int);

        var local = f.Declare("var picked = Widen.Pick(i);").Local;

        Assert.Equal("Standard.Int32", local.Type.FullyQualifiedName);
    }

    [Theory]
    [InlineData("i", 1)]
    [InlineData("i, i", 2)]
    [InlineData("i, i, i", 3)]
    public void OverloadsDifferingInArity_SelectByArgumentCount(string arguments, int expectedArity)
    {
        var f = StandardOverloads();
        var invocation = f.Initializer<InvocationExpression>($"var chosen = Sizer.Of({arguments});");

        AssertCallNotRefused(f);
        Assert.NotNull(invocation.Method);
        Assert.Equal(expectedArity, invocation.Method.ParametersList.Count);
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("i", 1)]
    public void ConstructorOverloads_SelectByArgumentCount(string arguments, int expectedArity)
    {
        var f = StandardOverloads();
        var creation = f.Initializer<NewExpression>($"var made = new Printer({arguments});");

        AssertCallNotRefused(f);
        Assert.NotNull(creation.Constructor);
        Assert.Equal(expectedArity, creation.Constructor.ParametersList.Count);
    }

    [Fact]
    public void ACallMatchingNoArity_IsRefusedAtTheMistSource()
    {
        var f = StandardOverloads();
        _ = f.BindPostfix("Sizer.Of(i, i, i, i)");

        var reported = Assert.Single(f.Errors(NoOverloadId));
        Assert.Contains("Of", reported.Message, StringComparison.Ordinal);
        Assert.Contains("1, 2, 3", reported.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AConstructionMatchingNoArity_IsRefused()
    {
        var f = StandardOverloads();
        _ = f.BindPostfix("new Printer(i, i, i)");

        var reported = Assert.Single(f.Errors(NoOverloadId));
        Assert.Contains("constructor 'Printer'", reported.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ANonOverloadedCall_StillRecordsItsMethod()
    {
        var f = StandardOverloads();
        var invocation = f.Initializer<InvocationExpression>("var chosen = Plain.Once(i);");

        AssertCallNotRefused(f);
        Assert.NotNull(invocation.Method);
        Assert.Equal("Once", invocation.Method.Name);
    }

    [Fact]
    public void ATypeWithNoDeclaredConstructor_RecordsNoneAndIsNotRefused()
    {
        var f = new CallFragments();
        _ = f.Class("Bare");

        var creation = Assert.IsType<NewExpression>(f.BindPostfix("new Bare()"));

        Assert.Empty(f.Errors(NoOverloadId));
        Assert.Null(creation.Constructor);
    }

    [Fact]
    public void MixedNumericArguments_SelectTheOnlyApplicableOverload()
    {
        var invocation = Mixer().Initializer<InvocationExpression>("var chosen = Mixer.Take(i, d);");

        Assert.NotNull(invocation.Method);
        Assert.All(invocation.Method.ParametersList, p => Assert.Equal("Standard.Double", p.Type.FullyQualifiedName));
    }

    [Fact]
    public void AnExactMatch_BeatsAWidening()
    {
        var invocation = Mixer().Initializer<InvocationExpression>("var chosen = Mixer.Take(i, i);");

        Assert.NotNull(invocation.Method);
        Assert.All(invocation.Method.ParametersList, p => Assert.Equal("Standard.Int32", p.Type.FullyQualifiedName));
    }

    [Fact]
    public void WithNoExactMatch_TheNarrowerTargetWins()
    {
        var f = StandardOverloads();
        var widths = f.Class("Widths");
        _ = Method(widths, "Hold", f.Int, true, f.Type("Double"));
        _ = Method(widths, "Hold", f.Int, true, f.Type("Int64"));

        var invocation = Assert.IsType<InvocationExpression>(f.BindPostfix("Widths.Hold(i)"));

        Assert.NotNull(invocation.Method);
        var parameter = Assert.Single(invocation.Method.ParametersList);
        Assert.Equal("Standard.Int64", parameter.Type.FullyQualifiedName);
    }

    [Fact]
    public void ADerivedArgument_ReachesABaseTypedParameter()
    {
        var f = new CallFragments();
        var animal = f.Class("Animal");
        _ = f.Class("Cub", animal);
        var sink = f.Class("Sink");
        _ = Method(sink, "Accept", f.Int, true, animal);
        _ = Method(sink, "Accept", f.Int, true, f.String);

        var invocation = Assert.IsType<InvocationExpression>(f.BindPostfix("Sink.Accept(new Cub())"));

        Assert.NotNull(invocation.Method);
        var parameter = Assert.Single(invocation.Method.ParametersList);
        Assert.Equal("Probe.Animal", parameter.Type.FullyQualifiedName);
    }

    [Theory]
    [InlineData("var chosen = Held.Take(box);")]
    [InlineData("var chosen = Held.Take(intBox);")]
    [InlineData("var chosen = HeldOrAnything.Take(box);")]
    public void AConstructedArgument_ReachesTheBaseItsDefinitionDeclaresOverItsOwnArguments(string statement)
    {
        var invocation = ConstructedOverloads().Initializer<InvocationExpression>(statement);

        Assert.NotNull(invocation.Method);
        var parameter = Assert.Single(invocation.Method.ParametersList);
        Assert.Equal("IHold<int>", TypeDisplay.Mist(parameter.Type));
    }

    [Fact]
    public void AConstructedArgument_DoesNotReachABaseConstructedOverAnotherArgument()
    {
        var f = ConstructedOverloads();
        _ = f.BindPostfix("HeldText.Take(box)");

        _ = Assert.Single(f.Errors(UnresolvableId));
    }

    [Theory]
    [InlineData("var chosen = Signs.Take(small);")]
    [InlineData("var chosen = WideSigns.Take(mid);")]
    [InlineData("var chosen = ConstantSigns.Take(2);")]
    public void BetweenIntegralParametersNeitherContaining_NeitherIsPreferred(string statement)
    {
        var f = NumericOverloads();
        _ = f.Declare(statement);

        _ = Assert.Single(f.Errors(AmbiguousId));
    }

    [Theory]
    [InlineData("var chosen = Signs.Take(mid);", "Standard.UInt32")]
    [InlineData("var chosen = ConstantSigns.Take(200);", "Standard.Byte")]
    [InlineData("var chosen = Signs.Take((short)small);", "Standard.Int16")]
    [InlineData("var chosen = Signs.Take((uint)small);", "Standard.UInt32")]
    [InlineData("var chosen = ConstantSigns.Take((sbyte)2);", "Standard.SByte")]
    [InlineData("var chosen = ConstantSigns.Take((byte)2);", "Standard.Byte")]
    public void BetweenIntegralParametersNeitherContaining_OneTheArgumentAloneReachesIsChosen(string statement, string expectedParameterType)
    {
        var invocation = NumericOverloads().Initializer<InvocationExpression>(statement);

        Assert.NotNull(invocation.Method);
        var parameter = Assert.Single(invocation.Method.ParametersList);
        Assert.Equal(expectedParameterType, parameter.Type.FullyQualifiedName);
    }

    [Fact]
    public void ALiteralStoredInAnExplicitlyTypedLocal_SelectsTheSignedOverload()
    {
        var f = NumericOverloads();
        _ = f.Declare("sbyte signedTwo = 2;");
        var invocation = f.Initializer<InvocationExpression>("var chosen = ConstantSigns.Take(signedTwo);");

        Assert.NotNull(invocation.Method);
        var parameter = Assert.Single(invocation.Method.ParametersList);
        Assert.Equal("Standard.SByte", parameter.Type.FullyQualifiedName);
    }

    [Theory]
    [InlineData("var chosen = Fit.Take(2);", "Standard.Byte")]
    [InlineData("var chosen = Fit.Take(255);", "Standard.Byte")]
    [InlineData("var chosen = Fit.Take(256);", "Standard.Int64")]
    [InlineData("var chosen = Fit.Take(-2);", "Standard.Int64")]
    [InlineData("var chosen = OptionalFit.Take(2);", "Standard.Byte | Standard.Void")]
    [InlineData("var chosen = WideOptionalFit.Take(2);", "Standard.Byte | Standard.Void")]
    public void AnIntegerConstant_ReachesTheNarrowestIntegralParameterItFits(string statement, string expectedParameterType)
    {
        var invocation = NumericOverloads().Initializer<InvocationExpression>(statement);

        Assert.NotNull(invocation.Method);
        var parameter = Assert.Single(invocation.Method.ParametersList);
        Assert.Equal(expectedParameterType, parameter.Type.FullyQualifiedName);
    }

    [Theory]
    [InlineData("var chosen = Unfit.Take(300);")]
    [InlineData("var chosen = Unfit.Take(i);")]
    public void AnIntegralValueThatIsNotAFittingConstant_ReachesNoNarrowerParameter(string statement)
    {
        var f = NumericOverloads();
        _ = f.Declare(statement);

        _ = Assert.Single(f.Errors(UnresolvableId));
    }

    [Fact]
    public void AGenuineTie_IsReportedAsAmbiguous()
    {
        var f = StandardOverloads();
        var owner = f.Class("Cross");
        _ = Method(owner, "Pair", f.Int, true, f.Int, f.Type("Double"));
        _ = Method(owner, "Pair", f.Int, true, f.Type("Double"), f.Int);

        _ = f.BindPostfix("Cross.Pair(i, i)");

        var reported = Assert.Single(f.Errors(AmbiguousId));
        Assert.Contains("Pair", reported.Message, StringComparison.Ordinal);
        Assert.Contains("(int, double)", reported.Message, StringComparison.Ordinal);
        Assert.Contains("(double, int)", reported.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AReportedTie_ExcludesCandidatesAnotherBeats()
    {
        var f = StandardOverloads();
        var owner = f.Class("Spread");
        foreach(var name in new[] { "Decimal", "Double", "Single" })
        {
            _ = Method(owner, "Hold", f.Int, true, f.Type(name));
        }

        _ = f.BindPostfix("Spread.Hold(i)");

        var reported = Assert.Single(f.Errors(AmbiguousId));
        Assert.Contains("decimal", reported.Message, StringComparison.Ordinal);
        Assert.Contains("float", reported.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("double", reported.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenNoCandidateIsKnownApplicable_TheCallIsRefused()
    {
        var f = StandardOverloads();
        AddUnreachable(f);

        _ = f.BindPostfix("Unreachable.Take(i)");

        var reported = Assert.Single(f.Errors(UnresolvableId));
        Assert.Contains("Take", reported.Message, StringComparison.Ordinal);
        Assert.Contains("(string)", reported.Message, StringComparison.Ordinal);
        Assert.Contains("(bool)", reported.Message, StringComparison.Ordinal);

        Assert.Empty(f.Errors(NoOverloadId));
        Assert.Empty(f.Errors(AmbiguousId));
    }

    [Theory]
    [InlineData("var r = Signs.Take(small); var chosen = p.Format(r);", AmbiguousId)]
    [InlineData("var r = table[small]; var chosen = p.Format(r);", AmbiguousId)]
    [InlineData("var r = Unreachable.Take(i); var chosen = p.Format(r);", UnresolvableId)]
    [InlineData("var r = neverDeclared; var chosen = p.Format(r);", UnresolvedIdentifierId)]
    [InlineData("var r = neverDeclared; var again = r; var chosen = p.Format(again);", UnresolvedIdentifierId)]
    [InlineData("var r = neverDeclared; var chosen = p.Format(r.Length);", UnresolvedIdentifierId)]
    [InlineData("var r = neverDeclared; var chosen = p.Format(r(1));", UnresolvedIdentifierId)]
    [InlineData("var r = neverDeclared; var chosen = p.Format(r + 1);", UnresolvedIdentifierId)]
    [InlineData("var r = neverDeclared; var chosen = p.Format(-r);", UnresolvedIdentifierId)]
    [InlineData("var chosen = p.Format(neverDeclared[0]);", UnresolvedIdentifierId)]
    [InlineData("var chosen = p.Format(neverDeclared + 1);", UnresolvedIdentifierId)]
    [InlineData("for(var k = neverDeclared; k < 3; k = k + 1) { var chosen = p.Format(k); }", UnresolvedIdentifierId)]
    [InlineData("foreach(var e in neverDeclared) { var chosen = p.Format(e); }", UnresolvedIdentifierId)]
    [InlineData("foreach(var e in 5) { var chosen = p.Format(e); }", ForEachElementId)]
    [InlineData("with var w = neverDeclared; var chosen = p.Format(w);", UnresolvedIdentifierId)]
    [InlineData("var chosen = p.Format(i.Lenght);", UnresolvedMemberId)]
    [InlineData("var chosen = p.Format(i.Nope());", UnresolvedMemberId)]
    [InlineData("var r = i.Lenght; var chosen = p.Format(r);", UnresolvedMemberId)]
    [InlineData("string? maybe = s; var chosen = p.Format(maybe?.Lenght);", UnresolvedMemberId)]
    [InlineData("var chosen = p.Format(Plain.Nope);", UnresolvedMemberId)]
    public void AnArgumentBoundFromAValueThatAlreadyFailed_IsNotReportedAgain(string statement, string reportedId)
    {
        var f = NumericOverloads();
        AddUnreachable(f);
        var table = f.Class("Table");
        _ = Indexer(table, f.Type("UInt32"), f.String);
        _ = Indexer(table, f.Type("Int16"), f.String);
        f.Local("table", table);

        f.BindStatements(statement);

        Assert.Equal(reportedId, Assert.Single(f.Errors()).Number.Value);
    }

    [Theory]
    [InlineData("var chosen = p.Format(u is (0, 0));")]
    [InlineData("var r = u is (0, 0); var chosen = p.Format(r);")]
    [InlineData("var r = u is (0, 0); var again = r; var chosen = p.Format(again);")]
    [InlineData("foreach(var e in u is (0, 0)) { var chosen = p.Format(e); }")]
    public void AnArgumentTheCompilerCouldNotFinish_IsStillReported(string statement)
    {
        var f = StandardOverloads();
        f.Local("u", UnknownType.Instance);

        f.BindStatements(statement);

        Assert.Equal(UnresolvableId, Assert.Single(f.Errors()).Number.Value);
    }

    [Theory]
    [InlineData("var f = Plain.Once;")]
    [InlineData("var c = Plain.Once(Plain.Once);")]
    public void AMethodGroupNothingConsumes_IsReportedAtBinding(string statement)
    {
        var f = StandardOverloads();
        _ = f.Declare(statement);

        var reported = Assert.Single(f.Errors(MethodGroupId));
        Assert.Contains("Once", reported.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AMethodGroupAmongSeveralSameArityOverloads_PicksTheFunctionTypedOne()
    {
        var invocation = GroupOverloads().Initializer<InvocationExpression>("var chosen = Combiner.Apply(Combiner.Add);");

        Assert.NotNull(invocation.Method);
        _ = Assert.IsType<FunctionType>(Assert.Single(invocation.Method.ParametersList).Type);

        var argument = Assert.IsType<FunctionReferenceExpression>(Assert.Single(invocation.Arguments));
        Assert.Equal("Add", argument.Method.Name);
    }

    [Fact]
    public void AMethodGroupNoSameArityOverloadAccepts_IsReportedOnceAsTheCall()
    {
        var f = GroupOverloads();
        _ = f.BindPostfix("Combiner.Apply(Combiner.Join)");

        _ = Assert.Single(f.Errors(UnresolvableId));
        Assert.Empty(f.Errors(MethodGroupId));
    }

    [Fact]
    public void AUserDefinedImplicitConversion_MakesAnOverloadApplicable()
    {
        var invocation = ConversionOverloads(isImplicit: true).Initializer<InvocationExpression>("var chosen = Sink.Take(src);");

        Assert.NotNull(invocation.Method);
        var parameter = Assert.Single(invocation.Method.ParametersList);
        Assert.Equal("Probe.Wanted", parameter.Type.FullyQualifiedName);
    }

    [Fact]
    public void AUserDefinedExplicitConversion_DoesNotMakeAnOverloadApplicable()
    {
        var f = ConversionOverloads(isImplicit: false);
        _ = f.BindPostfix("Sink.Take(src)");

        var reported = Assert.Single(f.Errors(UnresolvableId));
        Assert.Contains("Take", reported.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoCandidatesSeparatedOnlyByAUserDefinedConversion_AreAmbiguous()
    {
        var f = new CallFragments();
        var a = f.Class("A");
        var b = f.Class("B");
        var source = f.Class("S2");
        _ = HandBuiltModel.Conversion(a, a, b);
        _ = HandBuiltModel.Conversion(source, source, a);
        _ = HandBuiltModel.Conversion(source, source, b);
        var pick = f.Class("Pick");
        _ = Method(pick, "Take", f.Int, true, a);
        _ = Method(pick, "Take", f.Int, true, b);
        f.Local("s2", source);

        _ = f.BindPostfix("Pick.Take(s2)");

        var reported = Assert.Single(f.Errors(AmbiguousId));
        Assert.Contains("(A)", reported.Message, StringComparison.Ordinal);
        Assert.Contains("(B)", reported.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("var chosen = keyed.Get(3);", "int")]
    [InlineData("var chosen = inherited.Get(3);", "int")]
    [InlineData("var chosen = Util<int>.Get(3);", "int")]
    [InlineData("var chosen = nested.Take(wrapped);", "Wrap<int>")]
    [InlineData("var chosen = nested.Take(items);", "int[]")]
    [InlineData("var chosen = nested.Take(pair);", "(int, int)")]
    [InlineData("var chosen = nested.Take(fn);", "func<int, int>")]
    [InlineData("var chosen = lifted.Take(3);", "int | void")]
    [InlineData("var chosen = lifted.Take(maybe);", "int | void")]
    public void AWrittenParameter_BeatsOneAReceiversTypeArgumentMadeIdentical(
        string statement, string expectedParameterType)
    {
        var invocation = ClosedOverloads().Initializer<InvocationExpression>(statement);

        Assert.NotNull(invocation.Method);
        var parameter = Assert.Single(invocation.Method.ParametersList);
        Assert.Equal(expectedParameterType, TypeDisplay.Mist(parameter.Type));
    }

    [Fact]
    public void ASignatureWrittenInOnePosition_BeatsOneGenericInBoth()
    {
        var invocation = ClosedOverloads().Initializer<InvocationExpression>("var chosen = partly.Take(1, 2);");

        Assert.NotNull(invocation.Method);
        Assert.Equal("K", TypeDisplay.Mist(invocation.Method.ParametersList[0].Type));
        Assert.Equal("int", TypeDisplay.Mist(invocation.Method.ParametersList[1].Type));
    }

    [Fact]
    public void AConstructorsWrittenParameter_BeatsTheOneItsTypeArgumentMadeIdentical()
    {
        var creation = ClosedOverloads().Initializer<NewExpression>("var made = new Box<int>(3);");

        Assert.NotNull(creation.Constructor);
        var parameter = Assert.Single(creation.Constructor.ParametersList);
        Assert.Equal("int", TypeDisplay.Mist(parameter.Type));
    }

    [Fact]
    public void AnIndexersWrittenParameter_BeatsTheOneItsTypeArgumentMadeIdentical()
    {
        var read = ClosedOverloads().Bind<IndexExpression>("keyed[3]");
        var definition = (ClassType)((ConstructedType)read.Receiver.Type).Definition;

        Assert.Same(definition.IndexersList[1], read.Indexer);
        Assert.Equal("Standard.Int32", read.ParameterType?.FullyQualifiedName);
    }

    [Theory]
    [InlineData("var chosen = own.Get(3);", "int")]
    [InlineData("var chosen = both.Get(1, 2);", "int")]
    public void AMethodsOwnTypeParameter_LosesToAWrittenType(string statement, string expectedLastParameter)
    {
        var invocation = ClosedOverloads().Initializer<InvocationExpression>(statement);

        Assert.NotNull(invocation.Method);
        Assert.Equal(expectedLastParameter, TypeDisplay.Mist(invocation.Method.ParametersList[^1].Type));
    }

    [Fact]
    public void ACandidateWithNoTypeParametersOfItsOwn_WinsBeforeParametersAreCompared()
    {
        var invocation = ClosedOverloads().Initializer<InvocationExpression>("var chosen = ordered.Get(1, 2);");

        Assert.NotNull(invocation.Method);
        Assert.Empty(invocation.Method.TypeParametersList);
        Assert.Equal("K", TypeDisplay.Mist(invocation.Method.ParametersList[0].Type));
    }

    [Theory]
    [InlineData("var chosen = pairs.Take(3);")]
    [InlineData("var chosen = crossed.Take(1, 2);")]
    public void CandidatesNoWrittenPositionSeparates_StayAmbiguous(string statement)
    {
        var f = ClosedOverloads();
        _ = f.Declare(statement);

        _ = Assert.Single(f.Errors(AmbiguousId));
    }

    [Fact]
    public void ATieInOnePosition_IsNotSettledByGenericityInAnother()
    {
        var f = ClosedOverloads();
        _ = f.BindPostfix("signed.Take(small, 1)");

        var reported = Assert.Single(f.Errors(AmbiguousId));
        Assert.Contains("(uint, T)", reported.Message, StringComparison.Ordinal);
        Assert.Contains("(short, int)", reported.Message, StringComparison.Ordinal);
    }

    private static void AssertCallNotRefused(CallFragments f)
    {
        Assert.Empty(f.Errors(NoOverloadId));
        Assert.Empty(f.Errors(AmbiguousId));
        Assert.Empty(f.Errors(UnresolvableId));
    }
}