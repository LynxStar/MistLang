using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.Backends.CSharpTranspiler.Staged.Steps;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend.Staged.Steps;

[Trait("Tier", "1")]
public sealed class FixedReadTests
{
    private readonly LifetimeFragments f = new();

    private readonly StructType gauge = OwnedStruct("Gauge");

    private LoweredBody Lower(Method method)
    {
        var request = TestRequests.Create(method, method.Body!, TypeSubstitution.Empty, LifetimePlan.Empty, new([]), f.Boolean, f.Int32);
        return BodyLowering.Lower(request);
    }

    private Method Static(string name, IMistType result, Expression? value, params Parameter[] parameters)
    {
        return new Method(name, result, [.. parameters], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
            Body = value is null ? null : Block(LifetimeFragments.Return(value)),
        };
    }

    private (Method Member, Method Bump) ReadsItselfThenChanges(MemberType owner, Func<Expression, Expression, Expression> combine)
    {
        var bump = new Method("Bump", f.Int32, [], default) { DeclaringType = owner };
        var changed = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), bump), [], f.Int32, bump, []);
        var value = combine(new ThisExpression(Node(), owner), changed);
        var member = new Method("Direct", value.Type, [], default) { DeclaringType = owner, Body = Block(LifetimeFragments.Return(value)) };
        return (member, bump);
    }

    private Expression Joined(Expression before, Expression after)
    {
        return f.Call(Static("Join", f.Int32, null, new Parameter("before", before.Type), new Parameter("after", f.Int32)), before, after);
    }

    [Fact]
    public void AStructsReceiverIsCopiedBeforeALaterInputCanChangeIt()
    {
        var (member, bump) = ReadsItselfThenChanges(Struct("Tally"), Joined);

        var body = Lower(member);

        Assert.Equal(ArgumentPassing.Reference, body.Self!.Passing);
        Assert.True(body.Block.Statements is [Declare { Initial: Copy { Value: LocalValue read }, Local: var saved },
            Declare { Initial: Call { Target.Declaration: var ran, Receiver: LocalPlace on } },
            Declare { Initial: Call { Arguments: [{ Passing: ArgumentPassing.Value, Value: LocalValue first }, _] } }, Return]
            && read.Local == body.Self && ran == bump && on.Local == body.Self && first.Local == saved);
    }

    [Fact]
    public void AClassReceiverIsReadWithoutACopy()
    {
        var (member, _) = ReadsItselfThenChanges(Class("Cell"), Joined);

        var body = Lower(member);

        Assert.Equal(ArgumentPassing.Value, body.Self!.Passing);
        Assert.True(body.Block.Statements is [Declare { Initial: Call { Receiver: LocalValue on } },
            Declare { Initial: Call { Arguments: [{ Value: LocalValue first }, _] } }, Return]
            && on.Local == body.Self && first.Local == body.Self);
    }

    [Fact]
    public void ATupleElementFixesAStructsReceiverToo()
    {
        var (member, _) = ReadsItselfThenChanges(Struct("Tally"), (before, after) =>
            new TupleLiteralExpression(Node(), [before, after], [null, null], new TupleType([before.Type, after.Type])));

        var body = Lower(member);

        Assert.True(body.Block.Statements is [Declare { Initial: Copy { Value: LocalValue read }, Local: var saved }, Declare { Initial: Call },
            Declare { Initial: Construct { Arguments: [{ Value: LocalValue first }, _] } }, Return]
            && read.Local == body.Self && first.Local == saved);
    }

    [Fact]
    public void BothPlacesOfASwapAreFixedBeforeEitherIsRead()
    {
        var cell = Class("Cell");
        var count = new Field("Count", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = cell };
        cell.FieldsList.Add(count);
        var (left, right) = (new Parameter("left", cell), new Parameter("right", cell));
        Expression side(Parameter holder)
        {
            return new MemberAccessExpression(Node(), LifetimeFragments.Ref(holder), "Count", f.Int32, member: new FieldResult(count, cell, []));
        }

        var swap = new SwapExpression(Node(), side(left), side(right), f.Void);
        var method = new Method("Swap", f.Void, [left, right], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
            Body = Block(LifetimeFragments.Run(swap)),
        };

        var steps = Lower(method).Block.Statements;

        Assert.True(steps is [Declare { Initial: Copy { Value: LocalValue first }, Local: var one },
            Declare { Initial: Copy { Value: LocalValue second }, Local: var two },
            Declare { Initial: Read { Place: MemberPlace { Holder: LocalValue readLeft } } },
            Declare { Initial: Read { Place: MemberPlace { Holder: LocalValue readRight } } },
            Store { Target: MemberPlace { Holder: LocalValue storeLeft } }, Store { Target: MemberPlace { Holder: LocalValue storeRight } }]
            && first.Local.Origin == left && second.Local.Origin == right && readLeft.Local == one && readRight.Local == two
            && storeLeft.Local == one && storeRight.Local == two);
    }

    [Theory]
    [InlineData(false, false, OwnershipKind.Unrestricted, "Value")]
    [InlineData(false, true, OwnershipKind.Unrestricted, "Reference")]
    [InlineData(true, true, OwnershipKind.Unrestricted, "ReadonlyReference")]
    [InlineData(false, false, OwnershipKind.Borrowed, "Reference")]
    [InlineData(false, false, OwnershipKind.Owned, "Value")]
    [InlineData(false, false, OwnershipKind.Frozen, "Value")]
    public void AnOwnedStructParameterIsStorageWhenItIsBorrowedOrWrittenByReference(
        bool isReadonly, bool isRef, OwnershipKind ownership, string expected)
    {
        var parameter = new Parameter("gauge", gauge, new ParameterModifier(isReadonly, isRef, ownership));

        Assert.Equal(System.Enum.Parse<ArgumentPassing>(expected), ProgramFacts.Passing(parameter, gauge));
    }

    [Fact]
    public void ABorrowedReferenceIsPassedAsItsValue()
    {
        var engine = OwnedClass("Engine");

        Assert.Equal(ArgumentPassing.Value, ProgramFacts.Passing(LifetimeFragments.Owned("engine", engine, OwnershipKind.Borrowed), engine));
    }

    [Fact]
    public void ALentOwnedStructIsPassedAsTheLendersStorage()
    {
        var borrowed = LifetimeFragments.Owned("gauge", gauge, OwnershipKind.Borrowed);
        var spin = Static("Spin", f.Int32, Literal(f.Int32, 1), borrowed);
        var mine = LifetimeFragments.Owned("mine", gauge, OwnershipKind.Borrowed);
        var run = Static("Run", f.Int32, f.Call(spin, LifetimeFragments.Ref(mine)), mine);

        var callee = Lower(spin);
        var caller = Lower(run);

        Assert.Equal(ArgumentPassing.Reference, Assert.Single(callee.Parameters).Passing);
        Assert.True(caller.Block.Statements is [Declare { Initial: Call { Arguments: [{ Passing: ArgumentPassing.Reference, Value: LocalPlace lent }] } }, Return]
            && lent.Local == caller.Parameters[0]);
    }

    [Fact]
    public void ALentValueWithNoStorageOfItsOwnIsBoundFirst()
    {
        var spin = Static("Spin", f.Int32, Literal(f.Int32, 1), LifetimeFragments.Owned("gauge", gauge, OwnershipKind.Borrowed));
        var make = Static("Make", gauge, null);
        var run = Static("Run", f.Int32, f.Call(spin, f.Call(make)));

        var steps = Lower(run).Block.Statements;

        Assert.True(steps is [Declare { Initial: Call { Target.Declaration: var made }, Local: var bound },
            Declare { Initial: Call { Arguments: [{ Passing: ArgumentPassing.Reference, Value: LocalPlace lent }] } }, Return]
            && made == make && lent.Local == bound);
    }

    [Fact]
    public void AnOptionalOfAnOwnedStructLentAsStorageIsRefusedByName()
    {
        var spin = Static("Spin", f.Int32, Literal(f.Int32, 1), LifetimeFragments.Owned("gauge", new UnionType([gauge, f.Void]), OwnershipKind.Borrowed));

        var refusal = Assert.Throws<UnsupportedConstructException>(() => Lower(spin));

        Assert.Equal("parameter: an optional or a union of an owned struct lent as its lender's storage", refusal.Message);
    }
}