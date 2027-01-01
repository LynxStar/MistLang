using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Handling;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.HandlingFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class HandlingEffectsTests
{
    private readonly HandlingFragments f = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARunSeesTheReplacementsBeforeItOnEveryIncomingPath(bool conditional)
    {
        var runs = new FunctionType([], f.Void);
        var helper = f.Define(f.Holder, "UseKept", f.Void, false, [f.Box, runs], p =>
        {
            var replace = Do(Call(f.Replace, p[0]));
            return [
                conditional ? new IfStatement(f.Number(1), Block(replace), null) : replace,
                new WithBlockStatement(New(f.Box), Block(Invoke(p[1]))),
                Set(Static(f.Kept), New(f.Box)),
            ];
        });
        var forwarding = f.Define(f.Holder, "Forward", f.Void, false, [runs, f.Box], p => [Do(Call(helper, p[1], p[0]))]);

        var effects = Signatures().Of(forwarding, f.Holder).Effects!;
        var run = Assert.Single(effects.Parameters);

        Assert.Same(forwarding.ParametersList[0], run.Parameter);
        Assert.Same(f.Box, Assert.Single(run.Under));
        foreach(var field in new[] { new InstancePart(f.Kept.Name), new InstancePart(f.Kept.Name, IsSure: true) })
        {
            var before = run.Before.Moves.Replacements[field];
            Assert.Contains(new Held(forwarding.ParametersList[1]), before);
            Assert.Equal(conditional, before.Contains(new Held(field)));
            Assert.Empty(effects.Exit!.Moves.Replacements[field]);
        }
    }

    [Fact]
    public void AConvertedResultKeepsBothTheOperandAndTheCapturedValue()
    {
        var method = f.Define(f.Host, "View", f.Box, true, [f.Box, f.Box], p =>
        {
            var view = new CastExpression(Node(), p[0], f.Box, [], f.Box)
            {
                Captures = [new SlotCapture("key", f.Box, f.Box, p[1], 0)],
            };
            return [Give(view)];
        });

        var sources = Signatures().Of(method, f.Host).Results;

        Assert.Contains(new Held(method.ParametersList[0]), sources);
        Assert.Contains(new Held(method.ParametersList[1]), sources);
    }

    [Fact]
    public void RecursiveMembersPublishRunsForEitherEntryIntoTheCycle()
    {
        var field = OwnedSlotFragments.Hold(f.Holder, "Run", new FunctionType([], f.Void));
        var first = f.Define(f.Holder, "First", f.Void, false, [], _ => []);
        var second = f.Define(f.Holder, "Second", f.Void, false, [], _ => [Do(Call(first))]);
        first.Body!.Statements = [new WithBlockStatement(New(f.Box), Block(Invoke(Static(field)))), Do(Call(second))];
        var signatures = Signatures();

        _ = signatures.Of(first, f.Holder);
        var run = Assert.Single(signatures.Of(second, f.Holder).Effects!.Stored, run => run.Place == field.Name);
        Assert.Same(f.Box, Assert.Single(Assert.Single(run.Contexts)));
    }

    private HandlingSignatures Signatures()
    {
        return new PurityInference(new FlowGraphs(), new AnalysisScope(f.Types, [], [], []), new HandBuiltModel().Interner).Handling;
    }

    private Statement Invoke(Expression function)
    {
        return Do(new InvocationExpression(Node(), function, [], f.Void, null, []));
    }

    private Expression Call(Method method, params Expression[] arguments)
    {
        return On(new ThisExpression(Node(), f.Holder), method, arguments);
    }
}