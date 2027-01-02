using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class AsIsBindingTests
{
    [Fact]
    [Trait("Tier", "1")]
    public void OnlyTheSelectedAssemblySuppliesAsAndIsBinding()
    {
        var target = typeof(AsIsBindingTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(OperatorBinder).Assembly;

        Assert.All(
            [typeof(AsIsBinding), typeof(IAsIsSteps), typeof(AsConversions), typeof(AsClassification), typeof(IAsConversionFacts), typeof(ISlotValues), typeof(AsConversionKind)],
            type =>
            {
                Assert.Equal(target, type.Assembly.GetName().Name);
                Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
            });
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("unbound", "bind scrutinee failed pattern unresolved")]
    [InlineData("typed", "bind scrutinee failed pattern boolean test")]
    [InlineData("error", "bind scrutinee failed pattern pattern-failed failed boolean test")]
    [InlineData("error pattern-failed", "bind scrutinee failed pattern pattern-failed error")]
    [InlineData("error failed", "bind scrutinee failed pattern pattern-failed failed error")]
    [InlineData("typed failed pattern-failed", "bind scrutinee failed pattern boolean test")]
    public void AnIsTestSeparatesAFailedPatternFromAnUnresolvedOne(string state, string expected)
    {
        var steps = new Steps(state);

        _ = AsIsBinding.BindIs((IsExpressionRelationalNode)Relational("value is int"), steps);

        Assert.Equal(expected, string.Join(" ", steps.Calls));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("identity", "bind resolve make:Identity")]
    [InlineData("within", "bind resolve make:Widening")]
    [InlineData("unknown", "bind resolve lift make:Narrowing")]
    [InlineData("union", "bind resolve lift refine make:UnionExtraction")]
    [InlineData("unrelated", "bind resolve report error")]
    [InlineData("identity error-operand", "bind resolve error")]
    [InlineData("identity error-target", "bind resolve error")]
    public void AnAsConversionLiftsOnlyACheckedResultAndRefinesOnlyAnExtraction(string state, string expected)
    {
        var steps = new Steps(state);

        _ = AsIsBinding.BindAs((AsExpressionRelationalNode)Relational("value as int"), steps, steps.Facts);

        Assert.Equal(expected, string.Join(" ", steps.Calls));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("identity within", "Identity", "identity")]
    [InlineData("within union unknown", "Widening", "identity within")]
    [InlineData("union unknown", "UnionExtraction", "identity within optional match within")]
    [InlineData("union optional unknown", "Narrowing", "identity within optional erased unknown")]
    [InlineData("held", "Narrowing", "identity within erased unknown held")]
    [InlineData("unknown erased", null, "identity within erased")]
    [InlineData("", null, "identity within erased unknown held")]
    public void EachRelationIsAskedOnlyAfterTheStrongerOnesDecline(string state, string? kind, string expected)
    {
        var facts = new Facts(state);

        var classified = AsConversions.Classify(facts.Source, facts.Target, facts);

        Assert.Equal(kind, classified.Kind?.ToString());
        Assert.Same(kind == "UnionExtraction" ? facts.Matched : null, classified.Constituent);
        Assert.Equal(expected, string.Join(" ", facts.Calls));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("same", true)]
    [InlineData("other-enclosing", false)]
    [InlineData("no-enclosing", false)]
    [InlineData("other-definition", false)]
    [InlineData("missing-argument", false)]
    [InlineData("unequal-literals", false)]
    [InlineData("no-refinement", false)]
    [InlineData("dependent-pack", false)]
    public void AClosingIsTestedOnlyWhenEverySlotOfTheSameConstructionMayMatch(string difference, bool tested)
    {
        var slots = new HandBuiltSlots();
        var refined = new RefinementArgument(slots.Int, slots.Refinements.Between(slots.Int, 1, 5, "Low"), null);
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring"), "N", slots.Int);
        ring.TypeParametersList.Add(new TypeParameter("M", 1, ring.Scope, ring) { IsDependent = true, Domain = (MistType)slots.Int });
        if(difference == "dependent-pack")
        {
            ring.TypeParametersList[0].PackKind = TypePackKind.Unbracketed;
            ring.TypeParametersList[0].PackLength = 1;
        }

        var outer = HandBuiltModel.Class("Outer");
        var inside = slots.Closed(outer, slots.Int);
        var interner = slots.Refinements.Built.Interner;
        var source = interner.GetOrCreateConstructedType(ring, [difference == "no-refinement" ? slots.Literal(2) : refined, slots.Literal(7)], inside);
        var definition = difference == "other-definition" ? HandBuiltModel.Class("Ring") : ring;
        IMistType[] arguments = difference switch
        {
            "missing-argument" => [slots.Literal(3)],
            "unequal-literals" => [slots.Literal(3), slots.Literal(8)],
            _ => [slots.Literal(3), slots.Literal(7)],
        };
        var enclosing = difference switch
        {
            "other-enclosing" => slots.Closed(outer, slots.Refinements.String),
            "no-enclosing" => null,
            _ => inside,
        };
        var target = interner.GetOrCreateConstructedType(definition, arguments, enclosing);

        Assert.Equal(tested ? AsConversionKind.Narrowing : null, OperatorBinder.Classify(source, target).Kind);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("choice as Small", true)]
    [InlineData("number as Small", false)]
    public void OnlyAnExtractionRepeatsTheRefinementOfItsTarget(string text, bool refined)
    {
        var f = new BindingFragments();
        var small = f.BuildAlias("Small", "type Small = int < 10;").AliasedType!;
        _ = f.Local("number", UnknownType.Instance);
        _ = f.Local("choice", f.Built.Interner.GetOrCreateUnionType([small, f.Built.Type("String")]));

        var bound = Assert.IsType<AsExpression>(Bind(f, text));

        Assert.Equal(refined, bound.Refinement is not null);
        Assert.Same(refined ? small : null, bound.Constituent);
        Assert.Same(small, bound.TargetType);
        Assert.Empty(f.Diagnostics.Admitted);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("source is int")]
    [InlineData("source as int")]
    [InlineData("source as string")]
    public void TheEnclosingTargetIsRestoredAfterTheOperandIsBound(string text)
    {
        var f = new BindingFragments();
        var expected = f.Built.Type("Boolean");
        _ = f.Local("source", f.Built.Type("Int32"));

        using(f.Binding.PushTargetType(expected))
        {
            var bound = Bind(f, text);

            Assert.Same(expected, f.Binding.TargetType);
            if(bound is IsPatternExpression test)
            {
                Assert.Same(expected, test.Type);
                Assert.Same(f.Scope.Locals["source"], Assert.IsType<LocalReferenceExpression>(test.Scrutinee).Local);
            }
        }

        Assert.Equal(text.EndsWith("string", StringComparison.Ordinal) ? ["MIST0403"] : [], f.Diagnostics.Admitted.Select(report => report.Descriptor.Number.Value));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("new() is var made")]
    [InlineData("new() as unknown")]
    public void AnOperandThatNeedsATargetIsNotGivenTheEnclosingOne(string text)
    {
        var f = new BindingFragments();

        using(f.Binding.PushTargetType(f.DeclareClass("Widget")))
        {
            _ = Bind(f, text);
        }

        Assert.Equal(["MIST0378"], f.Diagnostics.Admitted.Select(report => report.Descriptor.Number.Value));
    }

    private static Expression Bind(BindingFragments f, string text)
    {
        return ExpressionBinder.BindExpression(ParsedSyntax.Expression(text), f.Binding, f.Builder);
    }

    private static RelationalNode Relational(string text)
    {
        return ((AssignmentFormExpressionNode)ParsedSyntax.Expression(text)).Assignment.Target.Left.Left.Left.Left;
    }

    private sealed class Steps(string state) : IAsIsSteps, IFailureValue, IArmPattern
    {
        private readonly string[] states = state.Split(' ');
        private readonly IMistType target = HandBuiltModel.Class("Target");

        public Facts Facts { get; } = new(state);

        public List<string> Calls { get; } = [];

        public IMistType Type => Has("error-operand") ? ErrorType.Instance : Facts.Source;

        public IMistType NarrowedType => Has("error") ? ErrorType.Instance : target;

        private bool Has(string name)
        {
            return states.Contains(name);
        }

        private Steps Called(string name)
        {
            Calls.Add(name);
            return this;
        }

        public IFailureValue BindOperand(BitwiseOrNode node, IMistType? expected)
        {
            Assert.Null(expected);
            return Called("bind");
        }

        public bool IsFailed(IFailureValue value)
        {
            _ = Called("failed");
            return Has("failed");
        }

        public bool IsError(IMistType subject)
        {
            return subject is ErrorType;
        }

        public IFailureValue Unresolved(RelationalNode node)
        {
            return Called("unresolved");
        }

        public IFailureValue Error(RelationalNode node)
        {
            return Called("error");
        }

        public IFailureValue Scrutinee(IFailureValue value, PatternNode pattern)
        {
            return Called("scrutinee");
        }

        public IArmPattern? BindPattern(PatternNode node, IFailureValue scrutinee, bool isScrutineeFailed)
        {
            Assert.Equal(Has("failed"), isScrutineeFailed);
            _ = Called("pattern");
            return Has("unbound") ? null : this;
        }

        public bool IsPatternFailed(IArmPattern pattern)
        {
            _ = Called("pattern-failed");
            return Has("pattern-failed");
        }

        public IMistType BooleanType()
        {
            _ = Called("boolean");
            return target;
        }

        public IFailureValue MakeTest(IsExpressionRelationalNode node, IFailureValue scrutinee, IArmPattern pattern, IMistType resultType)
        {
            return Called("test");
        }

        public IMistType ResolveTarget(TypeReferenceNode node)
        {
            _ = Called("resolve");
            return Has("error-target") ? ErrorType.Instance : target;
        }

        public void ReportUnrelated(AsExpressionRelationalNode node, IMistType source, IMistType reported)
        {
            Assert.Same(target, reported);
            _ = Called("report");
        }

        public IMistType LiftOptional(IMistType lifted)
        {
            _ = Called("lift");
            return lifted;
        }

        public IArmPattern? TestRefinement(IMistType tested, AsExpressionRelationalNode node)
        {
            return Called("refine");
        }

        public IFailureValue MakeConversion(
            AsExpressionRelationalNode node, IFailureValue operand, IMistType converted, AsConversionKind kind,
            IMistType? constituent, IMistType resultType, IArmPattern? refinement)
        {
            Assert.Equal(kind == AsConversionKind.UnionExtraction, refinement is not null);
            return Called($"make:{kind}");
        }
    }

    private sealed class Facts : IAsConversionFacts
    {
        private readonly string[] states;

        public Facts(string state)
        {
            states = state.Split(' ');
            Matched = HandBuiltModel.Class("Matched");
            Source = states.Contains("union") ? new UnionType([Matched, HandBuiltModel.Class("Other")]) : HandBuiltModel.Class("Source");
        }

        public List<string> Calls { get; } = [];
        public IMistType Source { get; }
        public IMistType Target { get; } = HandBuiltModel.Class("Target");
        public IMistType Matched { get; }

        private bool Ask(string name, bool answer)
        {
            Calls.Add(name);
            return answer;
        }

        public bool IsIdentity(IMistType source, IMistType target)
        {
            return Ask("identity", states.Contains("identity"));
        }

        public bool IsWithinAsItself(IMistType source, IMistType target)
        {
            return Ask("within", ReferenceEquals(source, Source) && states.Contains("within"));
        }

        public bool IsHeldAsItself(IMistType source, IMistType target)
        {
            return Ask("held", states.Contains("held"));
        }

        public bool IsOptional(IUnionType union)
        {
            return Ask("optional", states.Contains("optional"));
        }

        public IMistType? MatchConstituent(IUnionType union, IMistType target)
        {
            Calls.Add("match");
            return Matched;
        }

        public bool RequiresErasedQualification(IMistType source, IMistType target)
        {
            return Ask("erased", states.Contains("erased"));
        }

        public bool IsUnknown(IMistType subject)
        {
            return Ask("unknown", states.Contains("unknown"));
        }

        public bool IsRefinement(IMistType argument)
        {
            throw new NotSupportedException();
        }

        public object? LiftedValue(IMistType argument)
        {
            throw new NotSupportedException();
        }

        public ISlotValues? ValuesOf(IMistType argument)
        {
            throw new NotSupportedException();
        }

        public bool IsDependent(ITypeParameter slot)
        {
            throw new NotSupportedException();
        }

        public bool IsPack(ITypeParameter slot)
        {
            throw new NotSupportedException();
        }

        public bool IsOfMethod(ITypeParameter slot)
        {
            throw new NotSupportedException();
        }
    }
}