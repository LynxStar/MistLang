using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "1")]
public sealed class ArrayLengthErasureDecisionTests
{
    private readonly ClassType integer = HandBuiltModel.Class("Int");
    private readonly IMistType length = HandBuiltModel.Class("Three");
    private readonly ClassType definition = HandBuiltModel.Class("Array");
    private readonly Facts facts = new();

    private ConstructedType Array(IMistType? size = null)
    {
        return new ConstructedType(definition, [integer, size ?? length]);
    }

    [Fact]
    public void OnlyTheSelectedAssemblyProvidesBothDecisions()
    {
        var target = typeof(ArrayLengthErasureDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(UnsizedArray).Assembly;
        foreach(var type in new[] { typeof(LengthErasure), typeof(ILengthFacts), typeof(ILengthArguments), typeof(ReturnLengthSelection), typeof(IReturnLengthSteps) })
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        }
    }

    [Theory]
    [InlineData("known", true)]
    [InlineData("normalized", true)]
    [InlineData("unknown", false)]
    [InlineData("unknown value", false)]
    [InlineData("unsupported", false)]
    [InlineData("wrong arity", false)]
    [InlineData("plain", false)]
    public void OnlySupportedNormalizedClosingsWithKnownLengthsCanErase(string shape, bool expected)
    {
        var hidden = shape == "unknown" ? (IMistType)UnknownType.Instance : new UnknownValueType(integer);
        var sized = Array(shape is "unknown" or "unknown value" ? hidden : length);
        var input = shape == "plain" ? (IMistType)integer : sized;
        if(shape == "wrong arity")
        {
            input = new ConstructedType(definition, [integer]);
        }

        if(shape == "normalized")
        {
            input = HandBuiltModel.Refined(sized);
            facts.Normalized[input] = sized;
        }

        facts.Supported = shape != "unsupported";
        _ = facts.UnknownLengths.Add(hidden);

        Assert.Equal(expected, LengthErasure.HasLength(input, facts));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnsizingKeepsElementDomainAndOptionalIdentity(bool optional)
    {
        var sized = Array();
        var domain = HandBuiltModel.Class("Domain");
        var unknown = new UnknownValueType(domain);
        var slot = new TypeParameter("N", 1, new Scope(null), null) { Domain = domain };
        facts.Parameters = [slot, slot];
        facts.UnknownResult = unknown;
        var absent = HandBuiltModel.Class("Void");
        IMistType input = optional ? new UnionType([sized, absent]) : sized;
        if(optional)
        {
            facts.Inner[input] = sized;
        }

        var result = LengthErasure.Unsized(input, facts);

        Assert.Same(domain, facts.AskedDomain);
        Assert.Same(definition, facts.MadeDefinition);
        Assert.Same(integer, facts.MadeElement);
        Assert.Same(unknown, facts.MadeLength);
        Assert.Same(optional ? input : null, facts.Optional);
        Assert.Same(facts.Constructed, result);
    }

    [Theory]
    [InlineData("no declaration")]
    [InlineData("wrong slot count")]
    [InlineData("no domain")]
    [InlineData("optional refuses")]
    public void UnsizingRefusesWithoutAClosingDomainAndDoesNotRebuildTheOptional(string shape)
    {
        var slot = new TypeParameter("N", 1, new Scope(null), null);
        facts.Parameters = shape switch
        {
            "no declaration" => null,
            "wrong slot count" => [slot],
            _ => [slot, slot],
        };
        var sized = Array();
        IMistType input = sized;
        if(shape == "optional refuses")
        {
            input = new UnionType([sized, integer]);
            facts.Inner[input] = sized;
        }

        Assert.Null(LengthErasure.Unsized(input, facts));
        Assert.Null(facts.Optional);
        Assert.Null(facts.AskedDomain);
    }

    [Fact]
    public void TheOriginalWithinRelationStopsBeforeProjection()
    {
        facts.Within = true;

        Assert.True(LengthErasure.IsWithin(integer, definition, facts));
        Assert.Empty(facts.NormalizationQuestions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WithinUsesTheUnsizedProjectionOnlyAfterTheOriginalRelationRefuses(bool projectedFits)
    {
        var slot = new TypeParameter("N", 1, new Scope(null), null) { Domain = integer };
        facts.Parameters = [slot, slot];
        facts.ProjectedFits = projectedFits;

        Assert.Equal(projectedFits, LengthErasure.IsWithin(Array(), definition, facts));
        Assert.Equal(2, facts.WithinQuestions);
    }

    [Theory]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    public void RetryRequiresAnActualDropAndStopsAtTheFirstOne(bool implicitRelation, bool erases, bool retry)
    {
        var arguments = new Arguments([Array(), integer]);
        var candidate = new Candidate([integer, integer]);
        facts.Implicit = implicitRelation;
        facts.Classifies = erases;

        Assert.Equal(retry, LengthErasure.NeedsRetry(candidate, arguments, facts));
        Assert.Equal(retry ? [0] : new[] { 0, 1 }, arguments.Visited);
        Assert.Equal(implicitRelation ? 0 : 1, facts.ClassificationQuestions);
    }

    [Fact]
    public void ErasureClassifiesUnrefinedOperandsOnlyForAKnownLength()
    {
        var argument = HandBuiltModel.Refined(Array());
        var parameter = HandBuiltModel.Refined(integer);
        var source = Array();
        facts.Normalized[argument] = source;
        facts.UnrefinedTypes[argument] = source;
        facts.UnrefinedTypes[parameter] = integer;
        facts.Classifies = true;

        Assert.True(LengthErasure.Erases(argument, parameter, facts));
        Assert.Same(source, facts.ClassifiedFrom);
        Assert.Same(integer, facts.ClassifiedTo);
    }

    [Theory]
    [InlineData("rival keeps", true)]
    [InlineData("candidate keeps", false)]
    [InlineData("other position", false)]
    [InlineData("no rivals", false)]
    [InlineData("unknown argument", false)]
    public void PreferenceRequiresAKeeperAtTheSameKnownLengthPosition(string shape, bool drops)
    {
        var sized = Array();
        var unknown = new UnknownValueType(integer);
        _ = facts.UnknownLengths.Add(unknown);
        facts.Parameters = [new TypeParameter("T", 0, new Scope(null), null), new TypeParameter("N", 1, new Scope(null), null) { Domain = integer }];
        var candidate = new Candidate([shape == "candidate keeps" ? sized : integer, integer]);
        var rival = new Candidate(shape == "other position" ? [integer, sized] : [sized, integer]);
        var arguments = new Arguments([shape == "unknown argument" ? Array(unknown) : sized, integer]);
        IReadOnlyList<IRankedApplicant> rivals = shape == "no rivals" ? [] : [rival];

        Assert.Equal(drops, LengthErasure.DropsKeptLength(candidate, rivals, arguments, facts));
        if(shape is "candidate keeps" or "unknown argument")
        {
            Assert.Empty(rival.Visited);
        }
    }

    private sealed class Arguments(IReadOnlyList<IMistType> types) : ILengthArguments
    {
        public List<int> Visited { get; } = [];
        public int Count => types.Count;

        public IMistType TypeAt(int position)
        {
            Visited.Add(position);
            return types[position];
        }
    }

    private sealed class Candidate(IReadOnlyList<IMistType> targets) : IRankedApplicant
    {
        public List<int> Visited { get; } = [];
        public int TargetCount => targets.Count;
        public int? StatedTypeArity => null;
        public bool ErasesLengths => false;
        public bool RetypesArrays => false;
        public bool ReadsEnums => false;
        public bool Targeted => false;
        public int TypeParameterCount => 0;
        public bool HasPack => false;

        public IMistType Target(int argument)
        {
            Visited.Add(argument);
            return targets[argument];
        }

        public IMistType ParameterType(int argumentCount, int index)
        {
            throw new InvalidOperationException();
        }
    }

    private sealed class Facts : ILengthFacts
    {
        public Dictionary<IMistType, IMistType> Normalized { get; } = new(ReferenceEqualityComparer.Instance);
        public Dictionary<IMistType, IMistType> UnrefinedTypes { get; } = new(ReferenceEqualityComparer.Instance);
        public Dictionary<IMistType, IMistType> Inner { get; } = new(ReferenceEqualityComparer.Instance);
        public HashSet<IMistType> UnknownLengths { get; } = new(ReferenceEqualityComparer.Instance);
        public List<IMistType> NormalizationQuestions { get; } = [];
        public IReadOnlyList<ITypeParameter>? Parameters { get; set; }
        public bool Supported { get; set; } = true;
        public bool Within { get; set; }
        public bool ProjectedFits { get; set; }
        public int WithinQuestions { get; private set; }
        public bool Implicit { get; set; }
        public bool Classifies { get; set; }
        public int ClassificationQuestions { get; private set; }
        public IMistType UnknownResult { get; set; } = HandBuiltModel.Class("Unknown");
        public IMistType Constructed { get; } = HandBuiltModel.Class("Constructed");
        public IMistType? AskedDomain { get; private set; }
        public IMistType? MadeDefinition { get; private set; }
        public IMistType? MadeElement { get; private set; }
        public IMistType? MadeLength { get; private set; }
        public IMistType? Optional { get; private set; }
        public IMistType? ClassifiedFrom { get; private set; }
        public IMistType? ClassifiedTo { get; private set; }

        public IMistType NormalizedUnrefined(IMistType type)
        {
            NormalizationQuestions.Add(type);
            return Normalized.GetValueOrDefault(type, type);
        }

        public IMistType Unrefined(IMistType type)
        {
            return UnrefinedTypes.GetValueOrDefault(type, type);
        }

        public bool SupportsErasure(IMistType type)
        {
            return Supported;
        }

        public bool IsUnknown(IMistType type)
        {
            return UnknownLengths.Contains(type);
        }

        public IMistType? OptionalInner(IMistType type)
        {
            return Inner.GetValueOrDefault(type);
        }

        public IReadOnlyList<ITypeParameter>? Slots(IMistType type)
        {
            return Parameters;
        }

        public IMistType Unknown(IMistType domain)
        {
            AskedDomain = domain;
            return UnknownResult;
        }

        public IMistType Construct(IMistType type, IMistType element, IMistType size)
        {
            (MadeDefinition, MadeElement, MadeLength) = (type, element, size);
            return Constructed;
        }

        public IMistType WithVoids(IMistType unsized, IMistType optional)
        {
            Assert.Same(Constructed, unsized);
            Optional = optional;
            return unsized;
        }

        public bool IsWithin(IMistType from, IMistType to)
        {
            WithinQuestions++;
            return Within || (ReferenceEquals(from, Constructed) && ProjectedFits);
        }

        public bool IsImplicit(IMistType from, IMistType to)
        {
            return Implicit;
        }

        public bool ClassifiesImplicit(IMistType from, IMistType to)
        {
            ClassificationQuestions++;
            (ClassifiedFrom, ClassifiedTo) = (from, to);
            return Classifies;
        }
    }
}