using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ClosingSiteLookupTests
{
    private const int At = 41;

    private readonly HandBuiltSlots slots = new();
    private readonly MemberType ring;
    private readonly ClassType buffer;
    private readonly TypeParameter capacity;
    private readonly TypeParameter width;
    private readonly LocalVariable a;
    private readonly LocalVariable b;

    public ClosingSiteLookupTests()
    {
        ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        buffer = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Buffer<,>"), "Capacity", slots.Int);
        capacity = buffer.TypeParametersList[0];
        width = new TypeParameter("Width", 1, buffer.Scope, buffer) { IsDependent = true, Domain = (MistType)slots.Int };
        buffer.TypeParametersList.Add(width);
        a = new LocalVariable("a", slots.Int);
        b = new LocalVariable("b", slots.Int);
    }

    private IMistType Void => slots.Refinements.Built.Type("Void");

    private ClosingSites Sites(params Statement[] statements)
    {
        return ClosingSites.Of(slots.Refinements.Built.Context(new RefinementAnalyzer(), new DiagnosticBag(), HandBuiltModel.Block(statements)));
    }

    private static Method Static(string name, IMistType returned)
    {
        return new Method(name, returned, [], new MemberModifiers { IsStatic = true });
    }

    private Method Generic(string name, params string[] parameters)
    {
        var method = new Method(name, Void, [], new MemberModifiers()) { DeclaringType = buffer };
        foreach(var parameter in parameters)
        {
            method.TypeParametersList.Add(new TypeParameter(parameter, method.TypeParametersList.Count, buffer.Scope, buffer)
            {
                IsDependent = true,
                Domain = (MistType)slots.Int,
                DeclaringMethod = method,
            });
        }

        return method;
    }

    private static SlotCapture Read(Expression receiver, TypeParameter slot, int position)
    {
        return new SlotCapture($"buffer.{slot.Name}", slot.Domain!, slot.Domain!, new MemberAccessExpression(HandBuiltModel.Node(), receiver, slot.Name, slot.Domain!), position);
    }

    private static InvocationExpression Calling(Expression receiver, Method method, params SlotCapture[] captures)
    {
        return new InvocationExpression(HandBuiltModel.Node(At), new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, method.ReturnType), [], method.ReturnType, method, [])
        {
            Captures = captures,
        };
    }

    private void Record(Method method, InvocationExpression call, TypeSubstitution closing)
    {
        slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordMethod(method, [.. method.TypeParametersList.Select(parameter => closing.Bindings[parameter])], closing, call.Node);
    }

    [Fact]
    public void AProofForALentArrayElementKeepsTheBorrowedType()
    {
        var page = HandBuiltModel.OwnedClass("Page");
        var element = slots.Refinements.Built.Interner.GetOrCreateQualifiedType(page, OwnershipKind.Borrowed);
        var lender = HandBuiltRefinements.Local(page);
        var literal = new ArrayLiteralExpression(HandBuiltModel.Node(), element, [lender], slots.Closed(slots.Array, element, slots.Literal(1)));

        var sites = Sites(HandBuiltRefinements.Evaluate(literal));

        Assert.Same(element, sites.TargetOf(lender)?.Type);
    }

    [Fact]
    public void ACoalescingArgumentMeetsTheInferredClosingWithoutAnotherProofAgainstTheOpenParameter()
    {
        var take = Generic("Take", "Size");
        var open = slots.Closed(ring, take.TypeParametersList[0]);
        take.ParametersList.Add(new Parameter("value", open));
        var closed = slots.Closed(ring, slots.Literal(4));
        var maybe = HandBuiltRefinements.Local(slots.Refinements.Built.Interner.GetOrCreateUnionType([closed, Void]), "maybe");
        var fallback = HandBuiltRefinements.Local(closed);
        var argument = new CoalesceExpression(HandBuiltModel.Node(), maybe, fallback, open);
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), take), [argument], Void, take, [closed]);

        Assert.Same(open, Sites(HandBuiltRefinements.Evaluate(argument)).TargetOf(fallback)?.Type);
        Assert.Null(Sites(HandBuiltRefinements.Evaluate(call)).TargetOf(fallback));
    }

    public static TheoryData<string> StatingReceivers { get; } = ["method name", "member access"];

    [Theory]
    [MemberData(nameof(StatingReceivers))]
    public void ACallsOwnCaptureBelongsToTheCallUnlessItIsWrittenInsideATypeTheCallStates(string stating)
    {
        var bare = slots.Capture(a, slots.Int);
        var nested = slots.Capture(b, slots.Int);
        var make = Static("Make", Void);
        IReadOnlyList<IMistType> stated = [bare.Value, slots.Closed(ring, nested.Value)];
        Expression callee = stating == "method name"
            ? new MethodReferenceExpression(HandBuiltModel.Node(), make, stated)
            : new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(Void, "factory"), make.Name, Void, stated);
        var call = new InvocationExpression(HandBuiltModel.Node(), callee, [], Void, make, []) { Captures = [bare, nested] };

        var sites = Sites(HandBuiltRefinements.Evaluate(call));

        Assert.Same(call, sites.CallOf(bare));
        Assert.Null(sites.CallOf(nested));
        Assert.Same(bare, Assert.Single(sites.Values));
    }

    [Fact]
    public void EachCallsOwnCaptureBelongsToThatCallWhereverItIsNested()
    {
        var inner = slots.Capture(a, slots.Int);
        var outer = slots.Capture(b, slots.Int);
        var make = Static("Make", slots.Int);
        var take = Static("Take", Void);
        var made = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), make, [inner.Value]), [], slots.Int, make, [])
        {
            Captures = [inner],
        };
        var taking = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), take, [outer.Value]), [made], Void, take, [slots.Int])
        {
            Captures = [outer],
        };

        var sites = Sites(HandBuiltRefinements.Evaluate(taking));

        Assert.Same(made, sites.CallOf(inner));
        Assert.Same(taking, sites.CallOf(outer));
    }

    [Fact]
    public void AReceiversOwnCapturesStandForOneValueButBelongToNoCall()
    {
        var e = new LocalVariable("e", slots.Closed(ring, slots.Int));
        var run = Static("Run", Void);
        var own = Read(HandBuiltRefinements.Read(e), ring.TypeParametersList[0], 97);
        var element = slots.Capture(a, slots.Int);
        var indexed = new IndexExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(Void, "rings"), slots.Refinements.Literal(0L), Void) { Captures = [element] };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(e), run.Name, Void) { Captures = [own] };
        var call = new InvocationExpression(HandBuiltModel.Node(), callee, [indexed], Void, run, [Void]);

        var sites = Sites(HandBuiltRefinements.Evaluate(call));

        Assert.Equal(2, sites.Values.Count);
        Assert.Contains(own, sites.Values);
        Assert.Contains(element, sites.Values);
        Assert.Null(sites.CallOf(own));
        Assert.Null(sites.CallOf(element));
    }

    [Fact]
    public void AMethodGroupsOwnCaptureStandsForOneValueUnlessWrittenInsideATypeTheGroupStates()
    {
        var bare = slots.Capture(a, slots.Int);
        var nested = slots.Capture(b, slots.Int);
        var make = Static("Make", Void);
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(), null, make, slots.Refinements.Built.Interner.GetOrCreateFunctionType([], Void))
        {
            TypeArguments = [bare.Value, slots.Closed(ring, nested.Value)],
            Captures = [bare, nested],
        };

        var sites = Sites(HandBuiltRefinements.Evaluate(group));

        Assert.Same(bare, Assert.Single(sites.Values));
        Assert.Null(sites.CallOf(bare));
    }

    [Fact]
    public void ATypeWrittenForALocalOrACreationClosesWithCapturesThatAreNotOneValue()
    {
        var written = slots.Capture(a, slots.Int);
        var created = slots.Capture(b, slots.Int);
        var creation = new NewExpression(HandBuiltModel.Node(), slots.Closed(ring, created.Value), [], null, [], []) { Captures = [created] };

        var sites = Sites(HandBuiltSlots.Declare(new LocalVariable("r", slots.Closed(ring, written.Value)), creation, written));

        Assert.True(sites.Declares(written));
        Assert.True(sites.Declares(created));
        Assert.Empty(sites.Values);
        Assert.Null(sites.CallOf(created));
    }

    [Fact]
    public void AReceiversUndeclaredSlotYieldsTheWholeClosingOfTheCallAtTheCall()
    {
        var fill = Generic("Fill", "Size");
        var receiver = HandBuiltRefinements.Local(slots.Closed(buffer, slots.Int, slots.Int), "buffer");
        var own = Read(receiver, capacity, 98);
        var four = slots.Literal(4);
        var call = Calling(receiver, fill);
        Record(fill, call, TypeSubstitution.Empty.With(capacity, own.Value).With(fill.TypeParametersList[0], four));

        var sites = Sites(HandBuiltRefinements.Evaluate(call));

        var (closing, at) = Assert.Single(sites.ReceivedBy(receiver));
        Assert.Same(call.Node, at);
        Assert.Equal(2, closing.Count);
        Assert.Same(own.Value, closing[capacity]);
        Assert.Same(four, closing[fill.TypeParametersList[0]]);
        Assert.False(sites.Declares(own));
        Assert.Empty(sites.ReceivedBy(own.Initializer));
    }

    [Fact]
    public void AReceiverYieldsEachCallOnceHoweverManyOfItsSlotsAndParametersTheCallCloses()
    {
        var fill = Generic("Fill", "Size", "Forwarded");
        var forwarded = new TypeParameter("T", 0, new Scope(null), null) { IsDependent = true, Domain = (MistType)slots.Int };
        var receiver = HandBuiltRefinements.Local(slots.Closed(buffer, slots.Int, slots.Int), "buffer");
        var call = Calling(receiver, fill);
        Record(fill, call, TypeSubstitution.Empty
            .With(capacity, Read(receiver, capacity, 98).Value).With(width, Read(receiver, width, 99).Value)
            .With(fill.TypeParametersList[0], slots.Literal(4)).With(fill.TypeParametersList[1], forwarded));

        var sites = Sites(HandBuiltRefinements.Evaluate(call));

        var (closing, at) = Assert.Single(sites.ReceivedBy(receiver));
        Assert.Same(call.Node, at);
        Assert.Equal(4, closing.Count);
    }

    [Fact]
    public void ACallThatOnlyForwardsItsMethodSlotStillYieldsItsClosingToTheReceiver()
    {
        var fill = Generic("Fill", "Forwarded");
        var forwarded = new TypeParameter("T", 0, new Scope(null), null) { IsDependent = true, Domain = (MistType)slots.Int };
        var receiver = HandBuiltRefinements.Local(slots.Closed(buffer, slots.Int, slots.Int), "buffer");
        var own = Read(receiver, capacity, 98);
        var call = Calling(receiver, fill);
        Record(fill, call, TypeSubstitution.Empty.With(capacity, own.Value).With(fill.TypeParametersList[0], forwarded));

        var sites = Sites(HandBuiltRefinements.Evaluate(call));

        var (closing, _) = Assert.Single(sites.ReceivedBy(receiver));
        Assert.Same(forwarded, closing[fill.TypeParametersList[0]]);
    }

    public static TheoryData<string> ClosingsNotReceived { get; } = ["slot declared at the call", "slot closing a written type"];

    [Theory]
    [MemberData(nameof(ClosingsNotReceived))]
    public void AReceiverYieldsNothingForASlotSomeNodeDeclaresOrForAClosingOfNoMethod(string shape)
    {
        var fill = Generic("Fill", "Size");
        var receiver = HandBuiltRefinements.Local(slots.Closed(buffer, slots.Int, slots.Int), "buffer");
        var own = Read(receiver, capacity, 98);
        var call = Calling(receiver, fill, shape == "slot declared at the call" ? [own] : []);
        if(shape == "slot declared at the call")
        {
            Record(fill, call, TypeSubstitution.Empty.With(capacity, own.Value).With(fill.TypeParametersList[0], slots.Literal(4)));
        }
        else
        {
            slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordType(buffer, [own.Value, slots.Literal(4)], call.Node);
        }

        var sites = Sites(HandBuiltRefinements.Evaluate(call));

        Assert.Empty(sites.ReceivedBy(receiver));
    }
}