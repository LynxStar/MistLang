using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// What a method's dependent parameter binds from each kind of argument slot (runtime-dependent-values
/// Requirements 8.3, 8.4, 11.5 and 11.8): a literal or a dependent parameter as it is, and any other slot of a
/// class, a struct or an abstract, a capture included, as a capture that reads the argument's own slot.
/// </summary>
[Trait("Tier", "1")]
public sealed class SlotInferenceDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly TypeParameter n;
    private readonly Method len;
    private readonly AbstractType sized;
    private readonly Method count;

    public SlotInferenceDecisionTests()
    {
        var scope = new Scope(null);
        n = new TypeParameter("N", 0, scope, null) { IsDependent = true, Domain = (MistType)slots.Int };
        len = new Method("Len", slots.Int, [new Parameter("a", slots.ArrayOf(n))], default) { Scope = scope };
        len.TypeParametersList.Add(n);
        sized = (AbstractType)HandBuiltSlots.Generic(new AbstractType("ISized<>", "Probe", new Scope(null), null, null), "N", slots.Int);
        count = new Method("Count", slots.Int, [new Parameter("s", slots.Closed(sized, n))], default) { Scope = scope };
        count.TypeParametersList.Add(n);
    }

    private static string? ReadFrom(IMistType? inferred)
    {
        return inferred is CapturedValue { Capture.Initializer: MemberAccessExpression { Receiver: LocalReferenceExpression { Local.Name: var name } } } ? name : null;
    }

    private (IMistType?[] Inferred, SlotInference Slots, TypeArgumentConflict? Conflict) Infer(Method method, params Expression[] arguments)
    {
        var inference = new SlotInference(slots.Refinements.Built.Interner);
        var inferred = TypeArgumentInference.Infer(method, arguments, TypeSubstitution.Empty, slots.Refinements.Built.Interner, null, out var conflict, null, inference);
        return (inferred, inference, conflict);
    }

    [Fact]
    public void ALiteralAndADependentParameterBindAsTheyAreAndACaptureBindsTheArgumentsOwnRead()
    {
        var literal = slots.Literal(3);
        var captured = slots.Capture(new LocalVariable("k", slots.Int)).Value;
        var forwarded = slots.Dependent("M");
        var a = HandBuiltRefinements.Local(slots.ArrayOf(captured), "a");

        Assert.Same(literal, Infer(len, HandBuiltRefinements.Local(slots.ArrayOf(literal), "a")).Inferred[0]);
        Assert.Same(forwarded, Infer(len, HandBuiltRefinements.Local(slots.ArrayOf(forwarded), "a")).Inferred[0]);

        var bound = Assert.IsType<CapturedValue>(Infer(len, a).Inferred[0]);

        Assert.NotSame(captured, bound);
        Assert.Same(a, Assert.IsType<MemberAccessExpression>(bound.Capture.Initializer).Receiver);
    }

    [Fact]
    public void ACaptureNestedInAnArgumentsTypeArgumentBindsNothingAndIsRefused()
    {
        var box = HandBuiltModel.Class("Box<>");
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        var boxed = new Method("Boxed", slots.Int, [new Parameter("b", slots.Closed(box, slots.ArrayOf(n)))], default) { Scope = new Scope(null) };
        boxed.TypeParametersList.Add(n);
        var argument = HandBuiltRefinements.Local(slots.Closed(box, slots.ArrayOf(slots.Capture(new LocalVariable("k", slots.Int)).Value)), "b");

        var (inferred, inference, _) = Infer(boxed, argument);

        Assert.Null(inferred[0]);
        Assert.Same(n, inference.RefusedFor(boxed)?.Parameter);
        Assert.Same(slots.Literal(3), Infer(boxed, HandBuiltRefinements.Local(slots.Closed(box, slots.ArrayOf(slots.Literal(3))), "b")).Inferred[0]);
    }

    [Fact]
    public void AClosingNestedInAnArrayCannotInferItsCapturedSlot()
    {
        var cell = HandBuiltSlots.Generic(HandBuiltModel.Struct("Cell<>"), "N", slots.Int);
        var parameterType = slots.Closed(slots.Array, slots.Closed(cell, n), UnknownType.Instance);
        var first = new Method("FirstOf", slots.Closed(cell, n), [new Parameter("cells", parameterType)], default) { Scope = new Scope(null) };
        first.TypeParametersList.Add(n);
        var range = slots.Refinements.Between(slots.Int, 11L, 29L, "Range");
        var capture = slots.Capture(new LocalVariable("x", range), slots.Int);
        var array = slots.Closed(slots.Array, slots.Closed(cell, capture.Value), slots.Literal(1));
        var argument = HandBuiltRefinements.Local(array, "cells");

        var (inferred, inference, conflict) = Infer(first, argument);

        Assert.Null(conflict);
        Assert.Null(inferred[0]);
        Assert.Same(n, inference.RefusedFor(first)?.Parameter);
        Assert.Same(array, inference.RefusedFor(first)?.Type);
        Assert.Empty(inference.CapturesOf(first));
    }

    [Fact]
    public void TheUnknownSlotOfAClassBindsACaptureThatReadsTheArgumentsSlot()
    {
        var a = HandBuiltRefinements.Local(slots.ArrayOf(new UnknownValueType(slots.Int)), "a");

        var (inferred, inference, conflict) = Infer(len, a);

        Assert.Null(conflict);
        var bound = Assert.IsType<CapturedValue>(inferred[0]);
        var capture = Assert.Single(inference.CapturesOf(len));
        Assert.Same(bound.Capture, capture);
        var read = Assert.IsType<MemberAccessExpression>(capture.Initializer);
        Assert.Same(a, read.Receiver);
        Assert.Same(slots.Array.TypeParametersList[1], Assert.IsType<TypeResult>(read.Member).Type);
        Assert.Same(slots.Int, read.Type);
        Assert.Same(slots.Int, capture.Type);
        Assert.Null(inference.RefusedFor(len));
    }

    [Fact]
    public void TheUnknownSlotOfAClassWithNoValueDomainIsReadThroughTheSlotsContract()
    {
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        var size = new Method("Size", slots.Int, [new Parameter("r", slots.Closed(ring, n))], default) { Scope = new Scope(null) };
        size.TypeParametersList.Add(n);
        var r = HandBuiltRefinements.Local(slots.Closed(ring, UnknownType.Instance), "r");

        var (inferred, inference, conflict) = Infer(size, r);

        Assert.Null(conflict);
        var bound = Assert.IsType<CapturedValue>(inferred[0]);
        var read = Assert.IsType<MemberAccessExpression>(bound.Capture.Initializer);
        Assert.Same(r, read.Receiver);
        Assert.Same(ring.TypeParametersList[0], Assert.IsType<TypeResult>(read.Member).Type);
        Assert.Same(slots.Int, read.Type);
        Assert.Same(slots.Int, bound.Capture.Type);
        Assert.Null(inference.RefusedFor(size));
    }

    [Fact]
    public void TheUnknownSlotADerivedStructInheritsIsReadThroughItsBaseSoTheReadNamesTheAncestorsClosing()
    {
        var tag = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Tag<>"), "N", slots.Int);
        var sub = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Sub<>"), "M", slots.Int);
        sub.BaseType = slots.Closed(tag, sub.TypeParametersList[0]);
        var one = new Method("One", slots.Int, [new Parameter("t", slots.Closed(tag, n))], default) { Scope = new Scope(null) };
        one.TypeParametersList.Add(n);
        var unknown = new UnknownValueType(slots.Int);
        var s = HandBuiltRefinements.Local(slots.Closed(sub, unknown), "s");

        var (inferred, _, conflict) = Infer(one, s);

        Assert.Null(conflict);
        var read = Assert.IsType<MemberAccessExpression>(Assert.IsType<CapturedValue>(inferred[0]).Capture.Initializer);
        var found = Assert.IsType<TypeResult>(read.Member);
        Assert.Same(tag.TypeParametersList[0], found.Type);
        Assert.Equal([sub.BaseType.FullyQualifiedName], found.BaseConstructions?.Select(step => step.FullyQualifiedName));
        Assert.Equal(slots.Closed(tag, unknown).FullyQualifiedName, InstanceSlotRead.Closing(found, slots.Closed(sub, unknown), null)?.FullyQualifiedName);
    }

    [Fact]
    public void TheSecondArgumentWithAnUnknownSlotMakesNoCaptureOfItsOwn()
    {
        var blit = new Method("Blit", slots.Int, [new Parameter("source", slots.ArrayOf(n)), new Parameter("target", slots.ArrayOf(n))], default) { Scope = new Scope(null) };
        blit.TypeParametersList.Add(n);
        var a = HandBuiltRefinements.Local(slots.ArrayOf(new UnknownValueType(slots.Int)), "a");
        var b = HandBuiltRefinements.Local(slots.ArrayOf(new UnknownValueType(slots.Int)), "b");

        var (inferred, inference, conflict) = Infer(blit, a, b);

        Assert.Null(conflict);
        var capture = Assert.Single(inference.CapturesOf(blit));
        Assert.Same(capture.Value, inferred[0]);
        Assert.Same(a, Assert.IsType<MemberAccessExpression>(capture.Initializer).Receiver);
    }

    [Fact]
    public void TheUnknownSlotOfAnAbstractBindsACaptureThatReadsTheClosingTheArgumentHolds()
    {
        var some = HandBuiltRefinements.Local(slots.Closed(sized, new UnknownValueType(slots.Int)), "some");

        var (inferred, inference, conflict) = Infer(count, some);

        Assert.Null(conflict);
        var bound = Assert.IsType<CapturedValue>(inferred[0]);
        Assert.Same(bound.Capture, Assert.Single(inference.CapturesOf(count)));
        var read = Assert.IsType<MemberAccessExpression>(bound.Capture.Initializer);
        Assert.Same(some, read.Receiver);
        Assert.Same(sized.TypeParametersList[0], Assert.IsType<TypeResult>(read.Member).Type);
        Assert.Null(inference.RefusedFor(count));
    }

    [Fact]
    public void ANamedClosingOfAnAbstractBindsItsValue()
    {
        var one = HandBuiltRefinements.Local(slots.Closed(sized, slots.Literal(1)), "one");

        var (inferred, inference, _) = Infer(count, one);

        Assert.Same(slots.Literal(1), inferred[0]);
        Assert.Null(inference.RefusedFor(count));
    }

    [Fact]
    public void TheFirstArgumentKeepsTheParameterAndTheSecondDoesNotMergeIntoIt()
    {
        var scope = new Scope(null);
        var blit = new Method("Blit", slots.Int, [new Parameter("source", slots.ArrayOf(n)), new Parameter("target", slots.ArrayOf(n))], default) { Scope = scope };
        blit.TypeParametersList.Add(n);
        var first = slots.Capture(new LocalVariable("k", slots.Int)).Value;
        var second = slots.Capture(new LocalVariable("m", slots.Int)).Value;

        var (inferred, _, conflict) = Infer(blit, HandBuiltRefinements.Local(slots.ArrayOf(first), "b"), HandBuiltRefinements.Local(slots.ArrayOf(second), "c"));
        var (literals, _, _) = Infer(blit, HandBuiltRefinements.Local(slots.ArrayOf(first), "b"), HandBuiltRefinements.Local(slots.ArrayOf(slots.Literal(3)), "c"));

        Assert.Null(conflict);
        Assert.Equal("b", ReadFrom(inferred[0]));
        Assert.Equal("b", ReadFrom(literals[0]));
    }
}