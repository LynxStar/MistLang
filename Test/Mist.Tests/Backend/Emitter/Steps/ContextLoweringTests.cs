using Mist.Backends.CSharpTranspiler.Emitter.Check;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Steps;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend.Emitter.Steps;

[Trait("Tier", "2")]
public sealed class ContextLoweringTests
{
    [Fact]
    public void ReturningRestoresThePreviousBindingBeforeReleasingTheInstalledValue()
    {
        var f = new LifetimeFragments();
        var scope = new WithBlockStatement(f.New(1), Block(new ReturnStatement(null, f.Void)));
        var method = f.Function("Enter", Block(scope));
        var request = TestRequests.Create(method, method.Body!, TypeSubstitution.Empty, LifetimePlan.Empty, new([]), f.Boolean, f.Int32,
            droppable: type => type == f.Token, unit: f.Void);

        var body = BodyLowering.Lower(request);

        Assert.Empty(BodyCheck.Findings(request, body));
        var block = Assert.IsType<LoweredBlock>(Assert.Single(body.Block.Statements));
        var installed = Assert.IsType<Declare>(block.Statements[0]).Local;
        var held = Assert.IsType<OnExit>(block.Statements[1]);
        var release = Assert.IsType<Release>(Assert.Single(held.Cleanup.Statements));
        Assert.Same(installed, Assert.IsType<LocalPlace>(release.Target).Local);
        var saved = Assert.IsType<Declare>(held.During.Statements[0]);
        var cell = Assert.IsType<StaticPlace>(Assert.IsType<Read>(saved.Initial).Place);
        var push = Assert.IsType<Store>(held.During.Statements[1]);
        Assert.Same(cell, push.Target);
        Assert.Same(installed, Assert.IsType<LocalValue>(push.Value).Local);
        var nested = Assert.IsType<OnExit>(held.During.Statements[2]);
        _ = Assert.IsType<Return>(Assert.Single(nested.During.Statements));
        var restore = Assert.IsType<Store>(Assert.Single(nested.Cleanup.Statements));
        Assert.Same(cell, restore.Target);
        Assert.Same(saved.Local, Assert.IsType<LocalValue>(restore.Value).Local);
    }
}