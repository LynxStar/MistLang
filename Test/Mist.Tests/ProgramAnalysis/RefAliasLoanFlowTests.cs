using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// What a <c>ref</c> alias lends in the flow (ownership-v3 Requirement 9.4) over hand-built bodies: a <c>ref</c> argument or
/// local below a place lends that place from inside, so the call or the body may write the location it names but may not
/// replace, lend or assign the object that holds it, and a <c>ref</c>-returning call with no body lends what it is given.
/// </summary>
[Trait("Tier", "2")]
public sealed class RefAliasLoanFlowTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType session;
    private readonly Field next;
    private readonly Field count;
    private readonly LocalVariable h;

    public RefAliasLoanFlowTests()
    {
        session = Class("Session", new MemberModifiers { IsOwned = true });
        next = Hold(session, "Next", session);
        count = Hold(session, "Count", f.Int32);
        h = Local("h", session, OwnershipKind.Owned);
    }

    [Theory]
    [InlineData("the ref argument first")]
    [InlineData("the slot first")]
    public void ARefArgumentBelowAPlaceAndThatPlacesSlotAreNotLentToOneCall(string order)
    {
        var two = order == "the ref argument first"
            ? Static("Two", f.Void, RefParameter("id", f.Int32), SlotParameter("t", session))
            : Static("Two", f.Void, SlotParameter("t", session), RefParameter("id", f.Int32));
        Expression[] arguments = order == "the ref argument first"
            ? [Access(Access(Ref(h), next), count), Access(Ref(h), next, 37)]
            : [Access(Ref(h), next), Access(Access(Ref(h), next, 37), count)];

        AssertAt37("MIST0229", Flow(Declare(h, New(session)), Run(Lend(two, arguments))));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARefArgumentBelowAPlaceIsPinnedAgainstALaterArgumentThatReplacesThatPlace(bool replaced)
    {
        var stamp = Static("Stamp", f.Void, RefParameter("id", f.Int32), new Parameter("n", session, new ParameterModifier(false, false, OwnershipKind.Owned)));
        Expression later = replaced ? new ReplaceExpression(HandBuiltModel.Node(), Access(Ref(h), next, 37), New(session), session) : New(session);

        var found = Flow(Declare(h, New(session)), Run(Lend(stamp, Access(Access(Ref(h), next), count), later)));

        if(replaced)
        {
            AssertAt37("MIST0579", found);
        }
        else
        {
            Assert.Empty(found);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARefLocalOverARefReturningCallWithNoBodyLendsTheValueItIsGiven(bool holderWritten)
    {
        var countRef = new Method("CountRef", f.Int32, [], new MemberModifiers { IsRef = true }) { DeclaringType = session };
        var r = new LocalVariable("r", f.Int32) { IsRef = true };
        var three = HandBuiltModel.Literal(f.Int32, 3);
        Statement written = holderWritten ? Run(Assign(Access(Ref(h), next, 37), New(session))) : Run(Assign(Ref(r), three));

        var found = Flow(Declare(h, New(session)), Declare(r, CallOn(Access(Ref(h), next), countRef)), written);

        if(holderWritten)
        {
            AssertAt37("MIST0229", found);
        }
        else
        {
            Assert.Empty(found);
        }
    }

    [Theory]
    [InlineData("readonly ref", "lent readonly ref")]
    [InlineData("ref", "lent ref")]
    public void ARefLocalBelowAHolderKeepsTheHolderFromBeingAssignedWhole(string alias, string described)
    {
        var view = alias == "ref" ? new LocalVariable("v", f.Int32) { IsRef = true } : new LocalVariable("v", session) { IsRef = true, IsReadonly = true };
        Expression named = alias == "ref" ? Access(Access(Ref(h), next), count) : Access(Access(Ref(h), next), next);
        Expression assigned = alias == "ref" ? Ref(h, 37) : Access(Ref(h), next, 37);

        var refused = Assert.Single(Flow(Declare(h, New(session)), Declare(view, named), Run(Assign(assigned, New(session)))));

        Assert.Equal("MIST0234", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
        Assert.EndsWith(described + ".", refused.Message, StringComparison.Ordinal);
    }

    private static void AssertAt37(string number, IReadOnlyList<Diagnostic> found)
    {
        var refused = Assert.Single(found);
        Assert.Equal(number, refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    private IReadOnlyList<Diagnostic> Flow(params Statement[] statements)
    {
        return f.Model.Analyze(new OwnershipAnalyzer(), HandBuiltModel.Block(statements));
    }

    private static Parameter RefParameter(string name, IMistType type)
    {
        return new Parameter(name, type, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Unrestricted)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) };
    }

    private static Parameter SlotParameter(string name, IMistType type)
    {
        return new Parameter(name, type, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Borrowed)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) };
    }

    private static InvocationExpression Lend(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)])
        {
            WrittenRef = [.. method.ParametersList.Select(parameter => parameter.Modifier.IsRef)],
        };
    }
}