using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;
using static Mist.Tests.Helpers.PendingTaskFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// The C# backend's stand-in for a task body that would hold a storage location of the frame that made it
/// (<see cref="ProgramAnalysisDiagnostics.AsyncLocationUncapturable"/>): what a lift or an async block evaluates in its task
/// is captured by a lambda, so a by-reference parameter, a <c>ref</c> local or a struct's <c>this</c> there is refused once,
/// and the same value evaluated where the lift stands is not.
/// </summary>
[Trait("Tier", "2")]
public sealed class TaskLocationCaptureTests
{
    private readonly PendingTaskFragments f = new();

    [Theory]
    [InlineData("a ref parameter read in a lift", "n")]
    [InlineData("a ref parameter read in an async block", "n")]
    [InlineData("a ref local read in an async block", "r")]
    [InlineData("a ref parameter a taking call reads at the lift", null)]
    [InlineData("a ref parameter a taking call lends by location", "s")]
    public void ATaskCannotHoldALocationOfTheFrameThatMadeIt(string use, string? refused)
    {
        var twice = Static("Twice", f.Owned.Int32, Tiered("n", f.Owned.Int32, OwnershipKind.Unrestricted));
        var takes = Static("Takes", f.Owned.Int32, Tiered("e", f.Owned.Engine, OwnershipKind.Owned), Tiered("n", f.Owned.Int32, OwnershipKind.Unrestricted));
        var swap = Static("Swap", f.Owned.Int32, Tiered("e", f.Owned.Engine, OwnershipKind.Owned), Tiered("s", f.Owned.Engine, OwnershipKind.Borrowed, isRef: true));
        var n = Bound(Tiered("n", f.Owned.Int32, OwnershipKind.Unrestricted, isRef: true));
        var s = Bound(Tiered("s", f.Owned.Engine, OwnershipKind.Borrowed, isRef: true));
        var r = new LocalVariable("r", f.Owned.Int32) { IsRef = true };
        Statement task = use switch
        {
            "a ref parameter read in a lift" => Run(Lift(Call(twice, Ref(n, 37)))),
            "a ref parameter read in an async block" => Run(Block(Run(Call(twice, Ref(n, 37))))),
            "a ref local read in an async block" => Run(Block(Run(Call(twice, Ref(r, 37))))),
            "a ref parameter a taking call reads at the lift" => Run(Lift(Call(takes, New(f.Owned.Engine), Ref(n, 37)))),
            _ => Run(Lift(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), swap), [New(f.Owned.Engine), Ref(s, 37)], f.Owned.Int32, swap, [])
            {
                WrittenRef = [false, true],
            })),
        };

        AssertRefused(f.Owned.Model.Analyze(new SlotBorrowAnalyzer(), HandBuiltModel.Block(Declare(r, Ref(n)), task)), refused);
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "p")]
    public void AReadonlyRefOwnedParameterIsALocationOnlyOfASyncMember(bool asynchronous, string? refused)
    {
        var look = Static("Look", f.Owned.Int32, Tiered("e", f.Owned.Engine, OwnershipKind.Frozen));
        var p = Tiered("p", f.Owned.Engine, OwnershipKind.Unrestricted, isRef: true, isReadonly: true);
        var member = new Method("Go", f.Task, [p], new MemberModifiers { IsStatic = true, IsAsync = asynchronous })
        {
            Body = HandBuiltModel.Block(Run(Lift(Call(look, Ref(Bound(p), 37))))),
        };

        AssertRefused(f.Owned.Model.Analyze(new SlotBorrowAnalyzer(), member.Body, member: member), refused);
    }

    [Theory]
    [InlineData(true, true, null)]
    [InlineData(false, true, "p")]
    [InlineData(true, false, null)]
    public void AnAsyncMembersCellParameterIsNoLocationOfItsFrame(bool asynchronous, bool bare, string? refused)
    {
        var look = Static("Look", f.Owned.Int32, Tiered("e", f.Owned.Engine, OwnershipKind.Frozen));
        var p = Tiered("p", f.Owned.Engine, bare ? OwnershipKind.Unrestricted : OwnershipKind.Borrowed, isRef: true);
        var member = new Method("Go", f.Task, [p], new MemberModifiers { IsStatic = true, IsAsync = asynchronous })
        {
            Body = HandBuiltModel.Block(Run(Lift(Call(look, Ref(Bound(p), 37))))),
        };

        AssertRefused(f.Owned.Model.Analyze(new SlotBorrowAnalyzer(), member.Body, member: member), refused);
    }

    [Theory]
    [InlineData("a lift of a bare call", "this")]
    [InlineData("an async block reading a field", "this")]
    [InlineData("a lift of a static call", null)]
    public void ATaskCannotHoldTheThisOfAStruct(string use, string? refused)
    {
        var point = HandBuiltModel.Struct("Point");
        var x = Hold(point, "X", f.Owned.Int32);
        var get = f.Owned.Method(point, "Get", ThisTier.None);
        var twice = Static("Twice", f.Owned.Int32, Tiered("n", f.Owned.Int32, OwnershipKind.Unrestricted));
        Statement task = use switch
        {
            "a lift of a bare call" => Run(Lift(Call(get))),
            "an async block reading a field" => Run(Block(Run(Call(twice, Read(x))))),
            _ => Run(Lift(Call(twice, HandBuiltModel.Literal(f.Owned.Int32, 1L)))),
        };
        var member = f.Owned.Body(point, "Go", ThisTier.None, task);

        AssertRefused(f.Owned.Model.Analyze(new SlotBorrowAnalyzer(), member.Body!, owner: point, member: member), refused);
    }

    [Theory]
    [InlineData(ThisTier.Borrowed, null)]
    [InlineData(ThisTier.ReadonlyRef, "MIST0603")]
    public void ALiftOfThisIsHeldByTheCellOfAnAsyncMemberThatChangesItsStructReceiver(ThisTier tier, string? number)
    {
        var bump = f.Owned.Method(f.Owned.Margin, "Bump", ThisTier.Borrowed);
        var go = new Method("Go", f.Owned.Void, [], DeclarationFragments.Public with { IsAsync = true })
        {
            DeclaringType = f.Owned.Margin,
            DeclaredThisTier = tier,
            DeclarationNode = HandBuiltModel.Node(),
            Body = HandBuiltModel.Block(Run(Lift(Call(bump)))),
        };
        f.Owned.Margin.MethodsList.Add(go);

        var found = f.Owned.Model.Analyze(new SlotBorrowAnalyzer(), go.Body, types: [f.Owned.Margin], owner: f.Owned.Margin, member: go);

        if(number is null)
        {
            Assert.Empty(found);
        }
        else
        {
            Assert.Equal(number, Assert.Single(found).Number.Value);
        }
    }

    private AsyncExpression Lift(Expression call)
    {
        return new AsyncExpression(HandBuiltModel.Node(), call, f.Task, isLift: true);
    }

    private AsyncBlockExpression Block(params Statement[] statements)
    {
        return new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(statements), f.Task, isValueTask: false);
    }

    private static void AssertRefused(IReadOnlyList<Diagnostic> found, string? subject)
    {
        if(subject is null)
        {
            Assert.Empty(found);
            return;
        }

        var diagnostic = Assert.Single(found);
        Assert.Equal("MIST0603", diagnostic.Number.Value);
        Assert.StartsWith($"Cannot use '{subject}' in ", diagnostic.Message, StringComparison.Ordinal);
    }
}