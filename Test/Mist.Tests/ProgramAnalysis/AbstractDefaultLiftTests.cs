using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class AbstractDefaultLiftTests
{
    // Refinement-types Requirement 18 lifts a body only because no use can reach another one. A conforming
    // type may replace an abstract's default body, so the lift holds only through a concrete receiver. A bare
    // name's receiver is the instance of the type whose body holds the call.
    [Theory]
    [InlineData("abstract", false)]
    [InlineData("type-parameter", false)]
    [InlineData("bare-name-in-the-abstract", false)]
    [InlineData("bare-name-in-an-unknown-body", false)]
    [InlineData("bare-name-in-a-conforming-class", true)]
    [InlineData("bare-name-in-a-conforming-struct", true)]
    [InlineData("conforming-class", true)]
    [InlineData("conforming-struct", true)]
    public void AnAbstractsDefaultBodyLiftsOnlyThroughAConcreteReceiver(string receiver, bool lifts)
    {
        var h = new HandBuiltRefinements();
        var sized = new AbstractType("ISized", "Probe", new Scope(null), null, null);
        var size = new Method("Size", h.Int, [], new MemberModifiers())
        {
            Body = HandBuiltModel.Block(new ReturnStatement(h.Literal(1L), h.Int)),
            DeclaringType = sized,
        };
        var constrained = new TypeParameter("T", 0, new Scope(null), null);
        constrained.ConstraintsList.Add(new TypeConstraint(sized));
        IMistType? through = receiver switch
        {
            "abstract" => sized,
            "type-parameter" => constrained,
            "conforming-class" => HandBuiltModel.Class("Small"),
            "conforming-struct" => HandBuiltModel.Struct("Tiny"),
            _ => null,
        };
        Expression callee = through is null
            ? new MethodGroupExpression(HandBuiltModel.Node(), null, size.Name, [size], null)
            : new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(through, "s"), size.Name, h.Int, member: new MethodGroupResult([size]));
        var call = new InvocationExpression(HandBuiltModel.Node(), callee, [], h.Int, size, []);
        MistType? holding = receiver switch
        {
            "bare-name-in-the-abstract" => sized,
            "bare-name-in-a-conforming-class" => HandBuiltModel.Class("Small"),
            "bare-name-in-a-conforming-struct" => HandBuiltModel.Struct("Tiny"),
            _ => null,
        };

        Assert.Equal(lifts ? Admitted.Exactly(1) : null, new LiftedReturns(ownerOf: node => ReferenceEquals(node, call) ? holding : null).Of(call));
    }

    [Theory]
    [InlineData("class", false, true)]
    [InlineData("struct", false, true)]
    [InlineData("abstract", false, false)]
    [InlineData("extension", false, false)]
    [InlineData("class", true, true)]
    [InlineData("abstract", true, false)]
    public void ABareNameInsideALiftedMemberRunsOnTheTypeThatDeclaresTheMember(string declaring, bool throughLocalFunction, bool lifts)
    {
        var h = new HandBuiltRefinements();
        var sized = new AbstractType("ISized", "Probe", new Scope(null), null, null);
        var size = new Method("Size", h.Int, [], new MemberModifiers())
        {
            Body = HandBuiltModel.Block(new ReturnStatement(h.Literal(1L), h.Int)),
            DeclaringType = sized,
        };
        var small = HandBuiltModel.Class("Small");
        var inner = Bare(h, size);
        var helper = new Method("Helper", h.Int, [], new MemberModifiers()) { Body = HandBuiltModel.Block(new ReturnStatement(inner, h.Int)) };
        var again = new Method("Again", h.Int, [], new MemberModifiers())
        {
            Body = HandBuiltModel.Block(new ReturnStatement(throughLocalFunction ? Bare(h, helper) : inner, h.Int)),
            DeclaringType = declaring switch
            {
                "class" => small,
                "struct" => HandBuiltModel.Struct("Tiny"),
                "abstract" => sized,
                _ => null,
            },
            DeclaringBlock = declaring == "extension" ? new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = small } : null,
        };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(small, "s"), again.Name, h.Int, member: new MethodGroupResult([again]));
        var call = new InvocationExpression(HandBuiltModel.Node(), callee, [], h.Int, again, []);

        Assert.Equal(lifts ? Admitted.Exactly(1) : null, new LiftedReturns().Of(call));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABareNameInsideALocalFunctionRunsOnTheTypeAroundIt(bool concrete)
    {
        var h = new HandBuiltRefinements();
        var sized = new AbstractType("ISized", "Probe", new Scope(null), null, null);
        var size = new Method("Size", h.Int, [], new MemberModifiers())
        {
            Body = HandBuiltModel.Block(new ReturnStatement(h.Literal(1L), h.Int)),
            DeclaringType = sized,
        };
        var inner = Bare(h, size);
        var helper = new Method("Helper", h.Int, [], new MemberModifiers()) { Body = HandBuiltModel.Block(new ReturnStatement(inner, h.Int)) };
        MistType around = concrete ? HandBuiltModel.Class("Small") : sized;

        Assert.Equal(concrete ? Admitted.Exactly(1) : null, new LiftedReturns(ownerOf: node => ReferenceEquals(node, inner) ? around : null).Of(Bare(h, helper)));
    }

    [Fact]
    public void AConcreteTypesOwnBodyStillLifts()
    {
        var h = new HandBuiltRefinements();
        var owner = HandBuiltModel.Class("Big");
        var size = new Method("Size", h.Int, [], new MemberModifiers())
        {
            Body = HandBuiltModel.Block(new ReturnStatement(h.Literal(100L), h.Int)),
            DeclaringType = owner,
        };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(owner, "b"), size.Name, h.Int, member: new MethodGroupResult([size]));
        var call = new InvocationExpression(HandBuiltModel.Node(), callee, [], h.Int, size, []);

        Assert.Equal(Admitted.Exactly(100), new LiftedReturns().Of(call));
    }

    private static InvocationExpression Bare(HandBuiltRefinements h, Method method)
    {
        return new InvocationExpression(HandBuiltModel.Node(), new MethodGroupExpression(HandBuiltModel.Node(), null, method.Name, [method], null), [], h.Int, method, []);
    }
}