using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class DiscardedStatementEmissionTests
{
    private readonly LifetimeFragments f = new();

    private readonly LocalVariable n;

    public DiscardedStatementEmissionTests()
    {
        n = f.Local("n", f.Int32);
    }

    [Fact]
    public void APropertyReadWrittenAsAStatement_IsAssignedToTheDiscard()
    {
        var owner = HandBuiltModel.Class("C");
        var property = new Property("P", f.Int32, new MemberModifiers()) { DeclaringType = owner, Getter = new PropertyAccessor { Body = HandBuiltModel.Block() } };
        var read = new MemberAccessExpression(HandBuiltModel.Node(), LifetimeFragments.Ref(f.Local("c", owner)), "P", f.Int32, member: new PropertyResult(property, owner, []));

        Assert.Contains("_ = c.P;", Emitted(read), StringComparison.Ordinal);
    }

    [Fact]
    public void ACallOrAnAssignmentWrittenAsAStatement_KeepsItsBareForm()
    {
        Assert.DoesNotContain("_ =", Emitted(f.Call(f.Risky)), StringComparison.Ordinal);
        Assert.DoesNotContain("_ =", Emitted(LifetimeFragments.Assign(n, HandBuiltModel.Literal(f.Int32, 2L))), StringComparison.Ordinal);
    }

    [Fact]
    public void ACastOverAValueThatEndsAtTheStatement_StillEndsThere()
    {
        var emitted = Emitted(new CastExpression(HandBuiltModel.Node(), f.Call(f.Make), f.Token, [], f.Token));

        Assert.Contains("MistOwnership.Ended(", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("_ =", emitted, StringComparison.Ordinal);
    }

    private static string Emitted(Expression statement)
    {
        return LifetimeFragments.Emitted(HandBuiltModel.Block(LifetimeFragments.Run(statement)));
    }
}