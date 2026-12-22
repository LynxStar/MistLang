using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Backend.SizedSequenceTypes;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed partial class SelectedRefinementEmissionTests
{
    private const string Carrier = "Union_Int32_Big_Gt100_Int32_Small_Lt10";

    private readonly HandBuiltRefinements built = new();
    private readonly RefinedType small;
    private readonly RefinedType big;

    public SelectedRefinementEmissionTests()
    {
        small = built.Refine(IntegerType, ComparisonKind.LessThan, 10L, "Small");
        big = built.Refine(IntegerType, ComparisonKind.GreaterThan, 100L, "Big");
    }

    [Theory]
    [InlineData(3L, $"{Carrier}.FromInt32_Small_Lt10((int)3)")]
    [InlineData(300L, $"{Carrier}.FromInt32_Big_Gt100((int)300)")]
    public void AConstant_EntersThroughTheFactoryOfTheRefinementItSatisfies(long constant, string expected)
    {
        Assert.Equal(expected, Entering(built.Literal(constant, IntegerType), new UnionType([small, big])));
    }

    [Fact]
    public void AValueKnownOnlyAtRunTime_IsReadOnceAndTestedAgainstEveryRefinementButTheLast()
    {
        var either = new UnionType([small, big]);

        Assert.Equal(
            $"(n is var __e ? ((int)__e is < 10) ? {Carrier}.FromInt32_Small_Lt10((int)__e) : {Carrier}.FromInt32_Big_Gt100((int)__e) : default)",
            Entering(CloneFragments.Ref(new LocalVariable("n", IntegerType)), either));
    }

    [Fact]
    public void ARefinementOfARefinement_IsTestedByBothPredicates()
    {
        var tight = built.Refine(small, ComparisonKind.GreaterThan, 5L, "Tight");

        Assert.Contains("((int)__e is < 10) && ((int)__e is > 5) ? ",
            Entering(CloneFragments.Ref(new LocalVariable("n", IntegerType)), new UnionType([tight, big])));
    }

    private static string Entering(Expression value, IMistType slot)
    {
        var writer = new CSharpWriter();
        BodyEmitter.EmitEntering(value, slot, writer, new DiagnosticBag());
        return Temporary().Replace(writer.ToString(), "__e");
    }

    [GeneratedRegex(@"__e\d+")]
    private static partial Regex Temporary();
}