using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Semantics;

/// <summary>
/// A local lent by <c>ref</c> forgets what a <c>??=</c> narrowed it to (ownership-v3 Requirement 7.3): at once in the scope the
/// lend binds in, and in an enclosing scope only once the statement there that holds it is bound, so a sibling branch bound
/// before then keeps the narrowing its own path has. A <c>ref</c> local is another name of the storage it names, so ending
/// a narrowing of either name ends both; one naming a field inside a local's storage ends with a lend of that field or of the
/// whole, never the other way round.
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

    [Fact]
    public void ARefLocalAndTheLocalItNamesForgetTogether()
    {
        var r = Declared("r");
        outer.Alias(r, n, whole: true);
        outer.Narrow(r, session);

        BodyScope.Forget(outer, r);

        Assert.Null(BodyScope.NarrowedIn(outer, n));
        Assert.Null(BodyScope.NarrowedIn(outer, r));
    }

    [Fact]
    public void AVoidWrittenThroughEitherNameEndsBothNarrowings()
    {
        var r = Declared("r");
        outer.Alias(r, n, whole: true);
        outer.Narrow(r, session);

        outer.Narrow(n, null);

        Assert.Null(BodyScope.NarrowedIn(outer, r));
    }

    [Fact]
    public void ARefLocalOverAFieldEndsWithALendOfItsHolderButNotTheOtherWayRound()
    {
        var q = Declared("q");
        outer.Alias(q, n, whole: false);
        outer.Narrow(q, session);

        BodyScope.Forget(outer, q);

        Assert.Same(session, BodyScope.NarrowedIn(outer, n));

        outer.Narrow(q, session);
        BodyScope.ForgetInside(outer, n);

        Assert.Null(BodyScope.NarrowedIn(outer, q));
        Assert.Same(session, BodyScope.NarrowedIn(outer, n));

        outer.Narrow(q, session);
        BodyScope.Forget(outer, n);

        Assert.Null(BodyScope.NarrowedIn(outer, q));
    }

    private LocalVariable Declared(string name)
    {
        var local = new LocalVariable(name, session) { IsRef = true };
        outer.DeclareLocal(local, Helpers.HandBuiltModel.Node(), new Mist.Common.Diagnostics.DiagnosticBag());
        return local;
    }
}