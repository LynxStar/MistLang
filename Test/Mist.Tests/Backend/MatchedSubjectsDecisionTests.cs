using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class MatchedSubjectsDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType ancestor;
    private readonly ClassType derived;
    private readonly Field other;

    public MatchedSubjectsDecisionTests()
    {
        ancestor = (ClassType)Generic(HandBuiltModel.Class("Ancestor<>"));
        derived = (ClassType)Generic(HandBuiltModel.Class("Derived<>"));
        derived.BaseType = slots.Closed(ancestor, derived.TypeParametersList[0]);
        other = new Field("Other", slots.Int, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = ancestor };
        ancestor.FieldsList.Add(other);
    }

    [Fact]
    public void AnInlineDisjunctionNarrowsToTheAncestorThatALiteralDerivedBranchInherits()
    {
        var subject = slots.Closed(derived, UnknownType.Instance);
        var tested = slots.Closed(ancestor, UnknownType.Instance);
        var either = new DisjunctionPattern(HandBuiltModel.Node(), subject,
            [new TypeTestPattern(HandBuiltModel.Node(), slots.Closed(derived, slots.Literal(4)), null), new TypeTestPattern(HandBuiltModel.Node(), tested, null)]);
        var after = ReadOther(subject);

        using var bases = SlotBases.Enter(ModelWithTest(subject, new ConjunctionPattern(HandBuiltModel.Node(), subject, [either, after])).Model);

        Assert.Same(tested, SlotBases.Matched(after));
        Assert.Same(other, Assert.Single(SlotBases.Forwards(ancestor)).Member);
        Assert.Empty(SlotBases.Forwards(derived));
    }

    [Fact]
    public void ANegatedTypeTestLeavesTheFollowingConjunctOnTheSubject()
    {
        var subject = slots.Closed(derived, UnknownType.Instance);
        var excluded = new NegatedPattern(HandBuiltModel.Node(), subject,
            new TypeTestPattern(HandBuiltModel.Node(), slots.Closed(derived, slots.Literal(4)), null));
        var after = ReadOther(subject);

        using var bases = SlotBases.Enter(ModelWithTest(subject, new ConjunctionPattern(HandBuiltModel.Node(), subject, [excluded, after])).Model);

        Assert.Same(subject, SlotBases.Matched(after));
        Assert.Same(other, Assert.Single(SlotBases.Forwards(derived)).Member);
        Assert.Empty(SlotBases.Forwards(ancestor));
    }

    [Fact]
    public void AMemberTheTestedAncestorLacksIsReadFromTheSubjectNamedAgainBehindTheTest()
    {
        var subject = slots.Closed(derived, UnknownType.Instance);
        var own = new Field("Own", slots.Int, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = derived };
        derived.FieldsList.Add(own);
        var zero = new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.Equal, HandBuiltModel.Literal(slots.Int, 0));
        var after = new PropertyPattern(HandBuiltModel.Node(), subject,
            [new PropertySubpattern(HandBuiltModel.Node(), own.Name, zero, slots.Int, new FieldResult(own, derived, []))]);
        var test = new TypeTestPattern(HandBuiltModel.Node(), slots.Closed(ancestor, slots.Literal(4)), null);

        using var bases = SlotBases.Enter(ModelWithTest(subject, new ConjunctionPattern(HandBuiltModel.Node(), subject, [test, after])).Model);

        Assert.Same(subject, SlotBases.Matched(after));
        Assert.Same(own, Assert.Single(SlotBases.Forwards(derived)).Member);
        Assert.Empty(SlotBases.Forwards(ancestor));
    }

    private PropertyPattern ReadOther(IMistType subject)
    {
        var zero = new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.Equal, HandBuiltModel.Literal(slots.Int, 0));
        var read = new PropertySubpattern(HandBuiltModel.Node(), other.Name, zero, slots.Int, new FieldResult(other, ancestor, [(ConstructedType)derived.BaseType!]));
        return new PropertyPattern(HandBuiltModel.Node(), subject, [read]);
    }

    private MemberType Generic(MemberType type)
    {
        type.Modifiers = DeclarationFragments.Public;
        return HandBuiltSlots.Generic(type, "N", slots.Int);
    }

    private HandBuiltModel ModelWithTest(IMistType subject, Pattern pattern)
    {
        var built = new HandBuiltModel();
        var expression = new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(subject, "value"), pattern, slots.Refinements.Bool);
        built.Model.AddSelfAssembly("Probe").CompilationUnits.Add(new CompilationUnit
        {
            SourcePath = "hand-built.mist",
            HasTopLevelStatements = true,
            TopLevelMethod = new Method("Run", built.Type("Void"), [], DeclarationFragments.Public)
            {
                Body = HandBuiltModel.Block([new ExpressionStatement(expression)]),
            },
        });
        return built;
    }
}