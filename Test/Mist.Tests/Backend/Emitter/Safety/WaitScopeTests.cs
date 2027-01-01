using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Safety;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Safety;

[Trait("Tier", "2")]
public sealed class WaitScopeTests
{
    [Fact]
    public void AWaitInANestedBlockUsesTheSuffixOfEachEnclosingStatement()
    {
        var type = HandBuiltModel.Struct("Number");
        var spent = new LoweredLocal("spent", type, LoweredLocalKind.Parameter, "before");
        var sibling = new LoweredLocal("sibling", type, LoweredLocalKind.Parameter, "sibling");
        var after = new LoweredLocal("after", type, LoweredLocalKind.Parameter, "after");
        var wait = new Suspend("wait", new Copy("wait", new Constant("work", 0, type)), null);
        var child = new LoweredBlock("child");
        child.Statements.Add(wait);
        var other = new LoweredBlock("other");
        other.Statements.Add(Use(sibling));
        var parent = new LoweredBlock("parent");
        parent.Statements.AddRange([Use(spent), new Branch("branch", new Constant("condition", true, type), child, other)]);
        var root = new LoweredBlock("root");
        root.Statements.AddRange([parent, Use(after)]);

        var waits = new WaitSafety(_ => Held.ByValue, _ => false).Survey(root, [spent, sibling, after]);

        var survivor = Assert.Single(waits[wait]);
        Assert.Equal(Survival.Kept, survivor.How);
        Assert.Same(after, Assert.IsType<LocalValue>(survivor.Value).Local);
    }

    private static Evaluate Use(LoweredLocal local)
    {
        return new Evaluate(local.Origin, new Copy(local.Origin, new LocalValue(local.Origin, local)));
    }
}