using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PuritySettlingTests
{
    private readonly FieldEffectFragments f = new();
    private readonly Field shared;

    public PuritySettlingTests()
    {
        shared = new Field("Shared", f.H.Int, default, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Owner };
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMemberAndItsCallersFollowAConstructorsSignatureOnceItIsPublished(bool keepsReceiver)
    {
        var box = HandBuiltModel.Class("Box");
        var count = new Field("Count", f.H.Int, default, default) { DeclaringType = box };
        var published = new Field("Published", box, default, new MemberModifiers { IsStatic = true }) { DeclaringType = box };
        box.FieldsList.AddRange([count, published]);
        var constructor = new Constructor(box.Name, box, [], default)
        {
            DeclaringType = box,
            Body = keepsReceiver
                ? HandBuiltModel.Block(HandBuiltRefinements.Evaluate(new FieldReferenceExpression(HandBuiltModel.Node(), shared)))
                : HandBuiltModel.Block(HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(
                    new FieldReferenceExpression(HandBuiltModel.Node(), published), new ThisExpression(HandBuiltModel.Node(), box)))),
        };
        box.ConstructorsList.Add(constructor);
        var local = new LocalVariable("box", box);
        var target = new MemberAccessExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), local),
            count.Name, count.Type, member: new FieldResult(count, box, []));
        var make = Static("Make",
            new LocalDeclarationStatement(local, new NewExpression(HandBuiltModel.Node(), box, [], constructor, [], [])),
            HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(target, f.H.Literal(2L))));
        var caller = Static("Caller", Run(make));

        var graphs = new FlowGraphs(f.H.Built.Model);
        var before = Inference(graphs);
        var unpublished = (before.Of(caller).Readonly, before.Of(make).Readonly);
        var signatures = ConstructorSignatures.Publish(graphs, [box], []);
        var after = Inference(graphs.WithConstructors(signatures));

        Assert.Equal((false, false), unpublished);
        Assert.Equal((keepsReceiver, keepsReceiver), (after.Of(caller).Readonly, after.Of(make).Readonly));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFallReachesEveryMemberThatReadTheAnswerHoweverFarAwayAndNoOther(bool callersFirst)
    {
        var writes = Static("Writes", Write());
        var near = Static("Near", Run(writes));
        var middle = Static("Middle", Run(near));
        var far = Static("Far", Run(middle));
        var apart = Static("Apart");
        var beside = Static("Beside", Run(apart));
        Method[] order = callersFirst ? [far, middle, near, writes, beside, apart] : [apart, beside, writes, near, middle, far];

        var inference = Inference(order);

        Assert.All([writes, near, middle, far], member => Assert.Equal(Promise.None, inference.Of(member)));
        Assert.All([apart, beside], member => Assert.Equal(Promise.All, inference.Of(member)));
    }

    [Fact]
    public void MembersThatCallEachOtherKeepTheirPromisesUntilOneOfThemBreaksOne()
    {
        var even = Static("Even");
        var odd = Static("Odd", Run(even));
        even.Body!.Statements = [Run(odd)];
        var left = Static("Left");
        var right = Static("Right", Run(left), Write());
        left.Body!.Statements = [Run(right)];

        var inference = Inference(even, odd, left, right);

        Assert.All([even, odd], member => Assert.Equal(Promise.All, inference.Of(member)));
        Assert.All([left, right], member => Assert.Equal(Promise.None, inference.Of(member)));
    }

    [Fact]
    public void AMemberFollowsALocalFunctionWhoseOwnCalleeFalls()
    {
        var writes = Static("Writes", Write());
        var helper = Static("helper", Run(writes));
        var outer = Static("Outer", new LocalFunctionStatement(helper, []), Run(helper));

        var inference = Inference(outer, writes);

        Assert.Equal(Promise.None, inference.Of(helper));
        Assert.Equal(Promise.None, inference.Of(outer));
    }

    [Fact]
    public void AMemberFirstAskedAboutAfterTheOthersSettledIsStillJudged()
    {
        var writes = Static("Writes", Write());
        var late = Static("Late", Run(writes));
        var clean = Static("Clean");
        var inference = Inference(clean);

        Assert.Equal(Promise.All, inference.Of(clean));
        Assert.Equal(Promise.None, inference.Of(late));
        Assert.Equal(Promise.All, inference.Of(clean));
    }

    private PurityInference Inference(params Method[] members)
    {
        return Inference(new FlowGraphs(), members);
    }

    private PurityInference Inference(FlowGraphs graphs, params Method[] members)
    {
        var bodies = members.Select(member => new SourceRoot(member.Body!, f.Owner, MistAssembly.Synthetic, member)).ToList();
        return new PurityInference(graphs, new AnalysisScope([], bodies, [], []), f.H.Built.Interner, graphs.Constructors);
    }

    private Method Static(string name, params Statement[] statements)
    {
        return f.Method(name, HandBuiltModel.Block(statements), new MemberModifiers { IsStatic = true });
    }

    private ExpressionStatement Run(Method called)
    {
        return HandBuiltRefinements.Evaluate(f.Call(called));
    }

    private ExpressionStatement Write()
    {
        return HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(new FieldReferenceExpression(HandBuiltModel.Node(), shared), f.H.Literal(2L)));
    }
}