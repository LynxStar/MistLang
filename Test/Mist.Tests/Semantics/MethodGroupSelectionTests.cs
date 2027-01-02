using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using ParameterModifier = Mist.ProgramModel.Model.Enums.ParameterModifier;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class MethodGroupSelectionTests
{
    [Fact]
    public void HelperContractsComeFromTheSelectedCompilerTarget()
    {
        var selected = typeof(MethodGroupSelectionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        Assert.All(new[] { typeof(MethodGroupSelection), typeof(MethodGroupChoice), typeof(IMethodGroupClosing), typeof(IMethodGroupSelectionFacts) },
            type => Assert.Equal(selected, type.Assembly.GetName().Name));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void SearchStopsAtTheFirstAdmittedPass(int winningPass)
    {
        var facts = new Facts { WinningPass = winningPass };

        var selected = MethodGroupSelection.Select(facts.Target, facts);

        Assert.Same(winningPass % 4 >= 2 ? facts.Fallback : facts.Method, selected.Winner!.Method);
        Assert.Equal(Enumerable.Range(0, winningPass + 1).Select(pass => pass % 4 >= 2), facts.Searches);
        Assert.Equal(winningPass + 1, facts.Closings);
        Assert.Equal(new[] { "hidden", "refused", "specific" }, facts.Filters);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyEverySecondPassAsksForProof(bool byReturn)
    {
        var facts = new Facts();
        (byReturn ? facts.ReturnTypes : facts.ParameterTypes)[facts.Method] = facts.Other;
        (byReturn ? facts.ReturnTypes : facts.ParameterTypes)[facts.Fallback] = facts.Other;

        Assert.Empty(MethodGroupSelection.Select(facts.Target, facts).Matches);

        Assert.Equal(new[] { 1, 3, 5, 7 }, facts.ProofPasses);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ExactCandidateWinsBeforeProofIsAskedInEitherList(bool lessSpecific, bool byReturn)
    {
        var facts = new Facts { ProvesAll = true };
        (byReturn ? facts.ReturnTypes : facts.ParameterTypes)[facts.Method] = facts.Other;
        IReadOnlyList<IMethod> both = [facts.Method, facts.Fallback];
        facts.Primary = lessSpecific ? [] : both;
        facts.LessSpecific = lessSpecific ? both : [];

        Assert.Same(facts.Fallback, MethodGroupSelection.Select(facts.Target, facts).Winner?.Method);
        Assert.Empty(facts.ProofPasses);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReturnThatOwesProofClosesOnlyInAProofPass(bool proof)
    {
        var facts = new Facts { ProvesAll = true };

        Assert.Equal(proof, MethodGroupSelection.Close(facts.Method, [facts.Type], facts.Other, proof, facts) is not null);
        Assert.Equal(proof ? 1 : 0, facts.Proofs);
    }

    [Fact]
    public void FixedArityBreaksAReturnDifferenceOnlyWhenNoResultIsExpected()
    {
        var facts = new Facts { ProvesAll = true };
        facts.FixedMethod = facts.Method;
        facts.Primary = [facts.Method, facts.Fallback];
        facts.ReturnTypes[facts.Fallback] = facts.Other;

        Assert.Same(facts.Type, MethodGroupSelection.ResultType([facts.Type], facts, false));

        facts.ParameterTypes[facts.Method] = facts.Other;
        facts.ParameterTypes[facts.Fallback] = facts.Other;
        Assert.True(MethodGroupSelection.Select(facts.Target, facts).Ambiguous);
    }

    [Fact]
    public void DeferralIsRemovedOnlyAfterBothCandidateListsAndProofModes()
    {
        var facts = new Facts { Deferring = true };

        Assert.Same(facts.Method, MethodGroupSelection.Select(facts.Target, facts).Winner!.Method);

        Assert.Equal(new[] { false, false, true, true, false }, facts.Searches);
        Assert.Equal(4, facts.Deferrals);
    }

    [Fact]
    public void FiltersDoNotReopenAnAdmittedSearch()
    {
        var facts = new Facts { HideAll = true };

        var selected = MethodGroupSelection.Select(facts.Target, facts);

        Assert.Null(selected.Winner);
        Assert.False(selected.Ambiguous);
        _ = Assert.Single(facts.Searches);
        Assert.Equal(new[] { "hidden", "refused", "specific" }, facts.Filters);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ProofIsDirectionalAndRefParametersNeverMatch(bool proof, bool byRef)
    {
        var facts = new Facts();
        var declared = new Parameter("p", facts.Other, new ParameterModifier(false, byRef, OwnershipKind.Unrestricted));
        facts.ProofFrom = facts.Type;
        facts.ProofTo = facts.Other;

        Assert.Equal(proof && !byRef, MethodGroupSelection.ParametersMatch([declared], [facts.Type], proof, facts));
        Assert.False(MethodGroupSelection.ParametersMatch([declared], [], proof, facts));
        Assert.Equal(proof && !byRef ? 1 : 0, facts.Proofs);
    }

    [Theory]
    [InlineData("stated-arity")]
    [InlineData("inference")]
    [InlineData("ref-return")]
    [InlineData("ref-parameter")]
    [InlineData("parameter-type")]
    [InlineData("parameter-count")]
    [InlineData("result")]
    public void RejectedClosingsRespectTheEvaluationBoundary(string refusal)
    {
        var facts = new Facts();
        if(refusal is "stated-arity" or "inference")
        {
            facts.Method.TypeParametersList.Add(new TypeParameter("T", 0, new Scope(null), null));
            facts.Stated = refusal == "stated-arity" ? [] : null;
            facts.Inferred = null;
        }

        var method = refusal == "ref-return"
            ? new Method("M", facts.Type, [], new MemberModifiers { IsRef = true })
            : facts.Method;
        facts.ClosedParameters = refusal switch
        {
            "ref-parameter" => [new Parameter("p", facts.Type, new ParameterModifier(false, true, OwnershipKind.Unrestricted))],
            "parameter-type" => [new Parameter("p", facts.Other)],
            "parameter-count" => [],
            _ => [new Parameter("p", facts.Type)],
        };

        Assert.Null(MethodGroupSelection.Close(method, [facts.Type], facts.Other, false, facts));
        Assert.Equal(refusal is "stated-arity" or "inference" ? 0 : 1, facts.Closings);
        Assert.Equal(refusal == "result" ? 1 : 0, facts.ReturnReads);
        Assert.Equal(refusal == "inference" ? 1 : 0, facts.Inferences);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericClosingUsesStatedArgumentsBeforeResultAwareInference(bool stated)
    {
        var facts = new Facts();
        facts.Method.TypeParametersList.Add(new TypeParameter("T", 0, new Scope(null), null));
        facts.Stated = stated ? [facts.Other] : null;
        facts.Inferred = [facts.Type];
        facts.ProofFrom = facts.Type;
        facts.ProofTo = facts.Other;

        Assert.NotNull(MethodGroupSelection.Close(facts.Method, [facts.Type], facts.Other, true, facts));
        Assert.Equal(stated ? 0 : 1, facts.Inferences);
        Assert.Same(stated ? facts.Stated : facts.Inferred, facts.ClosingArguments);
        if(!stated)
        {
            Assert.Same(facts.Other, facts.InferenceResult);
        }

        Assert.Equal(1, facts.ReturnReads);
        Assert.Equal(1, facts.Proofs);
    }

    [Fact]
    public void RefusalEvidenceVisitsBothGroupsExactlyBeforeProofAndKeepsOrder()
    {
        var facts = new Facts { IsEnumRefused = true };

        var refused = MethodGroupSelection.RefusedByEnum([facts.Type], facts.Type, facts);

        Assert.Equal(new[] { false, true, false, true }, facts.Searches);
        Assert.Equal(new IMethod[] { facts.Method, facts.Fallback, facts.Method, facts.Fallback }, refused.Select(match => match.Method));
        Assert.Equal(4, facts.EnumChecks);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RefusalEvidenceAsksForProofOnlyAfterBothExactPasses(bool byReturn)
    {
        var facts = new Facts { IsEnumRefused = true, ProvesAll = true };
        (byReturn ? facts.ReturnTypes : facts.ParameterTypes)[facts.Method] = facts.Other;
        (byReturn ? facts.ReturnTypes : facts.ParameterTypes)[facts.Fallback] = facts.Other;

        var refused = MethodGroupSelection.RefusedByEnum([facts.Type], facts.Type, facts);

        Assert.Equal(new IMethod[] { facts.Method, facts.Fallback }, refused.Select(match => match.Method));
        Assert.Equal(new[] { 2, 3 }, facts.ProofPasses);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EnumAdmissionIsOptInAndUsesTheFirstRefusal(bool admits)
    {
        var facts = new Facts { HideAll = true, IsEnumRefused = true };
        var admitted = new List<IMethodGroupClosing>();

        Assert.Equal(admits, MethodGroupSelection.Accepts(facts.Target, facts, admits ? admitted.Add : null));
        if(admits)
        {
            Assert.Same(facts.Method, Assert.Single(admitted).Method);
        }
        else
        {
            Assert.Empty(admitted);
        }

        Assert.Equal(admits ? 4 : 0, facts.EnumChecks);
    }

    [Fact]
    public void AmbiguityDoesNotBecomeEnumAdmissionButResultInferenceMayReadRefusedEvidence()
    {
        var facts = new Facts { Duplicate = true, IsEnumRefused = true };

        Assert.True(MethodGroupSelection.Select(facts.Target, facts).Ambiguous);
        Assert.False(MethodGroupSelection.Accepts(facts.Target, facts, _ => Assert.Fail("Ambiguity cannot admit a refusal")));
        Assert.Equal(0, facts.EnumChecks);
        Assert.Null(MethodGroupSelection.ResultType([facts.Type], facts, false));
        Assert.Same(facts.Type, MethodGroupSelection.ResultType([facts.Type], facts, true));
        Assert.Equal(8, facts.EnumChecks);
    }

    [Fact]
    public void NonFunctionTargetsDoNotSearchAndUniqueAdmissionDoesNotProbeRefusals()
    {
        var facts = new Facts { IsEnumRefused = true };
        Assert.Null(MethodGroupSelection.Select(null, facts).Winner);
        Assert.Null(MethodGroupSelection.Select(facts.Type, facts).Winner);
        Assert.Null(MethodGroupSelection.Refused(null, facts));
        Assert.Empty(facts.Searches);
        Assert.True(MethodGroupSelection.Accepts(facts.Target, facts, _ => Assert.Fail("A winner needs no refusal")));
        Assert.Equal(0, facts.EnumChecks);
    }

    [Theory]
    [InlineData(true, false, false, false, true)]
    [InlineData(false, false, true, true, false)]
    [InlineData(false, true, true, true, true)]
    [InlineData(false, true, false, true, false)]
    [InlineData(false, true, true, false, false)]
    public void SignaturePreferenceRequiresClosedIdentityUnlessSpecificityAlreadyWins(
        bool moreSpecific, bool fixedArity, bool sameParameters, bool sameReturn, bool expected)
    {
        var facts = new Facts { Specific = moreSpecific, Fixed = fixedArity };
        var left = new Closing(facts.Method, [new Parameter("p", facts.Type)], facts.Type, facts);
        var right = new Closing(facts.Fallback, [new Parameter("p", sameParameters ? facts.Type : facts.Other)], sameReturn ? facts.Type : facts.Other, facts);

        Assert.Equal(expected, MethodGroupSelection.BeatsOnSignature(left, right, true, facts));
        if(!sameReturn && sameParameters && fixedArity)
        {
            Assert.True(MethodGroupSelection.BeatsOnSignature(left, right, false, facts));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SignaturePreferenceComparesEveryParameter(bool sameLast)
    {
        var facts = new Facts { Fixed = true };
        var left = new Closing(facts.Method, [new Parameter("p", facts.Type), new Parameter("q", facts.Type)], facts.Type, facts);
        var right = new Closing(facts.Fallback, [new Parameter("p", facts.Type), new Parameter("q", sameLast ? facts.Type : facts.Other)], facts.Type, facts);

        Assert.Equal(sameLast, MethodGroupSelection.BeatsOnSignature(left, right, true, facts));
    }

    private sealed class Closing(IMethod method, IReadOnlyList<IParameter> parameters, IMistType result, Facts facts) : IMethodGroupClosing
    {
        public IMethod Method { get; } = method;
        public IReadOnlyList<IParameter> Parameters { get; } = parameters;
        public IMistType ReturnType
        {
            get
            {
                facts.ReturnReads++;
                return result;
            }
        }
    }

    private sealed class Facts : IMethodGroupSelectionFacts
    {
        public IMistType Type { get; } = HandBuiltModel.Class("Value");
        public IMistType Other { get; } = HandBuiltModel.Class("Other");
        public Method Method { get; }
        public Method Fallback { get; }
        public IFunctionType Target => new FunctionType([Type], Type);
        public int? StatedTypeArity => Stated?.Count;
        public IReadOnlyList<IMistType>? Stated { get; set; }
        public IReadOnlyList<IMistType>? Inferred { get; set; }
        public IReadOnlyList<IMistType>? ClosingArguments { get; private set; }
        public IMistType? InferenceResult { get; private set; }
        public IReadOnlyList<IParameter>? ClosedParameters { get; set; }
        public Dictionary<IMethod, IMistType> ParameterTypes { get; } = [];
        public Dictionary<IMethod, IMistType> ReturnTypes { get; } = [];
        public IReadOnlyList<IMethod>? Primary { get; set; }
        public IReadOnlyList<IMethod>? LessSpecific { get; set; }
        public IMethod? FixedMethod { get; set; }
        public bool ProvesAll { get; init; }
        public IMistType? ProofFrom { get; set; }
        public IMistType? ProofTo { get; set; }
        public int WinningPass { get; init; }
        public bool Deferring { get; init; }
        public int Deferrals { get; private set; }
        public bool HideAll { get; init; }
        public bool Duplicate { get; init; }
        public bool IsEnumRefused { get; init; }
        public bool Specific { get; init; }
        public bool Fixed { get; init; }
        public List<bool> Searches { get; } = [];
        public List<string> Filters { get; } = [];
        public int Closings { get; private set; }
        public int Inferences { get; private set; }
        public int ReturnReads { get; set; }
        public List<int> ProofPasses { get; } = [];
        public int Proofs => ProofPasses.Count;
        public int EnumChecks { get; private set; }

        public Facts()
        {
            Method = new Method("M", Type, [], new MemberModifiers());
            Fallback = new Method("Fallback", Type, [], new MemberModifiers());
        }

        public IReadOnlyList<IMethod> Candidates(bool lessSpecific)
        {
            Searches.Add(lessSpecific);
            if((lessSpecific ? LessSpecific : Primary) is { } listed)
            {
                return listed;
            }

            var method = lessSpecific ? Fallback : Method;
            return Duplicate ? [method, Fallback] : [method];
        }

        public IReadOnlyList<IMistType>? StatedArguments(IMethod candidate)
        {
            return Stated;
        }

        public IReadOnlyList<IMistType>? Infer(IMethod candidate, IReadOnlyList<IMistType> parameters, IMistType? result)
        {
            Inferences++;
            InferenceResult = result;
            return Inferred;
        }

        public IMethodGroupClosing Close(IMethod candidate, IReadOnlyList<IMistType>? arguments)
        {
            Closings++;
            ClosingArguments = arguments;
            return new Closing(candidate, ClosedParameters ?? [new Parameter("p", ParameterTypes.GetValueOrDefault(candidate, Type))],
                ReturnTypes.GetValueOrDefault(candidate, Type), this);
        }

        public bool Same(IMistType declared, IMistType expected)
        {
            return ReferenceEquals(declared, expected);
        }

        public bool Proven(IMistType origin, IMistType destination)
        {
            ProofPasses.Add(Searches.Count - 1);
            return ProvesAll || (ReferenceEquals(origin, ProofFrom) && ReferenceEquals(destination, ProofTo));
        }

        public bool Breaks(IMethodGroupClosing candidate, IReadOnlyList<IMethodGroupClosing> rivals)
        {
            return !Deferring && WinningPass > 0 && Searches.Count - 1 != WinningPass;
        }

        public bool Defers(IMethodGroupClosing candidate, IReadOnlyList<IMethodGroupClosing> rivals)
        {
            Deferrals++;
            return Deferring;
        }

        public IReadOnlyList<IMethodGroupClosing> WithoutHidden(IReadOnlyList<IMethodGroupClosing> candidates)
        {
            Filters.Add("hidden");
            return HideAll ? [] : candidates;
        }

        public IReadOnlyList<IMethodGroupClosing> WithoutRefusedRivals(IReadOnlyList<IMethodGroupClosing> candidates)
        {
            Filters.Add("refused");
            return candidates;
        }

        public IReadOnlyList<IMethodGroupClosing> MostSpecific(IReadOnlyList<IMethodGroupClosing> candidates)
        {
            Filters.Add("specific");
            return candidates;
        }

        public bool MoreSpecific(IMethodGroupClosing left, IMethodGroupClosing right)
        {
            return Specific;
        }

        public bool PrefersFixed(IMethodGroupClosing left, IMethodGroupClosing right, int? statedTypeArity)
        {
            return Fixed || (FixedMethod is not null && ReferenceEquals(left.Method, FixedMethod));
        }

        public bool RefusedEnum(IMethodGroupClosing candidate)
        {
            EnumChecks++;
            return IsEnumRefused;
        }
    }
}