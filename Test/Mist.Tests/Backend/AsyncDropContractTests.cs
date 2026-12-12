using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class AsyncDropContractTests
{
    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void OnlyTheInstanceCleanupSignatureRequiresSynchronousCompletion(bool isStatic, bool hasArgument, bool refused)
    {
        var f = new LifetimeFragments();
        var resource = HandBuiltModel.OwnedClass("Resource");
        var owner = HandBuiltModel.Class("Reader");
        var ctor = new Constructor(owner.Name, owner, [new Parameter("n", f.Int32)], default)
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(LifetimeFragments.Run(f.Call(f.Risky))),
        };
        owner.ConstructorsList.Add(ctor);
        var creation = new NewExpression(HandBuiltModel.Node(), owner, [HandBuiltModel.Literal(f.Int32, 4)], ctor, [], [f.Int32]);
        var make = new Method("Make", owner, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = resource,
            Body = HandBuiltModel.Block(LifetimeFragments.Return(creation)),
        };
        var drop = new Method("Drop", f.Void, hasArgument ? [new Parameter("n", f.Int32)] : [], new MemberModifiers { IsStatic = isStatic })
        {
            DeclaringType = resource,
            Body = HandBuiltModel.Block(LifetimeFragments.Run(f.Call(make))),
            DeclarationNode = HandBuiltModel.Node(42),
        };
        resource.MethodsList.AddRange([make, drop]);
        var unit = new CompilationUnit { SourcePath = "resource.mist" };
        unit.Types.AddRange([owner, resource]);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        f.Model.Model.TaskDrops.RecordDrop(f.Risky);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        var diagnostics = new DiagnosticBag();

        Assert.True(AsyncPromotion.ThroughSpecial(drop));
        Assert.Equal(refused, AsyncMemberUses.Refused(f.Model.Model, diagnostics));
        if(refused)
        {
            var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
            Assert.Equal(BackendDiagnostics.AsyncMemberPosition.Number, diagnostic.Number);
            Assert.Contains("scope-exit Drop", diagnostic.Message);
            Assert.Equal(42, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        }
        else
        {
            Assert.Empty(diagnostics.ToImmutableArray());
        }
    }
}