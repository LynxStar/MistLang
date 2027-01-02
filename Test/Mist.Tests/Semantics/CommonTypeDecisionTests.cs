using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class CommonTypeDecisionTests
{
    [Fact]
    public void DecisionsAndResultsComeFromTheSelectedAssembly()
    {
        var selected = typeof(CommonTypeDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        Assert.All(
            [typeof(CommonTypeDecision), typeof(ICommonTypeContext), typeof(CommonTypeTarget), typeof(CommonTypeDisagreement)],
            type => Assert.Equal(selected, type.Assembly.GetName().Name));
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("failed")]
    [InlineData("unfinished")]
    [InlineData("identical")]
    public void FailureFilteringAndReferenceEqualityPrecedeExpansion(string kind)
    {
        var type = HandBuiltModel.Class("Kept");
        var context = new Context(kind == "empty" ? [] : [type, kind == "unfinished" ? ErrorType.Instance : type]);
        if(kind == "failed")
        {
            context.Failed.UnionWith([0, 1]);
        }

        Assert.Same(kind == "identical" ? type : ErrorType.Instance, CommonTypeDecision.Infer(context));
        Assert.Empty(context.Normalizations);
    }

    [Fact]
    public void ClosureNormalizesAndDeduplicatesBeforeExpandingCycles()
    {
        var left = HandBuiltModel.Class("Left");
        var right = HandBuiltModel.Class("Right");
        var target = HandBuiltModel.Class("Target");
        var alias = HandBuiltModel.Class("Alias");
        var copy = HandBuiltModel.Class("Copy");
        var context = new Context([left, right]);
        context.NormalizedTypes.Add(alias, target);
        _ = context.Identities.Add((target, copy));
        context.BaseTypes.Add(left, [alias, copy, ErrorType.Instance]);
        context.BaseTypes.Add(right, [target]);
        context.BaseTypes.Add(target, [left]);
        context.Implicit.UnionWith([(left, target), (right, target)]);

        Assert.Same(target, CommonTypeDecision.Infer(context));
        Assert.Equal([left, right, target], context.Expanded);
    }

    [Theory]
    [InlineData("unique", "First")]
    [InlineData("narrower", "First")]
    [InlineData("incomparable", null)]
    [InlineData("equivalent", null)]
    [InlineData("cycle", null)]
    public void SelectionRequiresExactlyOneUnbeatenCandidate(string relation, string? expected)
    {
        var left = HandBuiltModel.Class("Left");
        var right = HandBuiltModel.Class("Right");
        var first = HandBuiltModel.Class("First");
        var second = HandBuiltModel.Class("Second");
        var third = HandBuiltModel.Class("Third");
        var context = new Context([left, right]);
        context.BaseTypes.Add(left, [second, first, third]);
        foreach(var target in new[] { first, second, third })
        {
            context.Implicit.UnionWith([(left, target), (right, target)]);
        }

        if(relation == "unique")
        {
            context.Free.UnionWith([(first, second), (first, third)]);
        }
        else if(relation == "narrower")
        {
            context.Narrower.UnionWith([(first, second), (first, third)]);
        }
        else if(relation == "equivalent")
        {
            context.Free.UnionWith([(first, second), (second, first), (first, third), (third, first), (second, third), (third, second)]);
        }
        else if(relation == "cycle")
        {
            context.Narrower.UnionWith([(first, second), (second, third), (third, first)]);
        }

        Assert.Equal(expected, CommonTypeDecision.Infer(context)?.Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyOriginalSourcesSeedDeclaredImplicitResults(bool implicitOperator)
    {
        var left = HandBuiltModel.Class("Left");
        var right = HandBuiltModel.Class("Right");
        var target = HandBuiltModel.Class("Target");
        var chained = HandBuiltModel.Class("Chained");
        var alias = HandBuiltModel.Class("Alias");
        var context = new Context([alias, right]);
        context.NormalizedTypes.Add(alias, left);
        context.Declarations.Add(left, [new CommonTypeTarget(target, implicitOperator)]);
        context.Declarations.Add(target, [new CommonTypeTarget(chained, true)]);
        context.Implicit.UnionWith([(alias, target), (right, target), (alias, chained), (right, chained)]);

        Assert.Same(implicitOperator ? target : null, CommonTypeDecision.Infer(context));
        Assert.Equal([left, right], context.DeclaredSources);
    }

    [Fact]
    public void NumericExpansionResolvesOnlyWideningEdges()
    {
        var left = HandBuiltModel.Class("Left");
        var right = HandBuiltModel.Class("Right");
        var target = HandBuiltModel.Class("Target");
        var context = new Context([left, right]) { Primitives = [right, target] };
        _ = context.Numeric.Add((left, 1));
        context.Implicit.UnionWith([(left, target), (right, target)]);

        Assert.Same(target, CommonTypeDecision.Infer(context));
        Assert.Equal([1], context.ResolvedPrimitives);
    }

    [Theory]
    [InlineData("constraint")]
    [InlineData("refined")]
    [InlineData("enum")]
    public void SpecialSourcesExpandBeforeNominalBases(string shape)
    {
        var target = HandBuiltModel.Class("Target");
        var other = HandBuiltModel.Class("Other");
        IMistType source;
        if(shape == "constraint")
        {
            var parameter = new TypeParameter("T", 0, HandBuiltModel.Class("Owner").Scope, null);
            parameter.ConstraintsList.Add(new KeywordConstraint(ProgramModel.Model.Enums.TypeParameterConstraintKind.Class));
            parameter.ConstraintsList.Add(new TypeConstraint(target));
            source = parameter;
        }
        else
        {
            source = shape == "refined" ? new RefinedType(target, HandBuiltModel.Node()) : HandBuiltModel.Class("Enum");
        }

        var context = new Context([source, other]);
        if(shape == "enum")
        {
            context.EnumTypes.Add(source, target);
        }

        context.Implicit.UnionWith([(source, target), (other, target)]);

        Assert.Same(target, CommonTypeDecision.Infer(context));
        Assert.DoesNotContain(source, context.Expanded);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TupleFallbackRunsOnlyAfterOrdinaryApplicabilityIsEmpty(bool ordinary)
    {
        var left = HandBuiltModel.Class("Left");
        var right = HandBuiltModel.Class("Right");
        var target = HandBuiltModel.Class("Target");
        var context = new Context([left, right]);
        context.BaseTypes.Add(left, [target]);
        _ = context.Tuples.Add(0);
        _ = context.TupleTargets.Add((0, target));
        _ = context.Implicit.Add((right, target));
        if(ordinary)
        {
            _ = context.Implicit.Add((left, target));
        }

        Assert.Same(target, CommonTypeDecision.Infer(context));
        Assert.Equal(ordinary ? 0 : 2, context.TupleChecks.Count);
    }

    [Fact]
    public void DisagreementKeepsOriginalSoundOrderAndSkipsIdentityDuplicates()
    {
        var failed = HandBuiltModel.Class("Failed");
        var first = HandBuiltModel.Class("First");
        var identical = HandBuiltModel.Class("Identical");
        var other = HandBuiltModel.Class("Other");
        var context = new Context([failed, first, identical, other, failed]);
        _ = context.Failed.Add(0);
        _ = context.Identities.Add((first, identical));
        context.NormalizedTypes.Add(first, other);

        var disagreement = Assert.IsType<CommonTypeDisagreement>(CommonTypeDecision.Disagreement(context));

        Assert.Same(first, disagreement.First);
        Assert.Same(other, disagreement.Other);
        Assert.Empty(context.Normalizations);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("failed")]
    [InlineData("identical")]
    public void InputsWithoutDistinctSoundTypesHaveNoDisagreement(string kind)
    {
        var first = HandBuiltModel.Class("First");
        var context = new Context(kind == "empty" ? [] : [first, first]);
        if(kind == "failed")
        {
            context.Failed.UnionWith([0, 1]);
        }

        Assert.Null(CommonTypeDecision.Disagreement(context));
    }

    private sealed class Context(IReadOnlyList<IMistType> types) : ICommonTypeContext
    {
        public HashSet<int> Failed { get; } = [];
        public HashSet<int> Tuples { get; } = [];
        public HashSet<(int, IMistType)> TupleTargets { get; } = [];
        public List<(int, IMistType)> TupleChecks { get; } = [];
        public HashSet<(IMistType, IMistType)> Identities { get; } = [];
        public HashSet<(IMistType, IMistType)> Implicit { get; } = [];
        public HashSet<(IMistType, IMistType)> Free { get; } = [];
        public HashSet<(IMistType, IMistType)> Narrower { get; } = [];
        public Dictionary<IMistType, IMistType> NormalizedTypes { get; } = [];
        public Dictionary<IMistType, IMistType> EnumTypes { get; } = [];
        public Dictionary<IMistType, IReadOnlyList<IMistType>> BaseTypes { get; } = [];
        public Dictionary<IMistType, IReadOnlyList<CommonTypeTarget>> Declarations { get; } = [];
        public List<IMistType> Normalizations { get; } = [];
        public List<IMistType> Expanded { get; } = [];
        public List<IMistType> DeclaredSources { get; } = [];
        public IReadOnlyList<IMistType> Primitives { get; init; } = [];
        public HashSet<(IMistType, int)> Numeric { get; } = [];
        public List<int> ResolvedPrimitives { get; } = [];
        public int Count => types.Count;
        public IMistType FailureType => ErrorType.Instance;
        public int PrimitiveCount => Primitives.Count;

        public IMistType Type(int index)
        {
            return types[index];
        }

        public bool IsFailed(int index)
        {
            return Failed.Contains(index);
        }

        public bool IsTupleLiteral(int index)
        {
            return Tuples.Contains(index);
        }

        public bool IsError(IMistType type)
        {
            return ReferenceEquals(type, FailureType);
        }

        public bool IsIdentity(IMistType left, IMistType right)
        {
            return Identities.Contains((left, right));
        }

        public bool IsImplicit(IMistType source, IMistType target)
        {
            return Implicit.Contains((source, target));
        }

        public bool IsFree(IMistType source, IMistType target)
        {
            return Free.Contains((source, target));
        }

        public bool IsNarrower(IMistType source, IMistType target)
        {
            return Narrower.Contains((source, target));
        }

        public IMistType? EnumUnderlying(IMistType type)
        {
            return EnumTypes.GetValueOrDefault(type);
        }

        public bool WidensNumerically(IMistType source, int primitive)
        {
            return Numeric.Contains((source, primitive));
        }

        public bool AcceptsTuple(int index, IMistType target)
        {
            TupleChecks.Add((index, target));
            return TupleTargets.Contains((index, target));
        }

        public IMistType Normalized(IMistType type)
        {
            Normalizations.Add(type);
            return NormalizedTypes.GetValueOrDefault(type, type);
        }

        public IReadOnlyList<CommonTypeTarget> DeclaredOn(IMistType type)
        {
            DeclaredSources.Add(type);
            return Declarations.GetValueOrDefault(type, []);
        }

        public IReadOnlyList<IMistType> Bases(IMistType type)
        {
            Expanded.Add(type);
            return BaseTypes.GetValueOrDefault(type, []);
        }

        public IMistType Primitive(int index)
        {
            ResolvedPrimitives.Add(index);
            return Primitives[index];
        }
    }
}