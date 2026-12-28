using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ChainParameterLifetimeTests
{
    private static readonly ParameterModifier Frozen = new(IsReadonly: false, IsRef: false, OwnershipKind.Frozen);
    private static readonly ParameterModifier Location = new(IsReadonly: false, IsRef: true, OwnershipKind.Unrestricted, ByRefDirection.Ref);

    private readonly LifetimeFragments f = new();
    private readonly Parameter first;
    private readonly Parameter second;

    public ChainParameterLifetimeTests()
    {
        first = LifetimeFragments.Owned("a", f.Token);
        second = LifetimeFragments.Owned("b", f.Token);
    }

    [Theory]
    [InlineData("forwarded", "None", "AtExit")]
    [InlineData("eaten inside an argument", "None", "AtExit")]
    [InlineData("lent", "AtExit", "AtExit")]
    [InlineData("one of two forwarded", "Guarded", "Guarded")]
    [InlineData("forwarded and assigned again", "Guarded", "AtExit")]
    public void ABodyOwesOnlyWhatItsChainClauseHasNotHandedOn(string shape, string passed, string kept)
    {
        var source = Chaining(HandBuiltModel.Class("Derived"), HandBuiltModel.Class("Parent"), shape);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), source.Body!, source);

        Assert.Equal((passed, kept), (plan.ReleaseOf(first).ToString(), plan.ReleaseOf(second).ToString()));
    }

    [Theory]
    [InlineData("forwarded", "b")]
    [InlineData("forwarded before an argument that may throw", "a b")]
    public void AnExitDropNamesWhatAThrowingArgumentLeavesToTheClause(string shape, string dropped)
    {
        var source = Chaining(HandBuiltModel.Class("Derived"), HandBuiltModel.Class("Parent"), shape);

        var exits = PurityJudge.ExitDrops(new FlowGraphs(), source.Body!, source).Select(exit => exit.Name);

        Assert.Equal(dropped, string.Join(' ', exits));
    }

    [Fact]
    public void ABodyOwesAParameterWhoseDropIsInheritedOnlyWhereItsChainClauseKeptIt()
    {
        var type = f.Inheriting(isStruct: true);
        var parameter = LifetimeFragments.Owned("t", type);
        var eat = new Method("Eat", f.Int32, [LifetimeFragments.Owned("t", type)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), LifetimeFragments.Ref(parameter), LifetimeFragments.Made(type), type);
        var source = Chaining(HandBuiltModel.Class("Derived"), HandBuiltModel.Class("Parent"), [parameter], [new Parameter("n", f.Int32)],
            [f.Selected("switch", f.Call(eat, LifetimeFragments.Ref(parameter)), HandBuiltModel.Literal(f.Int32, 3))], LifetimeFragments.Run(assignment));

        var plan = LocalLifetimes.Plan(new FlowGraphs(), source.Body!, source);

        Assert.Equal(Holding.Owned | Holding.Unowned, plan.EntryOf(parameter));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(parameter));
        Assert.True(plan.Replaces(assignment, out var owner));
        Assert.Same(parameter, owner);
    }

    private Constructor Chaining(MemberType derived, MemberType parent, string shape)
    {
        var taken = LifetimeFragments.Owned("t", f.Token);
        var number = new Parameter("n", f.Int32);
        var eat = new Method("Eat", f.Int32, [LifetimeFragments.Owned("t", f.Token)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var (parameters, arguments) = shape switch
        {
            "eaten inside an argument" => (new[] { number }, new Expression[] { f.Call(eat, LifetimeFragments.Ref(first)) }),
            "eaten on one path inside a location" => ([new Parameter("n", f.Int32, Location)],
                [f.Call(new Method("At", f.Int32, [number], new MemberModifiers { IsStatic = true, IsRef = true }) { DeclaringType = f.Sink },
                    f.Selected("switch", f.Call(eat, LifetimeFragments.Ref(first)), HandBuiltModel.Literal(f.Int32, 3)))]),
            "lent" => ([new Parameter("t", f.Token, Frozen)], [LifetimeFragments.Ref(first)]),
            "one of two forwarded" => ([taken], [f.Selected("switch", LifetimeFragments.Ref(first), LifetimeFragments.Ref(second))]),
            "forwarded before an argument that may throw" => ([taken, number], [LifetimeFragments.Ref(first), f.Call(f.Risky)]),
            _ => ([taken], [LifetimeFragments.Ref(first)]),
        };
        Statement[] body = shape == "forwarded and assigned again"
            ? [LifetimeFragments.Run(new AssignmentExpression(HandBuiltModel.Node(), LifetimeFragments.Ref(first), f.New(2), f.Token))]
            : [];
        return Chaining(derived, parent, [first, second], parameters, arguments, body);
    }

    private static Constructor Chaining(
        MemberType derived, MemberType parent, List<Parameter> own, Parameter[] parameters, Expression[] arguments, params Statement[] body)
    {
        var source = new Constructor(derived.Name, derived, own, new MemberModifiers())
        {
            DeclaringType = derived,
            DeclarationNode = HandBuiltModel.Node(),
            ChainKind = ConstructorChainKind.Base,
            ChainedConstructor = new Constructor(parent.Name, parent, [.. parameters], new MemberModifiers()) { DeclaringType = parent },
            ChainParameterTypes = [.. parameters.Select(parameter => parameter.Type)],
            Body = HandBuiltModel.Block(body),
        };
        source.ChainArgumentsList.AddRange(arguments);
        return source;
    }
}