using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Semantics;

/// <summary>
/// A local lent by <c>ref</c> forgets what a <c>??=</c> narrowed it to (ownership-v3 Requirement 7.3): at once in the scope the
/// lend binds in, and in an enclosing scope only once the statement there that holds it is bound, so a sibling branch bound
/// before then keeps the narrowing its own path has.
/// </summary>
[Trait("Tier", "1")]
public sealed class BodyScopeForgetTests
{
    private readonly ClassType session = new("Session", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsOwned = true } };
    private readonly LocalVariable n;
    private readonly BodyScope outer = new(new Scope(null));

    public BodyScopeForgetTests()
    {
        n = new LocalVariable("n", session);
        outer.DeclareLocal(n, Helpers.HandBuiltModel.Node(), new Mist.Common.Diagnostics.DiagnosticBag());
        outer.Narrow(n, session);
    }

    [Fact]
    public void ALendInTheSameScopeEndsTheNarrowingAtOnce()
    {
        BodyScope.Forget(outer, n);

        Assert.Null(BodyScope.NarrowedIn(outer, n));
    }

    [Fact]
    public void ALendInABranchEndsItThereAndInTheEnclosingScopeOnceTheStatementIsBound()
    {
        var then = new BodyScope(outer);
        BodyScope.Forget(then, n);
        var sibling = new BodyScope(outer);

        Assert.Null(BodyScope.NarrowedIn(then, n));
        Assert.Same(session, BodyScope.NarrowedIn(sibling, n));
        Assert.Same(session, BodyScope.NarrowedIn(outer, n));

        outer.Settle();

        Assert.Null(BodyScope.NarrowedIn(outer, n));
        Assert.Null(BodyScope.NarrowedIn(new BodyScope(outer), n));
    }

    [Fact]
    public void ALoopForgetsTheLocalsItsBodyLendsByName()
    {
        BodyScope.Forget(new BodyScope(outer), ["n", "unknown"]);

        Assert.Same(session, BodyScope.NarrowedIn(outer, n));

        BodyScope.Forget(outer, ["n"]);

        Assert.Null(BodyScope.NarrowedIn(outer, n));
    }
}