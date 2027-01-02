using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class CastCandidateTests
{
    private readonly ClassType from = HandBuiltModel.Class("From");
    private readonly ClassType to = HandBuiltModel.Class("To");
    private readonly ClassType near = HandBuiltModel.Class("Near");
    private readonly ClassType far = HandBuiltModel.Class("Far");
    private readonly Site site = new();

    [Fact]
    public void OnlyTheSelectedAssemblyProvidesCastSelection()
    {
        var target = typeof(CastCandidateTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(CastOperatorSelection).Assembly;

        foreach(var type in new[] { typeof(CastCandidates), typeof(ICastCandidate), typeof(ICastSite), typeof(ICastTuple) })
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TiedCandidatesAreTheFirstOfEachOperatorAndSignatureFromTheSourceOutward(bool implicitly)
    {
        var writtenFrom = HandBuiltModel.Class("WrittenFrom");
        var writtenTo = HandBuiltModel.Class("WrittenTo");
        site.Normal[writtenFrom] = from;
        site.Normal[writtenTo] = to;
        var first = site.Declare(from, from, near);
        var repeated = first with { Parameter = HandBuiltModel.Class("From"), Result = HandBuiltModel.Class("Near") };
        var otherParameter = first with { Parameter = far };
        var otherResult = first with { Result = far };
        site.Declared[to] = [repeated, otherParameter, otherResult];
        var otherOperator = site.Declare(to, from, near);
        _ = site.Declare(to, from, HandBuiltModel.Class("Unrelated"));
        site.Free.UnionWith([(from, repeated.Parameter), (repeated.Result, to), (from, far), (near, to), (far, to)]);
        var tuple = new Literal();

        var selected = implicitly
            ? CastCandidates.Implicit(writtenFrom, writtenTo, false, site, tuple)
            : CastCandidates.Explicit(writtenFrom, writtenTo, site, tuple);

        Assert.Equal([first, otherParameter, otherResult, otherOperator], selected, ReferenceEqualityComparer.Instance);
    }

    [Theory]
    [InlineData(true, true, true, true)]
    [InlineData(true, false, true, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, false, false)]
    public void AnInvisibleConversionIsImplicitAndAnExplicitCastTakesEither(
        bool isImplicit, bool isIntrinsic, bool implicitly, bool intrinsically)
    {
        var declared = site.Declare(from, from, to, isImplicit, isIntrinsic);

        Assert.Same(declared, Assert.Single(CastCandidates.Explicit(from, to, site, null)));
        Assert.Equal(implicitly ? 1 : 0, CastCandidates.Implicit(from, to, false, site, null).Count);
        Assert.Equal(intrinsically ? 1 : 0, CastCandidates.Implicit(from, to, true, site, null).Count);
    }

    [Fact]
    public void AFreeConversionReadsNoDeclaration()
    {
        _ = site.Declare(from, from, to);
        _ = site.Free.Add((from, to));

        Assert.Empty(CastCandidates.Explicit(from, to, site, null));
        Assert.Empty(CastCandidates.Implicit(from, to, false, site, null));
        Assert.Empty(site.Read);
    }

    [Fact]
    public void AConstantThatFitsTheTargetEndsOnlyTheInvisibleConversion()
    {
        var declared = site.Declare(from, from, to);
        _ = site.Fitting.Add((from, to));

        Assert.Empty(CastCandidates.Implicit(from, to, false, site, null));
        Assert.Empty(site.Read);
        Assert.Same(declared, Assert.Single(CastCandidates.Explicit(from, to, site, null)));
    }

    [Theory]
    [InlineData("", "", true)]
    [InlineData("From", "", true)]
    [InlineData("", "To", true)]
    [InlineData("From", "From", true)]
    [InlineData("To", "To", true)]
    [InlineData("From", "To", false)]
    [InlineData("To", "From", false)]
    public void ALoneExplicitCandidateIsJudgedOnlyOnThePackedNumericRoute(string packed, string integral, bool survives)
    {
        var declared = site.Declare(from, near, to);
        foreach(var type in new[] { from, to })
        {
            _ = type.Name == packed && site.Packed.Add(type);
            _ = type.Name == integral && site.Integral.Add(type);
        }

        Assert.Equal(survives ? [declared] : [], CastCandidates.Explicit(from, to, site, survives ? null : new Literal { Accepted = near }));
        Assert.Empty(CastCandidates.Implicit(from, to, false, site, null));

        _ = site.Implicit.Add((from, near));

        Assert.Same(declared, Assert.Single(CastCandidates.Explicit(from, to, site, null)));
    }

    [Theory]
    [InlineData("none", false, false)]
    [InlineData("free", true, true)]
    [InlineData("implicit", true, false)]
    [InlineData("constant", true, true)]
    [InlineData("intrinsic", true, true)]
    [InlineData("declared", true, false)]
    [InlineData("tuple", true, false)]
    [InlineData("lossless tuple", false, true)]
    public void TheOperandReachesAParameterByTheRoutesEachConversionAdmits(string route, bool explicitly, bool implicitly)
    {
        var chosen = site.Declare(to, near, to);
        _ = site.Declare(to, far, to);
        var tuple = new Literal();
        switch(route)
        {
            case "free":
                _ = site.Free.Add((from, near));
                break;
            case "implicit":
                _ = site.Implicit.Add((from, near));
                break;
            case "constant":
                _ = site.Fitting.Add((from, near));
                break;
            case "intrinsic":
                _ = site.Declare(near, from, near, isIntrinsic: true);
                break;
            case "declared":
                _ = site.Declare(near, from, near);
                break;
            case "tuple":
                tuple = new Literal { Accepted = near };
                break;
            case "lossless tuple":
                tuple = new Literal { AcceptedLosslessly = near };
                break;
        }

        Assert.Equal(explicitly ? [chosen] : [], CastCandidates.Explicit(from, to, site, tuple));
        Assert.Equal(implicitly ? [chosen] : [], CastCandidates.Implicit(from, to, false, site, tuple));
        Assert.Equal(explicitly && route != "tuple", CastCandidates.ReachesAsArgument(from, near, site));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnExactResultOutranksABetterArgument(bool implicitly)
    {
        var widens = site.Declare(from, from, near);
        var exact = site.Declare(from, far, to);
        _ = site.Free.Add((near, to));
        _ = site.Free.Add((from, far));

        Assert.Same(exact, Assert.Single(Select(implicitly, null)));

        _ = site.Declared[from].Remove(exact);

        Assert.Same(widens, Assert.Single(Select(implicitly, null)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheArgumentRanksUnlessATupleLiteralDoes(bool implicitly)
    {
        var general = site.Declare(from, far, to);
        var exact = site.Declare(from, from, to);
        var tied = site.Declare(to, from, to);
        _ = site.Free.Add((from, far));

        Assert.Equal([exact, tied], Select(implicitly, null), ReferenceEqualityComparer.Instance);
        Assert.Same(general, Assert.Single(Select(implicitly, new Literal { Preferred = far })));
        Assert.Equal([general, exact, tied], Select(implicitly, new Literal()), ReferenceEqualityComparer.Instance);
    }

    [Theory]
    [InlineData(true, true, true, true, true)]
    [InlineData(false, true, true, true, false)]
    [InlineData(true, false, true, true, false)]
    [InlineData(true, true, false, true, false)]
    [InlineData(true, true, true, false, false)]
    public void ALosslessStepIsAnIntrinsicImplicitConversionBetweenFreeSteps(
        bool isImplicit, bool isIntrinsic, bool parameterIsFree, bool resultIsFree, bool expected)
    {
        foreach(var owner in new[] { from, to })
        {
            var steps = new Site();
            _ = steps.Declare(owner, near, far, isImplicit, isIntrinsic);
            _ = parameterIsFree && steps.Free.Add((from, near));
            _ = resultIsFree && steps.Free.Add((far, to));

            Assert.Equal(expected, CastCandidates.IsLossless(from, to, steps));
            Assert.Equal(expected && owner == from ? [from] : [from, to], steps.Read);
        }
    }

    [Fact]
    public void AnImplicitParameterIsSoughtOnTheNormalizedTargetUntilOneIsAdmitted()
    {
        var written = HandBuiltModel.Class("Written");
        site.Normal[written] = to;
        _ = site.Declare(to, from, to, isImplicit: false);
        _ = site.Declare(to, near, to);
        _ = site.Declare(to, far, to);
        var asked = new List<IMistType>();

        Assert.True(CastCandidates.HasImplicitParameter(written, site, parameter => ask(parameter, near)));
        Assert.Equal([near], asked);
        Assert.False(CastCandidates.HasImplicitParameter(written, site, parameter => ask(parameter, from)));
        Assert.Equal([near, near, far], asked);

        bool ask(IMistType parameter, IMistType admitted)
        {
            asked.Add(parameter);
            return ReferenceEquals(parameter, admitted);
        }
    }

    [Fact]
    public void WithoutAnInternerAConstructedTypeKeepsItsOperatorAndClosing()
    {
        var model = new HandBuiltModel();
        var box = HandBuiltModel.Class("Box<>");
        var element = box.AddTypeParameter("T");
        var conversion = HandBuiltModel.Conversion(box, element, model.Interner.GetOrCreateConstructedType(box, [element]));
        var number = model.Type("Int32");
        var closed = model.Interner.GetOrCreateConstructedType(box, [number]);

        foreach(var selected in new[] { CastOperatorSelection.Best(number, closed, null), CastOperatorSelection.Implicit(number, closed, null) })
        {
            var function = Assert.Single(selected);
            Assert.Same(conversion, function.Operator);
            Assert.Same(number, function.Parameter);
            Assert.Same(number, function.Closing.Apply(element, interner: null));
        }
    }

    private List<ICastCandidate> Select(bool implicitly, Literal? tuple)
    {
        return implicitly ? CastCandidates.Implicit(from, to, false, site, tuple) : CastCandidates.Explicit(from, to, site, tuple);
    }

    private sealed class Literal : ICastTuple
    {
        public IMistType? Accepted { get; init; }
        public IMistType? AcceptedLosslessly { get; init; }
        public IMistType? Preferred { get; init; }

        public bool Accepts(IMistType parameter)
        {
            return ReferenceEquals(parameter, Accepted);
        }

        public bool AcceptsLosslessly(IMistType parameter)
        {
            return ReferenceEquals(parameter, AcceptedLosslessly);
        }

        public int Compare(IMistType left, IMistType right)
        {
            return ReferenceEquals(left, right) || Preferred is null ? 0 : ReferenceEquals(left, Preferred) ? -1 : 1;
        }
    }

    private sealed class Site : ICastSite
    {
        public Dictionary<IMistType, List<ConversionFunction>> Declared { get; } = [];
        public Dictionary<IMistType, IMistType> Normal { get; } = [];
        public HashSet<(IMistType, IMistType)> Free { get; } = [];
        public HashSet<(IMistType, IMistType)> Implicit { get; } = [];
        public HashSet<(IMistType, IMistType)> Fitting { get; } = [];
        public HashSet<IMistType> Packed { get; } = [];
        public HashSet<IMistType> Integral { get; } = [];
        public List<IMistType> Read { get; } = [];

        public IRankingRelations Relations => RankingRelations.Instance;

        public ConversionFunction Declare(
            ClassType owner, IMistType parameter, IMistType result, bool isImplicit = true, bool isIntrinsic = false)
        {
            var function = new ConversionFunction(
                HandBuiltModel.Conversion(owner, parameter, result, isImplicit, isIntrinsic), parameter, result);
            _ = Declared.TryAdd(owner, []);
            Declared[owner].Add(function);
            return function;
        }

        public IEnumerable<ICastCandidate> DeclaredOn(IMistType owner)
        {
            Read.Add(owner);
            return Declared.GetValueOrDefault(owner, []);
        }

        public IMistType Normalized(IMistType written)
        {
            return Normal.GetValueOrDefault(written, written);
        }

        public bool IsFree(IMistType source, IMistType target)
        {
            return ReferenceEquals(source, target) || Free.Contains((source, target));
        }

        public bool IsImplicit(IMistType source, IMistType target)
        {
            return IsFree(source, target) || Implicit.Contains((source, target));
        }

        public bool ConstantFits(IMistType source, IMistType target)
        {
            return Fitting.Contains((source, target));
        }

        public bool IsPacked(IMistType written)
        {
            return Packed.Contains(written);
        }

        public bool IsIntegral(IMistType written)
        {
            return Integral.Contains(written);
        }
    }
}