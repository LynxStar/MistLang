using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class OverloadRankingContractTests
{
    private static readonly ClassType Argument = HandBuiltModel.Class("Argument");
    private static readonly ClassType Narrow = HandBuiltModel.Class("Narrow");
    private static readonly ClassType Wide = HandBuiltModel.Class("Wide");
    private static readonly ClassType Apart = HandBuiltModel.Class("Apart");

    private readonly List<string> asked = [];

    [Fact]
    public void TheRankingCameFromTheSelectedTargetAndNoOtherAssemblyHoldsIt()
    {
        var target = typeof(OverloadRankingContractTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(OverloadResolution).Assembly;

        foreach(var type in new[] { typeof(OverloadRanking), typeof(SignatureOrder), typeof(ConversionOrder), typeof(RankedOutcome), typeof(IRankedCall) })
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        }
    }

    [Theory]
    [InlineData("narrow", "wide", "0")]
    [InlineData("wide", "narrow", "1")]
    [InlineData("wide", "exact", "1")]
    [InlineData("narrow,wide", "wide,narrow", "0 1")]
    [InlineData("narrow,wide", "narrow,narrow", "1")]
    [InlineData("apart", "narrow", "0 1")]
    public void AnApplicantWinsOnlyWhereNoArgumentPrefersTheOther(string first, string second, string expected)
    {
        Assert.Equal(expected, Rank([Taking(first), Taking(second)]));
    }

    [Fact]
    public void ATieNamesNoApplicantThatAnotherBeats()
    {
        Assert.Equal("0 2", Rank([Taking("apart"), Taking("wide"), Taking("narrow")]));
    }

    [Fact]
    public void ALoneApplicantIsReturnedWithNothingAsked()
    {
        Assert.Equal("0", Rank([Taking("narrow")]));
        Assert.Empty(asked);
    }

    [Fact]
    public void AnArgumentLostEndsTheComparisonBeforeTheNextIsRead()
    {
        _ = Rank([Taking("narrow,narrow"), Taking("wide,wide")]);

        Assert.Equal(["contextual 0", "contextual 0", "contextual 1"], asked.Where(question => question.StartsWith("contextual", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(1, "1")]
    [InlineData(0, "0 1")]
    [InlineData(-1, "0")]
    public void AContextualAnswerReplacesTheConversionOfTheArgument(int contextual, string expected)
    {
        Assert.Equal(expected, Rank([Taking("narrow"), Taking("wide")], call => call.Contextual = (left, _) => ReferenceEquals(left, Narrow) ? contextual : -contextual));
    }

    [Fact]
    public void AContextualTieIsBrokenByTargetsOnlyForATargetedApplicant()
    {
        Assert.Equal("0", Rank([Taking("narrow", targeted: true), Taking("wide", targeted: true)], call => call.Contextual = (_, _) => 0));
    }

    [Theory]
    [InlineData(true, "0")]
    [InlineData(false, "0 1")]
    public void AnErasedLengthDecidesOnlyWhereAnApplicantErasesOne(bool erases, string expected)
    {
        Assert.Equal(expected, Rank([Taking("erased", erases: erases), Taking("apart", erases: erases)]));
    }

    [Theory]
    [InlineData(0, 1, 0, null, false, "0")]
    [InlineData(1, 0, 0, null, false, "1")]
    [InlineData(1, 1, 0, null, false, "0 1")]
    [InlineData(1, 1, 1, null, false, "1")]
    [InlineData(0, 1, 1, null, false, "0")]
    [InlineData(1, 2, 0, null, false, "0 1")]
    [InlineData(1, 2, 0, 2, false, "1")]
    [InlineData(1, 2, 0, 2, true, "0 1")]
    public void IdenticalTargetsAreSeparatedByGenericityThenFormThenAStatedArityWithoutAPack(
        int first, int second, int form, int? stated, bool pack, string expected)
    {
        Assert.Equal(expected, Rank(
            [Taking("narrow", first, stated), Taking("narrow", second, stated) with { HasPack = pack }], call => call.Form = form));
    }

    [Theory]
    [InlineData("narrow", true, "1", 2)]
    [InlineData("narrow", false, "0 1", 0)]
    [InlineData("exact", true, "0", 0)]
    public void AnEnumIsRankedAsItsNumberOnlyWhereReadAsOneAndNoTargetIsTheEnum(string first, bool reads, string expected, int numbers)
    {
        var ranked = Rank([Taking(first) with { ReadsEnums = reads }, Taking("apart") with { ReadsEnums = reads }], call => call.Number = Apart);

        Assert.Equal(expected, ranked);
        Assert.Equal(numbers, asked.Count(question => question == "number"));
    }

    [Fact]
    public void GenericityDoesNotDecideWhereTheTargetsDiffer()
    {
        Assert.Equal("0 1", Rank([Taking("narrow"), Taking("apart", typeParameters: 1)]));
    }

    [Theory]
    [InlineData(new[] { 1 }, "1")]
    [InlineData(new int[0], "0 1")]
    [InlineData(new[] { 0, 1 }, "0 1")]
    public void RivalExtensionsKeepTheAdmittedOnesUnlessNoneIs(int[] admitted, string expected)
    {
        Assert.Equal(expected, Rank([Taking("narrow"), Taking("narrow")], call =>
        {
            call.Rivals = true;
            call.Distinguishable = false;
            call.Admitted = [.. admitted];
        }));
    }

    [Theory]
    [InlineData(false, 0, "0")]
    [InlineData(false, 1, "0")]
    [InlineData(false, 2, "0 1")]
    [InlineData(true, 0, "0 1")]
    public void ATieNoMessageCanTellApartTakesTheFirstUnlessItsClosingsDiffer(bool distinguishable, int closings, string expected)
    {
        Assert.Equal(expected, Rank([Taking("narrow"), Taking("narrow")], call =>
        {
            call.Distinguishable = distinguishable;
            call.Closings = closings;
        }));
    }

    [Fact]
    public void AdmissionStopsAtTheFirstRefusedTargetAndKeepsTheRestInOrder()
    {
        var applicants = Ordered([Taking("apart,narrow"), Taking("wide,narrow"), Taking("narrow,narrow")]);
        var call = new Call(asked, 2) { Refused = Apart };

        var outcome = OverloadRanking.RankAdmitted(applicants, call, Relations.Instance);

        Assert.Same(applicants[2], outcome.Winner);
        Assert.Equal(["accepts 0", "accepts 0", "accepts 1", "accepts 0", "accepts 1"], asked.Take(5));
    }

    [Fact]
    public void NothingAdmittedIsNeitherAWinnerNorATie()
    {
        var outcome = OverloadRanking.RankAdmitted(Ordered([Taking("apart")]), new Call(asked, 1) { Refused = Apart }, Relations.Instance);

        Assert.Null(outcome.Winner);
        Assert.Empty(outcome.Tied);
    }

    private string Rank(List<Applicant> applicants, Action<Call>? arrange = null)
    {
        var call = new Call(asked, applicants[0].TargetCount);
        arrange?.Invoke(call);
        var outcome = OverloadRanking.Rank(Ordered(applicants), call, Relations.Instance);

        return string.Join(' ', (outcome.Winner is { } winner ? [winner] : outcome.Tied).Cast<Applicant>().Select(applicant => applicant.Position));
    }

    private static List<Applicant> Ordered(List<Applicant> applicants)
    {
        return [.. applicants.Select((applicant, position) => applicant with { Position = position })];
    }

    private static Applicant Taking(string targets, int typeParameters = 0, int? stated = null, bool targeted = false, bool erases = false)
    {
        return new Applicant([.. targets.Split(',').Select(Named)], typeParameters, stated, erases, targeted);
    }

    private static ClassType Named(string name)
    {
        return name switch
        {
            "exact" => Argument,
            "narrow" => Narrow,
            "wide" => Wide,
            "apart" => Apart,
            _ => Relations.Erased,
        };
    }

    private sealed record Applicant(
        IReadOnlyList<IMistType> Targets, int TypeParameterCount, int? StatedTypeArity, bool ErasesLengths, bool Targeted, int Position = 0) : IRankedApplicant
    {
        public int TargetCount => Targets.Count;

        public bool HasPack { get; init; }

        public bool RetypesArrays => false;

        public bool ReadsEnums { get; init; }

        public IMistType ParameterType(int argumentCount, int index)
        {
            return Targets[index];
        }

        public IMistType Target(int argument)
        {
            return Targets[argument];
        }
    }

    private sealed class Relations : IRankingRelations
    {
        public static readonly Relations Instance = new();

        public static readonly ClassType Erased = HandBuiltModel.Class("Erased");

        public bool IsIdentity(IMistType left, IMistType right)
        {
            return ReferenceEquals(left, right);
        }

        public bool IsNarrower(IMistType source, IMistType target)
        {
            return ReferenceEquals(source, Narrow) && ReferenceEquals(target, Wide);
        }

        public bool AgreesUpToUnknownValues(IMistType source, IMistType target)
        {
            return ReferenceEquals(source, Argument) && ReferenceEquals(target, Erased);
        }

        public bool IsVoid(IMistType result)
        {
            return false;
        }

        public IMistType? ArrayElement(IMistType array)
        {
            return null;
        }

        public IMistType? OptionalInner(IMistType written)
        {
            return null;
        }
    }

    private sealed class Call(List<string> asked, int count) : IRankedCall
    {
        public Func<IMistType, IMistType, int>? Contextual { get; set; }

        public int Form { get; set; }

        public bool Rivals { get; set; }

        public bool Distinguishable { get; set; } = true;

        public int Closings { get; set; }

        public HashSet<int> Admitted { get; set; } = [];

        public IMistType? Refused { get; init; }

        public IMistType? Number { get; set; }

        public int ArgumentCount => count;

        public IMistType ArgumentType(int argument)
        {
            return Argument;
        }

        public bool Accepts(int argument, IMistType target)
        {
            asked.Add($"accepts {argument}");
            return !ReferenceEquals(target, Refused);
        }

        public int? CompareContextual(int argument, IMistType left, IMistType right)
        {
            asked.Add($"contextual {argument}");
            return Contextual?.Invoke(left, right);
        }

        public IMistType? EnumNumber(IMistType argument)
        {
            asked.Add("number");
            return Number;
        }

        public IMistType Normalized(IMistType written)
        {
            return written;
        }

        public int CompareForms(IRankedApplicant left, IRankedApplicant right)
        {
            return ((Applicant)left).Position == 0 ? Form : -Form;
        }

        public bool MeetsConstraints(IRankedApplicant applicant)
        {
            return Admitted.Contains(((Applicant)applicant).Position);
        }

        public bool HasExtensionRival(IReadOnlyList<IRankedApplicant> tied)
        {
            return Rivals && tied.Count > 1;
        }

        public bool AreDistinguishable(IReadOnlyList<IRankedApplicant> tied)
        {
            return Distinguishable;
        }

        public int ClosingCount(IReadOnlyList<IRankedApplicant> tied)
        {
            return Closings;
        }
    }
}