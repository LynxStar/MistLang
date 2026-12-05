using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.SignatureFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

public sealed class SignaturePassReadThroughTests
{
    private readonly SignatureFragments s = new();

    [Fact]
    [Trait("Tier", "2")]
    public void AReadRemembersTheFirstMemberInSourceOrderWhoseCallMakesItAndThePassEndsInAsManyRoundsAsWithoutIt()
    {
        var u = s.U;
        var relays = Block();
        var top = s.Static("Top", relays);
        var late = Block();
        var first = s.Static("First", late);
        var second = s.Static("Second", Block(Calls(s.Fetch)));
        var last = s.Static("Last", Block(Calls(s.Fetch)));
        var wrap = s.Static("Wrap", Block(Calls(s.Fetch)), new Parameter("p", u.F.Int32));
        var nests = s.Static("Nests", Block(Calls(wrap, null, UsesFragments.Call(second, null))));
        late.Statements = [Calls(last)];
        relays.Statements = [Calls(first), Calls(second)];

        var solved = s.Solve();

        string through(Method member)
        {
            return Assert.IsType<Method>(Assert.Single(solved.Signatures.Of(member).Reads).Through).Name;
        }

        Assert.Equal(["Fetch", "Fetch", "Last", "First", "Wrap"], [through(s.Fetch), through(second), through(first), through(top), through(nests)]);
        Assert.Equal(3, solved.Rising);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void TheMemberAReadGoesThroughIsNoPartOfWhatMakesTwoReadsOrTwoSignaturesTheSame()
    {
        var read = new ContextRead(s.N.Conn, Holder.Frozen, s.Fetch);
        var other = read with { Through = s.Bump };
        var signature = MemberSignature.Nothing with { Reads = [read] };

        Assert.Equal((read, read.GetHashCode()), (other, other.GetHashCode()));
        Assert.Equal(signature, signature with { Reads = [other] });
        Assert.NotEqual(read, read with { Tier = Holder.Borrowed });
        Assert.NotEqual(read, read with { Type = s.U.F.Engine });
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnAsyncBlocksTaskNamesTheMemberItsBodyReadsContextThroughAndTheBlockOnlyWhereTheReadNamesNone()
    {
        var n = s.N;

        AsyncBlockExpression spawned(object? through)
        {
            var block = new AsyncBlockExpression(Node(), Block(), n.U.Pending, isValueTask: false);

            return n.Signed(block, MemberSignature.Nothing with { Reads = [new ContextRead(n.Conn, Holder.Frozen, through)] });
        }

        var direct = spawned(s.Fetch);
        var outer = spawned(spawned(direct));
        var bare = spawned(null);

        ReadThrough? named(AsyncBlockExpression block)
        {
            var made = Assert.Single(n.At(block));
            var read = Assert.Single(made.Uses);

            Assert.Equal(new Lending(read.Place, read.For as ReadThrough?), Assert.Single(made.Refused).Subject);

            return read.For as ReadThrough?;
        }

        Assert.Equal(new ReadThrough(n.Conn, s.Fetch), named(direct));
        Assert.Equal(new ReadThrough(n.Conn, s.Fetch), named(outer));
        Assert.Equal(new ReadThrough(n.Conn, bare), named(bare));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AReadMadeByCreatingAnAsyncBlockRemembersTheBlockAndAMembersOwnClauseTheMemberItself()
    {
        var u = s.U;
        var block = new AsyncBlockExpression(Node(), Block(Calls(s.Bump)), u.Pending, isValueTask: false);
        var spawns = s.Static("Spawns", Block(Run(u.Await(block))));
        var owns = s.Static("Owns", Block(Calls(s.Fetch)));
        owns.ContextBindingsList.Add(new ContextBinding(s.N.Conn, "held"));

        var signatures = s.Solve().Signatures;

        Assert.Equal([s.Bump, block, owns], new object[] { block, spawns, owns }.Select(member => Assert.Single(signatures.Of(member).Reads).Through));
    }
}