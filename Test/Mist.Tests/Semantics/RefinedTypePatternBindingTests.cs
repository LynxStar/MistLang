using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

// Tier 2: PatternBinder's type-test chain over hand-built syntax, asserting the predicate the test carries.
[Trait("Tier", "2")]
public sealed class RefinedTypePatternBindingTests
{
    [Theory]
    [InlineData(-1L, false)]
    [InlineData(1L, true)]
    [InlineData(10L, false)]
    public void ATypeTestOfARefinementOverARefinement_CarriesEveryPredicate(long value, bool admitted)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var positive = Refine(integer, ComparisonKind.GreaterThan, 0L, "Positive");
        var smallPositive = Refine(positive, ComparisonKind.LessThan, 10L, "SmallPositive");
        f.Register(smallPositive);

        var bound = Assert.IsType<TypeTestPattern>(PatternBinder.Bind(BareType("SmallPositive"), integer, f.Binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(smallPositive, bound.NarrowedType);
        Assert.Equal(new[] { positive.Predicate!, smallPositive.Predicate! }, Assert.IsType<ConjunctionPattern>(bound.Refinement).Operands);
        Assert.Equal(admitted, Requirement.Of(bound)!.Values.Contains(value));
    }

    [Fact]
    public void ATypeTestOfARefinedConstituent_GoesThroughThatConstituent()
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var small = Refine(integer, ComparisonKind.LessThan, 10L, "Small");
        var big = Refine(integer, ComparisonKind.GreaterThan, 100L, "Big");
        f.Register(small);
        f.Register(big);

        var bound = Assert.IsType<TypeTestPattern>(PatternBinder.Bind(BareType("Big"), new UnionType([big, small]), f.Binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(big, bound.Constituent);
        Assert.Same(big.Predicate, bound.Refinement);
    }

    [Fact]
    public void TwoTestsOfOneRefinedAlias_BindTheirOwnPredicateNodesInTheDeclaredShape()
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var small = Declare(f, "Small", integer, new AndPatternNode { Left = Below("10") });

        var tests = new[] { Test(f, "Small", integer), Test(f, "Small", integer) };

        var declared = Assert.IsType<ComparisonPattern>(small.Predicate);
        var own = tests.Select(test => Assert.IsType<ComparisonPattern>(test.Refinement)).ToList();
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.NotSame(own[0], own[1]);
        Assert.NotSame(own[0].Bound, own[1].Bound);
        Assert.All(own, bound =>
        {
            Assert.NotSame(declared, bound);
            Assert.NotSame(declared.Bound, bound.Bound);
            Assert.Same(declared.Node, bound.Node);
            Assert.Equal(ComparisonKind.LessThan, bound.Kind);
            Assert.Same(declared.NarrowedType, bound.NarrowedType);
            Assert.Equal(Assert.IsType<LiteralExpression>(declared.Bound).Value, Assert.IsType<LiteralExpression>(bound.Bound).Value);
        });
    }

    [Fact]
    public void ATestsOwnBindingOfThePredicate_ReportsNothingTheDeclarationReported()
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var named = BindingFragments.At<VarPatternPrimaryPatternNode>();
        named.Name = BindingFragments.Token("n");
        var small = Declare(f, "Small", integer, new AndPatternNode
        {
            Left = Below("10"),
            UnaryPatterns = [new DirectPatternUnaryPatternNode { Primary = named }],
        });
        var reported = f.Diagnostics.ToImmutableArray();

        var first = Test(f, "Small", integer);
        var second = Test(f, "Small", integer);

        Assert.Equal(ProgramModelDiagnostics.PatternBindingNotEstablished.Number, Assert.Single(reported).Number);
        Assert.Same(reported[0], Assert.Single(f.Diagnostics.ToImmutableArray()));
        Assert.NotNull(small.Predicate);
        Assert.NotSame(first.Refinement, second.Refinement);
        Assert.NotSame(small.Predicate, first.Refinement);
    }

    [Fact]
    public void ATestsPredicate_NamesWhatTheDeclarationsScopeNames()
    {
        var f = new BindingFragments();
        var days = DeclareWeekend(f);

        var test = Test(f, "Weekend", days);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(days, Assert.IsType<ComparisonPattern>(test.Refinement).Bound.Type);
    }

    [Fact]
    public void ATestsOwnBindingOfThePredicate_RecordsNoNamingTheDeclarationRecorded()
    {
        var f = new BindingFragments();
        var days = DeclareWeekend(f);

        _ = Test(f, "Weekend", days);
        _ = Test(f, "Weekend", days);

        Assert.Same(days, Assert.Single(f.Built.Model.TypeNamings.Namings, naming => naming.Named is EnumType).Named);
    }

    private static EnumType DeclareWeekend(BindingFragments f)
    {
        var home = new FileScope(new ProgramScope(f.Built.Model), f.Built.Model, f.Diagnostics);
        var days = Days("Home");
        home.DeclareTopLevelType("Days", days);
        f.Types.DeclareTopLevelType("Days", Days("Elsewhere"));
        _ = Declare(f, "Weekend", days, new AndPatternNode { Left = Variant("Days", "Saturday") }, home);
        return days;
    }

    private static EnumType Days(string declaredIn)
    {
        var days = new EnumType("Days", declaredIn, null, null, null);
        days.MembersList.Add(new EnumMember("Saturday", false, null));
        return days;
    }

    private static DirectPatternUnaryPatternNode Variant(string type, string name)
    {
        var primary = BindingFragments.At<BareTypePatternPrimaryPatternNode>();
        primary.Type = new TypeReferenceNode
        {
            First = new NamedSingleTypeRefSingleTypeRefNode
            {
                Name = new QualifiedIdentifierNode { IDENTIFIER = BindingFragments.Token(type), IDENTIFIERs = [BindingFragments.Token(name)] },
            },
        };
        return new DirectPatternUnaryPatternNode { Primary = primary };
    }

    private static RefinedType Declare(BindingFragments f, string name, IMistType refines, AndPatternNode predicate, Scope? declaredIn = null)
    {
        var refined = new RefinedType(refines, new SimpleRefinementPredicateRefinementPredicateNode { Predicate = predicate }, name);
        _ = f.Built.Model.RegisterType(new TypeAlias(name, "Probe", declaredIn ?? f.Types, null, new TypeAliasDeclarationNode()) { AliasedType = refined });
        f.Types.DeclareTopLevelType(name, refined);
        PredicateBinder.BindAll(f.Built.Model, f.Builder);
        return refined;
    }

    private static TypeTestPattern Test(BindingFragments f, string name, IMistType scrutinee)
    {
        return Assert.IsType<TypeTestPattern>(PatternBinder.Bind(BareType(name), scrutinee, f.Binding, f.Builder));
    }

    private static DirectPatternUnaryPatternNode Below(string lexeme)
    {
        var literal = BindingFragments.At<IntegerLiteralExpressionPrimaryNode>();
        literal.IntegerLiteral = BindingFragments.Token(lexeme);
        var relational = BindingFragments.At<LessThanRelationalPatternPrimaryPatternNode>();
        relational.Constant = ((AssignmentFormExpressionNode)BindingFragments.Expression(literal)).Assignment.Target;
        return new DirectPatternUnaryPatternNode { Primary = relational };
    }

    private static RefinedType Refine(IMistType type, ComparisonKind kind, long bound, string name)
    {
        var integer = Requirement.Unrefined(type);
        return HandBuiltRefinements.RefinePattern(type, new ComparisonPattern(HandBuiltModel.Node(), type, kind, HandBuiltModel.Literal(integer, bound)), name);
    }

    private static PatternNode BareType(string name)
    {
        var primary = BindingFragments.At<BareTypePatternPrimaryPatternNode>();
        primary.Type = BindingFragments.TypeName(name);
        return new()
        {
            OrPattern = new OrPatternNode { Left = new AndPatternNode { Left = new DirectPatternUnaryPatternNode { Primary = primary } } },
        };
    }
}