using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class SlotRouteDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType ring;
    private readonly ClassType wrapper;
    private readonly ClassType matrix;
    private readonly ClassType buffer;
    private readonly ClassType fixedBox;
    private readonly ClassType list;
    private readonly Method len;

    public SlotRouteDecisionTests()
    {
        ring = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        wrapper = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Wrapper<>"), "N", slots.Int);
        buffer = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Buffer<>"), "N", slots.Int);
        fixedBox = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Fixed<>"), "K", slots.Int);
        list = HandBuiltModel.Class("List<>");
        list.TypeParametersList.Add(new TypeParameter("T", 0, list.Scope, list));
        matrix = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Matrix<,>"), "Rows", slots.Int);
        matrix.TypeParametersList.Add(new TypeParameter("Cols", 1, matrix.Scope, matrix) { IsDependent = true, Domain = (MistType)slots.Int });
        var n = new TypeParameter("N", 0, new Scope(null), null) { IsDependent = true, Domain = (MistType)slots.Int };
        len = new Method("Len", slots.Int, [new Parameter("a", slots.ArrayOf(n))], default) { Scope = new Scope(null) };
        len.TypeParametersList.Add(n);
        n.DeclaringMethod = len;
    }

    private HashSet<TypeParameter> Routed(
        IEnumerable<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> closings, params TypeParameter[] reads)
    {
        return SlotRoutes.Discover(closings, reads, [ring, wrapper, matrix, buffer, fixedBox, len]);
    }

    [Fact]
    public void AClosingFilledWithACaptureRoutesItsSlotAndALiteralDoesNot()
    {
        var capture = slots.Capture(new LocalVariable("n", slots.Int));

        var routed = Routed([(ring, [capture.Value]), (fixedBox, [slots.Literal(3)]), (len, [slots.Literal(3)])]);

        Assert.Equal([ring.TypeParametersList[0]], routed);
    }

    [Fact]
    public void AValueRoutedParameterForwardedIntoASlotRoutesThatSlot()
    {
        var capture = slots.Capture(new LocalVariable("n", slots.Int));

        var routed = Routed([(ring, [wrapper.TypeParametersList[0]]), (wrapper, [capture.Value])]);

        Assert.Contains(wrapper.TypeParametersList[0], routed);
        Assert.Contains(ring.TypeParametersList[0], routed);
        Assert.Equal(2, routed.Count);
    }

    [Fact]
    public void ASlotReadThroughUnknownIsRouted()
    {
        var routed = Routed([(buffer, [slots.Literal(4)])], buffer.TypeParametersList[0]);

        Assert.Equal([buffer.TypeParametersList[0]], routed);
    }

    [Fact]
    public void AReadThroughUnknownRoutesNothingWhereTheDeclarationsBaseAnswersIt()
    {
        var slot = buffer.TypeParametersList[0];
        var cols = matrix.TypeParametersList[1];

        Assert.Empty(SlotRoutes.ReadThroughUnknown(Read(slots.Closed(buffer, UnknownType.Instance), slot)));
        Assert.Empty(SlotRoutes.ReadThroughUnknown(Read(slots.Closed(matrix, UnknownType.Instance, slots.Literal(2)), cols)));
        Assert.Empty(SlotRoutes.ReadThroughUnknown(Read(slots.Closed(buffer, slots.Literal(4)), slot)));
    }

    [Fact]
    public void AReadThroughUnknownOfADeclarationNoBaseAnswersIsRouted()
    {
        var stack = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Stack<>"), "N", slots.Int);
        stack.Modifiers = new MemberModifiers { IsRef = true };
        var slot = stack.TypeParametersList[0];

        Assert.Same(slot, Assert.Single(SlotRoutes.ReadThroughUnknown(Read(slots.Closed(stack, UnknownType.Instance), slot))));
    }

    [Fact]
    public void ACreationAndATypeValueNamingAClosingThatHoldsUnknownNeedItsDeclarationsSlotsAndATestOrCastDoesNot()
    {
        var partly = slots.Closed(matrix, UnknownType.Instance, slots.Literal(2));
        var known = slots.Closed(matrix, slots.Literal(3), slots.Literal(2));
        var scrutinee = HandBuiltRefinements.Local(slots.Int, "o");
        var optional = slots.Refinements.Built.Interner.GetOrCreateUnionType([slots.Closed(ring, UnknownType.Instance), slots.Refinements.Built.Type("Void")]);

        Assert.Empty(SlotRoutes.Unspelled(new TypeTestPattern(HandBuiltModel.Node(), partly, null)));
        Assert.Empty(SlotRoutes.Unspelled(new AsExpression(HandBuiltModel.Node(), scrutinee, partly, AsConversionKind.Narrowing, null, partly)));
        Assert.Equal(matrix.TypeParametersList, SlotRoutes.Unspelled(new NewExpression(HandBuiltModel.Node(), partly, [], null, [], [])));
        Assert.Equal(ring.TypeParametersList, SlotRoutes.Unspelled(new TypeLiteralExpression(HandBuiltModel.Node(), optional, slots.Int)));
        Assert.Equal(ring.TypeParametersList, SlotRoutes.Unspelled(new TypeTestPattern(HandBuiltModel.Node(), optional, null)));
        Assert.Empty(SlotRoutes.Unspelled(new TypeTestPattern(HandBuiltModel.Node(), known, null)));
        Assert.Empty(SlotRoutes.Unspelled(HandBuiltRefinements.Local(partly, "p")));
    }

    [Fact]
    public void ACreationNamingAnAbstractClosingRoutesItsUnknownSlot()
    {
        var shape = HandBuiltSlots.Generic(new AbstractType("IShape<>", "Probe", new Scope(null), null, null), "N", slots.Int);
        var type = slots.Closed(list, slots.Closed(shape, UnknownType.Instance));

        Assert.Equal(shape.TypeParametersList, SlotRoutes.Unspelled(new NewExpression(HandBuiltModel.Node(), type, [], null, [], [])));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACreationRoutesClosingsHoldingUnknownInItsEnclosingType(bool unknown)
    {
        var shape = HandBuiltSlots.Generic(new AbstractType("IShape<>", "Probe", new Scope(null), null, null), "N", slots.Int);
        var host = HandBuiltModel.Class("Host<>");
        host.TypeParametersList.Add(new TypeParameter("T", 0, host.Scope, host));
        var nested = new ClassType("Nested", "Probe", host.Scope, host, declarationNode: null);
        var enclosing = slots.Closed(host, slots.Closed(shape, unknown ? UnknownType.Instance : slots.Literal(4)));
        var type = new ConstructedType(nested, [], enclosing);

        Assert.Equal(unknown ? shape.TypeParametersList : [], SlotRoutes.Unspelled(new NewExpression(HandBuiltModel.Node(), type, [], null, [], [])));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AnAllocationRoutesClosingsHoldingUnknownInItsElementsEnclosingType(bool onStack, bool unknown)
    {
        var shape = HandBuiltSlots.Generic(new AbstractType("IShape<>", "Probe", new Scope(null), null, null), "N", slots.Int);
        var host = HandBuiltModel.Class("Host<>");
        host.TypeParametersList.Add(new TypeParameter("T", 0, host.Scope, host));
        var nested = new StructType("Nested", "Probe", host.Scope, host, declarationNode: null);
        var enclosing = slots.Closed(host, slots.Closed(shape, unknown ? UnknownType.Instance : slots.Literal(4)));
        var element = new TypeAlias("Elem", "Probe", null, null, null!) { AliasedType = new ConstructedType(nested, [], enclosing) };
        var span = HandBuiltModel.Struct("Span<,>");
        span.TypeParametersList.Add(new TypeParameter("T", 0, span.Scope, span));
        span.TypeParametersList.Add(new TypeParameter("Length", 1, span.Scope, span) { IsDependent = true, Domain = (MistType)slots.Int });
        var storage = slots.Closed(onStack ? span : slots.Array, element, slots.Literal(2));
        var size = slots.Refinements.Literal(2L);
        Expression allocation = onStack
            ? new StackallocExpression(HandBuiltModel.Node(), element, size, storage)
            : new ArrayCreationExpression(HandBuiltModel.Node(), element, size, storage);

        Assert.Equal(unknown ? shape.TypeParametersList : [], SlotRoutes.Unspelled(allocation));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACreationNamingATupleRoutesItsClosingOnlyWhenTheSlotHoldsUnknown(bool unknown)
    {
        var closing = slots.Closed(ring, unknown ? UnknownType.Instance : slots.Literal(4));
        var tuple = new NamedTupleType(new TupleType([closing, slots.Int]), ["tag", "id"]);
        var type = slots.Closed(list, tuple);

        Assert.Equal(unknown ? ring.TypeParametersList : [], SlotRoutes.Unspelled(new NewExpression(HandBuiltModel.Node(), type, [], null, [], [])));
    }

    [Fact]
    public void ACreationNamingAFunctionTypeRoutesClosingsInItsParameterAndResult()
    {
        var function = new FunctionType([slots.Closed(ring, UnknownType.Instance)], slots.Closed(buffer, UnknownType.Instance));
        var type = slots.Closed(list, function);

        Assert.Equal([ring.TypeParametersList[0], buffer.TypeParametersList[0]], SlotRoutes.Unspelled(new NewExpression(HandBuiltModel.Node(), type, [], null, [], [])));
    }

    [Fact]
    public void AClosingHoldingAnUnknownValueNestedInAnExpressionsTypeRoutesItsDeclarationAndOneStandingAloneDoesNot()
    {
        var cell = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Cell<>"), "N", slots.Int);
        var box = HandBuiltModel.Class("Box<>");
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        var unknownValue = slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int);
        var alone = slots.Closed(cell, unknownValue);

        Assert.Equal(cell.TypeParametersList, SlotRoutes.Nested(HandBuiltRefinements.Local(slots.Closed(slots.Array, alone, unknownValue), "cells")));
        Assert.Equal(cell.TypeParametersList, SlotRoutes.Nested(HandBuiltRefinements.Local(new FunctionType([alone], slots.Int), "read")));
        Assert.Equal(ring.TypeParametersList, SlotRoutes.Nested(HandBuiltRefinements.Local(slots.Closed(slots.Array, slots.Closed(ring, unknownValue), unknownValue), "rings")));
        Assert.Equal(ring.TypeParametersList, SlotRoutes.Nested(HandBuiltRefinements.Local(slots.Closed(box, slots.Closed(ring, unknownValue)), "boxed")));
        Assert.Empty(SlotRoutes.Nested(HandBuiltRefinements.Local(alone, "cell")));
        Assert.Empty(SlotRoutes.Nested(HandBuiltRefinements.Local(slots.Closed(ring, unknownValue), "ring")));
        Assert.Empty(SlotRoutes.Nested(HandBuiltRefinements.Local(slots.Closed(slots.Array, slots.Closed(cell, slots.Literal(3)), unknownValue), "known")));
        Assert.Empty(SlotRoutes.Nested(HandBuiltRefinements.Local(slots.Closed(box, slots.Closed(ring, UnknownType.Instance)), "written")));
    }

    [Fact]
    public void AClosingHoldingUnknownThatIsOnlyPassedOrStoredRoutesNothing()
    {
        Assert.Empty(Routed([(ring, [UnknownType.Instance]), (matrix, [UnknownType.Instance, slots.Literal(2)])]));
    }

    [Theory]
    [InlineData(true, "array", true)]
    [InlineData(false, "array", true)]
    [InlineData(true, "list", true)]
    [InlineData(false, "tuple", true)]
    [InlineData(true, "single", true)]
    [InlineData(true, "array", false)]
    public void AFieldRoutesANestedSlotForwardedFromAnUnknownReceiver(bool structure, string container, bool forwarded)
    {
        var item = HandBuiltSlots.Generic(structure ? HandBuiltModel.Struct("Item<>") : HandBuiltModel.Class("Item<>"), "K", slots.Int);
        var unknown = UnknownType.Instance;
        var receiver = HandBuiltRefinements.Local(slots.Closed(wrapper, unknown), "w");
        var closed = wrap(slots.Closed(item, unknown));
        var declared = wrap(slots.Closed(item, forwarded ? wrapper.TypeParametersList[0] : unknown));
        var field = new Field("Items", declared, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = wrapper };
        var read = new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, closed, member: new FieldResult(field, wrapper, []));

        Assert.Equal(forwarded && container != "single" ? item.TypeParametersList : [], SlotRoutes.Nested(read));

        IMistType wrap(IMistType element)
        {
            return container switch
            {
                "array" => slots.Closed(slots.Array, element, new UnknownValueType(slots.Int)),
                "list" => slots.Closed(list, element),
                "tuple" => new TupleType([element, slots.Int]),
                _ => element,
            };
        }
    }

    [Fact]
    public void ARoutedParameterRoutesEveryDependentParameterOfItsDeclaration()
    {
        var capture = slots.Capture(new LocalVariable("n", slots.Int));

        var routed = Routed([(matrix, [capture.Value, slots.Literal(2)])]);

        Assert.Equal(matrix.TypeParametersList, routed.OrderBy(parameter => parameter.Ordinal));
    }

    [Fact]
    public void ADeclarationNoRuleReachesKeepsItsCarrierAndArrayIsNeverRouted()
    {
        var capture = slots.Capture(new LocalVariable("n", slots.Int));

        var routed = Routed([(fixedBox, [slots.Literal(3)]), (slots.Array, [slots.Int, capture.Value]), (len, [slots.Literal(3)])]);

        Assert.Empty(routed);
    }

    [Fact]
    public void AnAbstractsMethodAndTheMethodAnsweringItTakeOneRoute()
    {
        var capture = slots.Capture(new LocalVariable("n", slots.Int));
        var (slot, slotParameter) = Measure("N");
        var (answer, answerParameter) = Measure("K");

        var fromSlot = SlotRoutes.Discover([(slot, [capture.Value])], [], [slot, answer], [(slot, answer)]);
        var fromAnswer = SlotRoutes.Discover([(answer, [capture.Value])], [], [slot, answer], [(slot, answer)]);
        var unlinked = SlotRoutes.Discover([(slot, [capture.Value])], [], [slot, answer]);

        Assert.Equal([answerParameter, slotParameter], fromSlot.OrderBy(parameter => parameter.Name));
        Assert.Equal([answerParameter, slotParameter], fromAnswer.OrderBy(parameter => parameter.Name));
        Assert.Equal([slotParameter], unlinked);
    }

    [Fact]
    public void ABlockSlotFilledThroughTheReceiverIsReadFromTheCallAndRoutedWhenCapturedOrInferredFromUnknown()
    {
        var capture = slots.Capture(new LocalVariable("n", slots.Int));
        var n = slots.Dependent("N");
        var block = new ExtensionBlock("self", "Probe", new Scope(null), new ExtensionBlockDeclarationNode()) { CarrierName = "WrapperExtensions", ResolvedReceiverType = slots.Closed(wrapper, n) };
        block.TypeParametersList.Add(n);
        var size = new Method("Size", slots.Int, [], default) { DeclaringBlock = block, Scope = new Scope(null) };
        block.MethodsList.Add(size);
        var closed = ExtensionSpecialization.Close(size, block, [capture.Value], slots.Refinements.Built.Interner);
        var receiver = HandBuiltRefinements.Local(slots.Closed(wrapper, capture.Value), "w");
        var call = new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Size", slots.Int, []), [], slots.Int, closed, []);
        var plain = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), len, [slots.Literal(3)]), [], slots.Int, len, []);

        var (found, arguments) = Assert.NotNull(SlotRoutes.ClosedThroughReceiver(call));
        var (open, carried) = Assert.NotNull(SlotRoutes.ReceiverSlot(block, n));

        Assert.Same(block, found);
        Assert.Same(capture.Value, Assert.Single(arguments));
        Assert.Null(SlotRoutes.ClosedThroughReceiver(plain));
        Assert.Same(wrapper, open.Definition);
        Assert.Same(wrapper.TypeParametersList[0], carried);
        Assert.Equal([n], SlotRoutes.Discover([(block, [capture.Value])], [], [block]));
        Assert.Empty(SlotRoutes.Discover([(block, [UnknownType.Instance])], [], [block]));
        Assert.Equal([n], SlotRoutes.Discover([(block, [UnknownType.Instance])], [], [block], inferredFromUnknown: [(block, 0)]));
        Assert.Empty(SlotRoutes.Discover([(block, [slots.Literal(3)])], [], [block]));
    }

    [Fact]
    public void AnExtensionPropertyReadClosesTheBlocksSlotThroughItsReceiverAsTheBlocksMethodsDo()
    {
        var capture = slots.Capture(new LocalVariable("n", slots.Int));
        var n = slots.Dependent("N");
        var block = new ExtensionBlock("self", "Probe", new Scope(null), new ExtensionBlockDeclarationNode()) { CarrierName = "WrapperExtensions", ResolvedReceiverType = slots.Closed(wrapper, n) };
        block.TypeParametersList.Add(n);
        var size = new Property("Size", slots.Int, default) { DeclaringBlock = block };
        block.PropertiesList.Add(size);
        var receiver = HandBuiltRefinements.Local(slots.Closed(wrapper, capture.Value), "w");
        var closed = new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), receiver, size, block.CarrierName, slots.Int)
        {
            Block = block,
            BlockClosing = TypeSubstitution.ForParameters(block.TypeParametersList, [capture.Value]),
        };
        var unclosed = new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), receiver, size, block.CarrierName, slots.Int) { Block = block };

        var (found, arguments) = Assert.NotNull(SlotRoutes.ClosedThroughReceiver(closed));

        Assert.Same(block, found);
        Assert.Same(capture.Value, Assert.Single(arguments));
        Assert.Null(SlotRoutes.ClosedThroughReceiver(unclosed));
    }

    [Fact]
    public void AMethodGroupClosesTheBlocksSlotAndASlotItsTargetLeavesUnknownIsInferred()
    {
        var capture = slots.Capture(new LocalVariable("n", slots.Int));
        var n = slots.Dependent("N");
        var block = new ExtensionBlock("self", "Probe", new Scope(null), new ExtensionBlockDeclarationNode()) { CarrierName = "WrapperExtensions", ResolvedReceiverType = slots.Closed(wrapper, n) };
        block.TypeParametersList.Add(n);
        var size = new Method("Size", slots.Int, [], default) { DeclaringBlock = block, Scope = new Scope(null) };
        block.MethodsList.Add(size);
        var closed = ExtensionSpecialization.Close(size, block, [capture.Value], slots.Refinements.Built.Interner);
        var receiver = HandBuiltRefinements.Local(slots.Closed(wrapper, capture.Value), "w");
        var bound = new FunctionReferenceExpression(HandBuiltModel.Node(), receiver, closed, new FunctionType([], slots.Int));
        var open = new FunctionReferenceExpression(HandBuiltModel.Node(), null, len, new FunctionType([slots.ArrayOf(UnknownType.Instance)], slots.Int)) { TypeArguments = [UnknownType.Instance] };
        var literal = new FunctionReferenceExpression(HandBuiltModel.Node(), null, len, new FunctionType([slots.ArrayOf(slots.Literal(3))], slots.Int)) { TypeArguments = [slots.Literal(3)] };

        var (found, arguments) = Assert.NotNull(SlotRoutes.ClosedThroughReceiver(bound));

        Assert.Same(block, found);
        Assert.Same(capture.Value, Assert.Single(arguments));
        Assert.Null(SlotRoutes.ClosedThroughReceiver(open));
        Assert.Equal([(len, 0)], SlotRoutes.InferredByGroup(open));
        Assert.Empty(SlotRoutes.InferredByGroup(literal));
        Assert.Equal([len.TypeParametersList[0]], SlotRoutes.Discover([(len, [UnknownType.Instance])], [], [len], inferredFromUnknown: SlotRoutes.InferredByGroup(open)));
        Assert.Empty(SlotRoutes.Discover([(len, [UnknownType.Instance])], [], [len]));
    }

    [Fact]
    public void AParameterOverAReadonlyStampableStructIsRoutedWithNoClosingAndTakesItsSiblingsWithIt()
    {
        var int32 = new StructType("Int32", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true, IsReadonly = true } };
        var point = new StructType("Point", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsReadonly = true } };
        point.FieldsList.Add(new Field("X", int32, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = true }) { DeclaringType = point });
        var mutable = new StructType("Mut", "Probe", new Scope(null), null, null);
        mutable.FieldsList.Add(new Field("X", int32, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = mutable });
        var marker = HandBuiltSlots.Generic(HandBuiltModel.Class("Marker<,>"), "P", point);
        marker.TypeParametersList.Add(new TypeParameter("N", 1, marker.Scope, marker) { IsDependent = true, Domain = (MistType)slots.Int });
        var refused = HandBuiltSlots.Generic(HandBuiltModel.Class("Holder<>"), "M", mutable);

        var routed = SlotRoutes.Discover([(marker, [UnknownType.Instance, slots.Literal(3)])], [], [marker, refused, ring]);

        Assert.Equal(2, routed.Count);
        Assert.Contains(marker.TypeParametersList[0], routed);
        Assert.Contains(marker.TypeParametersList[1], routed);
    }

    [Fact]
    public void AnAbstractThatClosesItsBaseWithUnknownRoutesThatSlotAndOneThatClosesItWithAValueDoesNot()
    {
        var sized = (AbstractType)HandBuiltSlots.Generic(new AbstractType("ISized<>", "Probe", new Scope(null), null, null), "N", slots.Int);
        var held = new AbstractType("IBox<>", "Probe", new Scope(null), null, null);
        held.TypeParametersList.Add(new TypeParameter("T", 0, held.Scope, held));

        static IEnumerable<TypeParameter> inherited(ConstructedType closing)
        {
            var derived = new AbstractType("ISub", "Probe", new Scope(null), null, null);
            derived.BaseAbstractTypes.Add(closing);
            return SlotRoutes.InheritedUnknown(derived);
        }

        Assert.Equal([sized.TypeParametersList[0]], inherited(slots.Closed(sized, UnknownType.Instance)));
        Assert.Equal([ring.TypeParametersList[0]], inherited(slots.Closed(held, slots.Closed(ring, UnknownType.Instance))));
        Assert.Empty(inherited(slots.Closed(sized, slots.Literal(5))));
        Assert.Empty(inherited(slots.Closed(held, UnknownType.Instance)));
    }

    private (Method Method, TypeParameter Parameter) Measure(string parameter)
    {
        var declared = new TypeParameter(parameter, 0, new Scope(null), null) { IsDependent = true, Domain = (MistType)slots.Int };
        var method = new Method("Measure", slots.Int, [], default) { Scope = new Scope(null) };
        method.TypeParametersList.Add(declared);
        declared.DeclaringMethod = method;
        return (method, declared);
    }

    private static MemberAccessExpression Read(ConstructedType receiverType, TypeParameter slot)
    {
        var receiver = HandBuiltRefinements.Local(receiverType, "b");
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, slot.Name, slot.Domain!, member: new TypeResult(slot));
    }
}