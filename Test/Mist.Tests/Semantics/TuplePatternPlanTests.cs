using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class TuplePatternPlanTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, "read0 bind0 read1 bind1")]
    [InlineData(false, "bind0 match0 bind1")]
    public void MissingElementStopsBeforeAnyFurtherReadOrMatch(bool pack, string expected)
    {
        var steps = new StoppingSteps();
        var type = UnknownType.Instance;
        if(pack)
        {
            Assert.Null(TuplePatternPlan.OpenPack(3, index =>
            {
                steps.Events.Add($"read{index}");
                return type;
            }, steps));
        }
        else
        {
            var input = new UnionType([new TupleType([type, type, type]), new TupleType([type, type])]);
            Assert.Null(TuplePatternPlan.Correlate(input, 3, ErrorType.Instance, steps));
        }

        Assert.Equal(expected, string.Join(" ", steps.Events));
        var target = GetType().Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        Assert.Equal(target, typeof(TuplePatternPlan).Assembly.GetName().Name);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void SuccessiveDiscriminantsPreserveTheSurvivingPayloadRefinement()
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        var low = Tag(integer, ComparisonKind.LessThan, "Low");
        var high = Tag(integer, ComparisonKind.GreaterThan, "High");
        var chosen = new TupleType([low, high, low]);
        var input = new UnionType([new TupleType([high, high, text]), new TupleType([low, low, text]), chosen]);

        var bound = Assert.IsType<TuplePattern>(f.BindPattern("(1, 3, var kept)", input));

        Assert.Same(chosen, bound.Constituent);
        Assert.Same(low, bound.Elements[2].Binding?.Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private static RefinedType Tag(IMistType integer, ComparisonKind kind, string name)
    {
        var predicate = new ComparisonPattern(HandBuiltModel.Node(), integer, kind, HandBuiltModel.Literal(integer, 2L));
        return HandBuiltRefinements.RefinePattern(integer, predicate, name);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("1", "one")]
    [InlineData("2", "none")]
    [InlineData("var tag", "both")]
    public void RefinementsFilterBeforePayloadBinding(string discriminant, string survivors)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        var low = Tag(integer, ComparisonKind.LessThan, "Low");
        var high = Tag(integer, ComparisonKind.GreaterThan, "High");
        var chosen = new TupleType([low, text]);
        var input = new UnionType([new TupleType([high, integer]), chosen, new TupleType([integer, text, text])]);
        var syntax = ParsedSyntax.Parse($"({discriminant}, var payload)", MistParser.WithPositions.ParsePattern);
        var bound = Assert.IsType<TuplePattern>(PatternBinder.Bind(syntax, input, f.Binding, f.Builder));

        Assert.Same(Assert.IsType<DirectPatternUnaryPatternNode>(syntax.OrPattern.Left.Left).Primary, bound.Node);
        Assert.Same(input, bound.CorrelatedInput);
        Assert.Same(survivors == "one" ? chosen : null, bound.Constituent);
        Assert.Same(bound.Constituent ?? input, bound.NarrowedType);
        Assert.Null(bound.TestedType);
        Assert.Same(integer, bound.Elements[0].NarrowedType);
        IMistType payload = survivors switch
        {
            "one" => text,
            "none" => ErrorType.Instance,
            _ => f.Built.Interner.GetOrCreateUnionType([integer, text]),
        };
        Assert.Same(payload, f.Scope.Locals["payload"].Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void AFailedChildOrScrutineeKeepsLaterBindings(bool pack, bool failed)
    {
        var f = new BindingFragments();
        var open = new TypeParameter("Ts", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };
        var text = f.Built.Type("String");
        IMistType input = pack
            ? new TupleType([new SpreadType(open)])
            : new UnionType([new TupleType([text, text]), new TupleType([text, text, text])]);
        var syntax = ParsedSyntax.Parse(failed ? "(_, var kept)" : "(Missing x, var kept)", MistParser.WithPositions.ParsePattern);
        var bound = Assert.IsType<TuplePattern>(PatternBinder.Bind(syntax, input, f.Binding, f.Builder, failed));

        Assert.True(bound.IsFailed);
        Assert.True(bound.Elements[0].IsFailed);
        Assert.Equal(failed, f.Scope.Locals["kept"].IsFailed);
        Assert.Same(pack ? open.ElementAt(1) : text, f.Scope.Locals["kept"].Type);
        Assert.Equal(failed ? [] : new[] { "MIST0298" }, f.Diagnostics.ToImmutableArray().Select(d => d.Number.Value));
    }

    private sealed class StoppingSteps : ITuplePatternSteps
    {
        public List<string> Events { get; } = [];

        public bool BindElement(int index, IMistType type)
        {
            Events.Add($"bind{index}");
            return index == 0;
        }

        public bool MayMatch(int index, IMistType type)
        {
            Events.Add($"match{index}");
            return true;
        }

        public IMistType Unrefined(IMistType type)
        {
            return type;
        }

        public IMistType Union(IReadOnlyList<IMistType> types)
        {
            throw new InvalidOperationException();
        }
    }
}