using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Storm.Runtime;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class AnonymousMemberDecisionTests
{
    [Fact]
    public void TheSelectedAssemblySuppliesTheBindersDecisions()
    {
        var target = typeof(AnonymousMemberDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        Assert.All(
            [typeof(AnonymousMembers), typeof(IAnonymousMemberSteps), typeof(AnonymousTypePlan)],
            type => Assert.Equal(target, type.Assembly.GetName().Name));
        Assert.Contains(
            typeof(AnonymousObjectBinder).GetNestedTypes(BindingFlags.NonPublic),
            type => type.GetInterfaces().Contains(typeof(IAnonymousMemberSteps)));
        if(target != typeof(AnonymousObjectBinder).Assembly.GetName().Name)
        {
            Assert.Null(typeof(AnonymousObjectBinder).Assembly.GetType(typeof(AnonymousMembers).FullName!));
            Assert.Null(typeof(AnonymousObjectBinder).Assembly.GetType(typeof(AnonymousTypePlan).FullName!));
        }
    }

    [Theory]
    [InlineData("N = a.B", "N")]
    [InlineData("city", "city")]
    [InlineData("a.B", "B")]
    [InlineData("a?.B", "B")]
    [InlineData("a.B().C", "C")]
    [InlineData("a[0]", null)]
    [InlineData("a.B()", null)]
    [InlineData("(a)", null)]
    [InlineData("42", null)]
    public void AMemberIsNamedByItsNameOrByTheTailOfItsProjection(string member, string? expected)
    {
        Assert.Equal(expected, AnonymousMembers.NameOf(Members($"new {{ {member} }}").AnonymousProperty));
    }

    [Fact]
    public void ValuesBindInWrittenOrderEachByItsOwnForm()
    {
        var list = Members("new { N = a, b, c.M }");
        var steps = new Recorder();

        var members = AnonymousMembers.Bind(list, steps)!;

        Assert.Equal(["written", "projected", "projected"], steps.Log);
        Assert.Equal<SyntaxNode>(
            [
                ((ExplicitAnonymousPropertyAnonymousPropertyNode)list.AnonymousProperty).Value,
                Projection(list.AnonymousPropertys[0]),
                Projection(list.AnonymousPropertys[1]),
            ],
            steps.Nodes,
            ReferenceEquals);
        Assert.Equal(["N", "b", "M"], members.Names);
        Assert.Equal<IMistType>(steps.Bound, members.Types, ReferenceEquals);
        Assert.False(members.HasRepeat);
    }

    [Fact]
    public void AnUnnameableProjectionStopsBeforeItsValueAndEveryLaterMember()
    {
        var list = Members("new { a, a, 42, a, (b) }");
        var steps = new Recorder();

        Assert.Null(AnonymousMembers.Bind(list, steps));

        Assert.Equal(["projected", "repeat a", "projected", "unnameable"], steps.Log);
        Assert.Same(Projection(list.AnonymousPropertys[1]), steps.Nodes[^1]);
    }

    [Fact]
    public void EveryRepeatIsRefusedAtItsMemberBeforeItsValueBinds()
    {
        var list = Members("new { X = a, x = a, X = b, c.X }");
        var steps = new Recorder();

        var members = AnonymousMembers.Bind(list, steps)!;

        Assert.Equal(["written", "written", "repeat X", "written", "repeat X", "projected"], steps.Log);
        Assert.Same(list.AnonymousPropertys[1], steps.Nodes[2]);
        Assert.Same(list.AnonymousPropertys[2], steps.Nodes[4]);
        Assert.True(members.HasRepeat);
        Assert.Equal(["X", "x", "X", "X"], members.Names);
        Assert.Equal<IMistType>(steps.Bound, members.Types, ReferenceEquals);
    }

    private static AnonymousPropertyListNode Members(string text)
    {
        return ((AnonymousTypeExpressionPrimaryNode)ParsedSyntax.Parse(text, MistParser.WithPositions.ParsePrimary)).Properties;
    }

    private static PostfixNode Projection(AnonymousPropertyNode member)
    {
        return ((ProjectedAnonymousPropertyAnonymousPropertyNode)member).Projection;
    }

    private sealed class Recorder : IAnonymousMemberSteps
    {
        public List<string> Log { get; } = [];

        public List<SyntaxNode> Nodes { get; } = [];

        public List<IMistType> Bound { get; } = [];

        public void RefuseProjection(PostfixNode projection)
        {
            Record("unnameable", projection);
        }

        public void RefuseRepeat(AnonymousPropertyNode member, string name)
        {
            Record($"repeat {name}", member);
        }

        public IMistType BindUntargeted(ExpressionNode value)
        {
            return Bind("written", value);
        }

        public IMistType BindUntargeted(PostfixNode projection)
        {
            return Bind("projected", projection);
        }

        private ClassType Bind(string step, SyntaxNode node)
        {
            Record(step, node);
            var type = HandBuiltModel.Class("Value");
            Bound.Add(type);
            return type;
        }

        private void Record(string step, SyntaxNode node)
        {
            Log.Add(step);
            Nodes.Add(node);
        }
    }
}