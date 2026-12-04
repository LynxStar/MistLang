using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnionReleasedOnceTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOwnerLocalIsReleasedOnceAtItsScopesExit(bool optional)
    {
        var u = f.Local("u", Union(optional), OwnershipKind.Owned);

        Assert.Equal([Exit("u", u.Type)], Drops(HandBuiltModel.Block(Declare(u, f.New(1))), LocalTiers.Declared));
    }

    [Theory]
    [InlineData(true, OwnershipKind.Frozen)]
    [InlineData(true, OwnershipKind.Borrowed)]
    [InlineData(false, OwnershipKind.Frozen)]
    [InlineData(false, OwnershipKind.Borrowed)]
    public void AWrittenLeaseIsReleasedNowhereAndItsOwnerKeepsItsRelease(bool optional, OwnershipKind lease)
    {
        var u = f.Local("u", Union(optional), OwnershipKind.Owned);
        var v = f.Local("v", u.Type, lease);
        var body = HandBuiltModel.Block(Declare(u, f.New(1)), HandBuiltModel.Block(Declare(v, Ref(u))));

        Assert.Equal([Exit("u", u.Type)], Drops(body, LocalTiers.Declared));
    }

    [Theory]
    [InlineData(true, "Borrowed", "u")]
    [InlineData(false, "Borrowed", "u")]
    [InlineData(true, "Owner", "v")]
    [InlineData(false, "Owner", "v")]
    public void AVarAliasIsReleasedOnlyWhereTheCheckMadeItTheOwner(bool optional, string inferred, string released)
    {
        var u = f.Local("u", Union(optional), OwnershipKind.Owned);
        var v = f.Local("v", u.Type);
        var body = HandBuiltModel.Block(Declare(u, f.New(1)), HandBuiltModel.Block(Declare(v, Ref(u))));
        var tiers = new LocalTiers(asked => ReferenceEquals(asked, v) ? Enum.Parse<Holder>(inferred) : null, _ => null);

        Assert.Equal([Exit(released, u.Type)], Drops(body, tiers));
    }

    [Theory]
    [InlineData(true, OwnershipKind.Owned, true)]
    [InlineData(true, OwnershipKind.Frozen, false)]
    [InlineData(true, OwnershipKind.Borrowed, false)]
    [InlineData(false, OwnershipKind.Owned, true)]
    [InlineData(false, OwnershipKind.Frozen, false)]
    [InlineData(false, OwnershipKind.Borrowed, false)]
    public void AnOwnedParameterIsReleasedByTheCalleeAndALeaseIsLeftToItsCaller(bool optional, OwnershipKind ownership, bool released)
    {
        var p = Owned("p", Union(optional), ownership);
        var method = f.Function("Peek", HandBuiltModel.Block(), p);

        Assert.Equal(released ? [Exit("p", p.Type)] : [], Lines(EmittedMethod(method)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALocalMovedIntoACallIsReleasedNowhereInTheCaller(bool optional)
    {
        var u = f.Local("u", Union(optional), OwnershipKind.Owned);
        var take = new Method("Take", f.Void, [Owned("t", u.Type)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };

        Assert.Empty(Drops(HandBuiltModel.Block(Declare(u, f.New(1)), Run(f.Call(take, Ref(u)))), LocalTiers.Declared));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWithBindingThatTookAFreshValueReleasesItOnce(bool optional)
    {
        var type = Union(optional);
        var make = new Method("Make", type, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var b = f.Local("b", type);
        var scope = With(f.Call(make), HandBuiltModel.Block(), b);
        var tiers = new LocalTiers(_ => Holder.Borrowed, asked => ReferenceEquals(asked, scope) || ReferenceEquals(asked, b) ? true : null);

        Assert.Equal([Exit("b", type)], Drops(HandBuiltModel.Block(scope), tiers));
    }

    [Theory]
    [InlineData(true, false, "u")]
    [InlineData(false, false, "u")]
    [InlineData(true, true, "b")]
    [InlineData(false, true, "b")]
    public void AWithOverAnOwnerReleasesTheValueOnce(bool optional, bool takes, string released)
    {
        var u = f.Local("u", Union(optional), OwnershipKind.Owned);
        var b = f.Local("b", u.Type);
        var scope = With(Ref(u), HandBuiltModel.Block(), b);
        var tiers = new LocalTiers(_ => Holder.Borrowed, asked => ReferenceEquals(asked, scope) || ReferenceEquals(asked, b) ? takes : null);

        Assert.Equal([Exit(released, u.Type)], Drops(HandBuiltModel.Block(Declare(u, f.New(1)), scope), tiers));
    }

    private IMistType Union(bool optional)
    {
        return optional ? f.Optional(f.Token) : f.TokenOrText;
    }

    private static string Exit(string name, IMistType type)
    {
        return $"{DropInsertion.ScopeExitChain(name, type)};";
    }

    private static List<string> Drops(Block body, LocalTiers tiers)
    {
        string emitted;

        using(LifetimeLowering.Enter(body, tiers: tiers))
        {
            emitted = Emitted(body);
        }

        return Lines(emitted);
    }

    private static List<string> Lines(string emitted)
    {
        return [.. emitted.Split('\n').Select(line => line.Trim()).Where(line => line.Contains(".Drop()", StringComparison.Ordinal))];
    }
}