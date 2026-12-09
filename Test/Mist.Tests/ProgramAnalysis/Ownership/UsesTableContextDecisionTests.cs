using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableContextDecisionTests
{
    private readonly NestedFragments n = new();
    private readonly UsesFragments u;

    public UsesTableContextDecisionTests()
    {
        u = n.U;
    }

    [Fact]
    public void EachReadOfTheCalleeIsClosedByTheClauseThatDeclaresItAndAReadNoClauseDeclaresKeepsItsType()
    {
        var pair = OwnedSlotFragments.Class("Pair<,>", new MemberModifiers { IsOwned = true });
        var first = DeclarationFragments.Parameter(pair, pair.Scope, "A");
        var second = DeclarationFragments.Parameter(pair, pair.Scope, "B");
        var reads = MemberSignature.Nothing with
        {
            Reads = [new ContextRead(u.Gauge, Holder.Frozen), new ContextRead(second, Holder.Borrowed), new ContextRead(first, Holder.Frozen)],
        };
        var fetch = n.Static("Fetch", u.F.Int32, reads);
        fetch.ContextBindingsList.Add(new ContextBinding(first, "a"));
        fetch.ContextBindingsList.Add(new ContextBinding(second, "b"));
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), fetch), [], u.F.Int32, fetch, [])
        {
            ContextTypes = [n.Conn, u.F.Engine],
        };
        var gauges = NestedFragments.With(UsesFragments.Ref(u.Local("g", u.Gauge)), u.Local("y", u.Gauge, Holder.Borrowed), NestedFragments.Run(call));
        var engines = NestedFragments.With(UsesFragments.Ref(u.Local("e", u.F.Engine)), u.Local("x", u.F.Engine, Holder.Borrowed), gauges);
        var scope = NestedFragments.With(UsesFragments.Ref(u.Local("h", n.Conn)), u.Local("c", n.Conn, Holder.Borrowed), engines);

        Assert.Equal(["y:Freeze", "x:Borrow", "c:Freeze"], UsesFragments.Uses(n.At(call, scope)));
    }
}