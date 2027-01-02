using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class ResultPatternSelectionTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Standard.Result<A, B>", "", true)]
    [InlineData("Other.Answer<A, B>", "Other.Answer/2", true)]
    [InlineData("Missing<A>", "Missing/1", false)]
    [InlineData("Answer | Token", "", false)]
    public void WholeProbesOnlyPlausibleNames(string written, string expectedLookup, bool resolves)
    {
        var type = ParsedSyntax.Parse(written, MistParser.WithPositions.ParseTypeReference);
        var shapes = new ResultModel();
        var result = shapes.Result(shapes.Integer, shapes.Text);
        var lookup = "";
        var calls = 0;

        var whole = ResultPatterns.NamesWhole(type, result, (stem, arity) =>
        {
            lookup += $"{stem}/{arity}";
            return null;
        }, () =>
        {
            calls++;
            return result;
        });

        Assert.Equal(expectedLookup, lookup);
        Assert.Equal(resolves ? 1 : 0, calls);
        Assert.Equal(resolves, whole);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void EqualSpellingCannotSubstituteForAHeldMember()
    {
        var held = HandBuiltModel.Class("Token");
        var other = HandBuiltModel.Class("Token");
        var error = HandBuiltModel.Class("Error");
        var value = new UnionType([held, error]);
        var tested = new UnionType([error, other]);

        Assert.Null(ResultPatternSelection.PayloadUnion(true, value, tested));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void WholeWinsWithinAnArmWithoutSkippingLaterTests()
    {
        string[] arms = ["A and not (Result or B) and C", "owned Token t", "_", "D bound or _", "var rest"];
        var patterns = arms.Select(text => ParsedSyntax.Parse(text, MistParser.WithPositions.ParsePattern)).ToArray();
        var visits = new List<string>();

        var map = ResultPatterns.MixedPayloadArms(patterns, type =>
        {
            var name = QualifiedNameHelper.Build(((NamedSingleTypeRefSingleTypeRefNode)type.First).Name);
            visits.Add(name);
            return name == "Result";
        });

        Assert.Equal(["A", "Result", "B", "C", "Token", "D"], visits);
        Assert.Equal([false, true, false, true, false], map);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void FailedSpeculationIsSilentAndOnlyOneResultLayerIsRead()
    {
        var f = new BindingFragments();
        var shapes = new ResultModel();
        var inner = shapes.Result(shapes.Integer, shapes.Text);
        var outer = shapes.Result(inner, shapes.Boolean);
        var source = f.Local("r", outer);
        var pattern = ParsedSyntax.Parse("Missing.Answer x", MistParser.WithPositions.ParsePattern);

        var access = Assert.IsType<MemberAccessExpression>(ResultPatterns.Scrutinee(source, [pattern], f.Binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(source, access.Receiver);
        Assert.Same(source.Node, access.Node);
        Assert.Same(outer, Assert.IsType<PropertyResult>(access.Member).DeclaringType);
        Assert.Contains(inner, Assert.IsType<UnionType>(access.Type).Constituents);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ErrorBindingRetainsTheFailedReceiverWithoutAnotherDiagnostic()
    {
        var f = new BindingFragments();
        var result = new ResultModel().Result(f.Built.Type("Int32"), f.Built.Type("String"));
        _ = f.Local("r", result, failed: true);

        var bound = Assert.IsType<IsPatternExpression>(f.BindRelational("r is string error"));

        Assert.Empty(f.Errors());
        var access = Assert.IsType<MemberAccessExpression>(bound.Scrutinee);
        Assert.Same(access.Receiver.Node, access.Node);
        Assert.True(PriorFailure.Of(access));
        Assert.True(bound.Pattern.IsFailed);
        Assert.True(bound.Pattern.Binding!.IsKnownResultError);
        Assert.True(bound.Pattern.Binding.IsFailed);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void SwitchProjectsOnceAtTheSubjectOrOnlyInThePayloadArm(bool mixed)
    {
        var f = new BindingFragments();
        var shapes = new ResultModel();
        var number = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        var result = shapes.Result(number, text);
        var local = Assert.IsType<LocalReferenceExpression>(f.Local("r", result)).Local;
        var last = mixed ? "var rest" : "_";
        var syntax = ParsedSyntax.Postfix($"r switch {{ int i when i > 0 => i, {last} => 0 }}");

        var bound = Assert.IsType<SwitchExpression>(PostfixBinder.BindPostfix(syntax, f.Binding, f.Builder));

        Assert.Empty(f.Errors());
        var value = f.Built.Interner.GetOrCreateUnionType([number, text]);
        var property = ResultTypes.Of(result)!.ValueProperty;
        Assert.NotNull(bound.Arms[0].Guard);
        if(mixed)
        {
            Assert.Same(local, Assert.IsType<LocalReferenceExpression>(bound.Scrutinee).Local);
            var wrapper = Assert.IsType<PropertyPattern>(bound.Arms[0].Pattern);
            var member = Assert.Single(wrapper.Subpatterns);
            Assert.Same(Assert.IsType<SwitchExpressionSuffixPostfixSuffixNode>(Assert.Single(syntax.Suffix)).Arms!.SwitchArm.Pattern, wrapper.Node);
            Assert.Same(wrapper.Node, member.Node);
            Assert.Same(value, member.MemberType);
            Assert.Same(property, Assert.IsType<PropertyResult>(member.Member).Declared);
            Assert.Same(result, bound.Arms[1].Pattern.NarrowedType);
        }
        else
        {
            var access = Assert.IsType<MemberAccessExpression>(bound.Scrutinee);
            Assert.Same(local, Assert.IsType<LocalReferenceExpression>(access.Receiver).Local);
            Assert.Same(value, access.Type);
            Assert.Same(property, Assert.IsType<PropertyResult>(access.Member).Declared);
            _ = Assert.IsType<TypeTestPattern>(bound.Arms[0].Pattern);
        }
    }
}