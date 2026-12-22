using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class RefRebindEmissionTests
{
    private readonly HandBuiltModel model = new();

    [Theory]
    [InlineData("before declaration", false)]
    [InlineData("after last use", false)]
    [InlineData("after rebind", true)]
    [InlineData("before rebind", false)]
    [InlineData("across second rebind", true)]
    public void OnlyARebindThatRequiresReplayAcrossAnAwaitIsRefused(string awaitPosition, bool refused)
    {
        var type = model.Type("Int32");
        var alias = new LocalVariable("alias", type) { IsRef = true, IsReadonly = true };
        var original = new LocalVariable("original", type);
        var source = new LocalVariable("source", type);
        var declare = new LocalDeclarationStatement(alias, Ref(original));
        var rebind = new RefRebindStatement(HandBuiltModel.Node(37), Ref(alias), Ref(source));
        var second = new RefRebindStatement(HandBuiltModel.Node(47), Ref(alias), Ref(original));
        var read = new LocalDeclarationStatement(new LocalVariable("result", type), Ref(alias));
        var task = (ConstructedType)new LifetimeFragments().Task;
        var pending = Ref(new LocalVariable("pending", task));
        var drop = ((MemberType)task.Definition).MethodsList.Single(method => method.Name == "Drop");
        var wait = new ExpressionStatement(CloneFragments.Call(drop, pending, 10));
        Statement[] body = awaitPosition switch
        {
            "before declaration" => [wait, declare, rebind, read],
            "after last use" => [declare, rebind, read, wait],
            "after rebind" => [declare, rebind, wait, read],
            "across second rebind" => [declare, rebind, wait, second, new ExpressionStatement(CloneFragments.Call(drop, pending, 11)), read],
            _ => [declare, wait, rebind, read],
        };
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);

        using var lifetime = LifetimeLowering.Enter(LifetimePlan.Empty);
        BodyEmitter.EmitBlock(HandBuiltModel.Block(body), writer, diagnostics);

        if(refused)
        {
            var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
            Assert.Equal(BackendDiagnostics.LentLocationInAsync.Number, diagnostic.Number);
            Assert.Equal(awaitPosition == "across second rebind" ? 47 : 37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
            return;
        }

        Assert.Empty(diagnostics.ToImmutableArray());
        var code = writer.ToString();
        Assert.Contains("ref readonly int alias = ref original;", code, StringComparison.Ordinal);
        Assert.Contains("alias = ref source;", code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheOriginalReferenceIsRestoredOnTheAwaitingPath(bool reboundBranchReturns)
    {
        var integer = model.Type("Int32");
        var alias = new LocalVariable("alias", integer) { IsRef = true, IsReadonly = true };
        var original = new LocalVariable("original", integer);
        var source = new LocalVariable("source", integer);
        var condition = Ref(new LocalVariable("condition", model.Type("Boolean")));
        var rebind = new RefRebindStatement(HandBuiltModel.Node(37), Ref(alias), Ref(source));
        var task = (ConstructedType)new LifetimeFragments().Task;
        var pending = Ref(new LocalVariable("pending", task));
        var drop = ((MemberType)task.Definition).MethodsList.Single(method => method.Name == "Drop");
        var wait = new ExpressionStatement(CloneFragments.Call(drop, pending, 10));
        var rebound = reboundBranchReturns
            ? HandBuiltModel.Block(rebind, new ReturnStatement(Ref(alias), integer))
            : HandBuiltModel.Block(rebind);
        var body = HandBuiltModel.Block(
            new LocalDeclarationStatement(alias, Ref(original)),
            new IfStatement(condition, rebound, HandBuiltModel.Block(wait)),
            new ReturnStatement(Ref(alias), integer));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);

        using var lifetime = LifetimeLowering.Enter(LifetimePlan.Empty);
        BodyEmitter.EmitBlock(body, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var code = writer.ToString();
        Assert.Contains("ref readonly int alias = ref original;", code, StringComparison.Ordinal);
        Assert.Contains("alias = ref source;", code, StringComparison.Ordinal);
        Assert.Contains("await pending;\n    alias = ref original;", code.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    private static LocalReferenceExpression Ref(LocalVariable local)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }
}