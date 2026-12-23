using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ClosedEnumDecisionTests
{
    private readonly HandBuiltModel built = new();
    private readonly ClassType box = new("Box<>", "Probe", new Scope(null), null, null);
    private readonly EnumType level;

    public ClosedEnumDecisionTests()
    {
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        level = new EnumType("Level", "Probe", null, box, null) { UnderlyingType = built.Type("Int32"), Assembly = new MistAssembly("Probe", MistAssemblyKind.Self) };
        level.MembersList.AddRange([new EnumMember("Low", false, null), new EnumMember("High", false, null)]);
    }

    [Theory]
    [InlineData("Int32", true)]
    [InlineData("String", false)]
    public void EqualityAndOrder_HoldBetweenValuesOfOneClosingOnly(string other, bool holds)
    {
        var expected = holds ? built.Type("Boolean") : null;

        Assert.Same(expected, OperatorAdmissibility.ResultType(BinaryOperatorKind.Equal, Closed("Int32"), Closed(other), known => built.Type(known.Name)));
        Assert.Same(expected, OperatorAdmissibility.ResultType(BinaryOperatorKind.LessThan, Closed("Int32"), Closed(other), known => built.Type(known.Name)));
        Assert.Null(OperatorAdmissibility.ResultType(BinaryOperatorKind.Equal, Closed("Int32"), level, known => built.Type(known.Name)));
    }

    [Fact]
    public void AClosedEnum_ConvertsToItsUnderlyingTypeImplicitlyAndBackByACast()
    {
        Assert.Equal(ConversionKind.Implicit, ConversionClassifier.Classify(Closed("String"), built.Type("Int32")));
        Assert.Equal(ConversionKind.Explicit, ConversionClassifier.Classify(built.Type("Int32"), Closed("String")));
    }

    [Fact]
    public void AnUnderlyingTypeThatNamesTheEnclosingParameter_IsClosedWithTheEnum()
    {
        level.UnderlyingType = box.TypeParametersList[0];

        Assert.Same(built.Type("String"), EnumClosings.Underlying(Closed("String")));
    }

    [Fact]
    public void AClosedEnumsDomain_IsItsVariants()
    {
        Assert.Equal(MatchedValues.Domain(level)!.Intervals.AsEnumerable(), MatchedValues.Domain(Closed("String"))!.Intervals.AsEnumerable());
        Assert.True(Comparability.Supports(Closed("String")));
        Assert.Equal(IntegralTypes.Range(level), IntegralTypes.Range(Closed("String")));
    }

    [Fact]
    public void AProjectedEnumNestedInAGeneric_AnswersOnlyWhereItIsOpen()
    {
        level.Assembly = new MistAssembly("System.Runtime", MistAssemblyKind.Ambient);

        Assert.Same(level, EnumClosings.Declared(level));
        Assert.Null(EnumClosings.Declared(Closed("String")));
    }

    private ConstructedType Closed(string argument)
    {
        return built.Interner.GetOrCreateConstructedType(level, [], built.Interner.GetOrCreateConstructedType(box, [built.Type(argument)]));
    }
}