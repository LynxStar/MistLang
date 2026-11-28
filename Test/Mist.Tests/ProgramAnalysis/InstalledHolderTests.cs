using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// drop-semantics Requirement 5.9 over hand-built bodies: while a with installs a field, the field and every holder above it
/// are lent to the scope, so nothing that could end the installed value runs inside it. Each such act is one refusal; reads,
/// frozen lends, changes of a sibling and anything after the scope stay admitted.
/// </summary>
[Trait("Tier", "2")]
public sealed class InstalledHolderTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("moves the holder")]
    [InlineData("replaces the holder")]
    [InlineData("assigns the field")]
    [InlineData("lends the holder borrowed")]
    [InlineData("calls a member that replaces the field")]
    public void AnActThatCouldEndTheInstalledFieldIsRefusedOnce(string act)
    {
        var h = f.Local("h", f.Holder, OwnershipKind.Owned);
        var refused = Assert.Single(Analyze(h, Act(act, h)));

        Assert.Equal("MIST0479", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    [Theory]
    [InlineData("lends the holder frozen")]
    [InlineData("reads the field")]
    [InlineData("calls a member that replaces a sibling")]
    public void AnActThatLeavesTheInstalledFieldAloneIsAdmitted(string act)
    {
        var h = f.Local("h", f.Holder, OwnershipKind.Owned);

        Assert.Empty(Analyze(h, Act(act, h)));
    }

    [Fact]
    public void TheHolderMovesFreelyOnceTheScopeEnds()
    {
        var h = f.Local("h", f.Holder, OwnershipKind.Owned);
        var body = HandBuiltModel.Block(Declare(h, f.New(1, f.Holder)), With(Field(h, f.First), HandBuiltModel.Block()), Run(f.Call(Kill(), Ref(h))));

        Assert.Empty(f.AnalyzeMoves(body));
    }

    private IReadOnlyList<Diagnostic> Analyze(LocalVariable h, Statement act)
    {
        return f.AnalyzeMoves(HandBuiltModel.Block(Declare(h, f.New(1, f.Holder)), With(Field(h, f.First), HandBuiltModel.Block(act))));
    }

    private Statement Act(string act, LocalVariable h)
    {
        var at = new LocalReferenceExpression(HandBuiltModel.Node(37), h);
        return act switch
        {
            "moves the holder" => Run(f.Call(Kill(), at)),
            "replaces the holder" => Run(new AssignmentExpression(HandBuiltModel.Node(37), at, f.New(2, f.Holder), f.Holder)),
            "assigns the field" => Run(new AssignmentExpression(HandBuiltModel.Node(37), Field(h, f.First, 37), f.New(2), f.Token)),
            "lends the holder borrowed" => Run(f.Call(Lender(OwnershipKind.Borrowed), at)),
            "lends the holder frozen" => Run(f.Call(Lender(OwnershipKind.Frozen), at)),
            "reads the field" => Run(f.Call(f.Peek, Field(h, f.First))),
            "calls a member that replaces the field" => Run(Calling(at, Replacing(f.First))),
            _ => Run(Calling(at, Replacing(f.Second))),
        };
    }

    private static MemberAccessExpression Field(LocalVariable holder, Field field, int offset = 0)
    {
        return OwnedSlotFragments.Access(new LocalReferenceExpression(HandBuiltModel.Node(offset), holder), field, offset);
    }

    private Method Kill()
    {
        return new Method("Kill", f.Void, [Owned("h", f.Holder)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
    }

    private Method Lender(OwnershipKind tier)
    {
        return new Method("Lend", f.Void, [Tiered("h", f.Holder, tier)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
    }

    private Method Replacing(Field field)
    {
        var self = new ThisExpression(HandBuiltModel.Node(), f.Holder);
        var replace = new AssignmentExpression(HandBuiltModel.Node(), OwnedSlotFragments.Access(self, field), f.New(3), f.Token);
        var method = new Method("Reset" + field.Name, f.Void, [], default) { DeclaringType = f.Holder, DeclaredThisTier = ThisTier.Borrowed, Body = HandBuiltModel.Block(Run(replace)) };
        f.Holder.MethodsList.Add(method);
        return method;
    }

    private InvocationExpression Calling(Expression receiver, Method method)
    {
        var callee = new MemberAccessExpression(HandBuiltModel.Node(37), receiver, method.Name, f.Void);
        return new InvocationExpression(HandBuiltModel.Node(37), callee, [], f.Void, method, []);
    }
}