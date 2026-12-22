using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Generated;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "1")]
public sealed class SlotCallStatementDecisionTests
{
    private readonly HandBuiltSlots slots = new();

    [Theory]
    [InlineData(false, false, "Value")]
    [InlineData(true, false, "Location")]
    [InlineData(true, true, "ReadonlyLocation")]
    public void AReferenceResultBindsAccordingToHowItIsRead(bool readsLocation, bool readOnly, string kind)
    {
        var node = HandBuiltModel.Node();
        var method = new Method("Locate", slots.Int, [], new MemberModifiers { IsStatic = true, IsRef = true });
        var operand = new InvocationExpression(node, new MethodReferenceExpression(node, method), [], slots.Int, method, []);

        Assert.Equal(kind, BodyEmitter.StatementSlotBinding(operand, readsLocation, readOnly).ToString());
    }

    [Theory]
    [InlineData(true, "None")]
    [InlineData(false, "Value")]
    public void ALocalKeepsItsStorageWhenReadByLocation(bool readsLocation, string kind)
    {
        var operand = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("local", slots.Int));

        Assert.Equal(kind, BodyEmitter.StatementSlotBinding(operand, readsLocation, readOnly: false).ToString());
    }

    [Theory]
    [InlineData(true, "None")]
    [InlineData(false, "Value")]
    public void AStructThisArgumentIsCopiedWhenReadByValue(bool readsLocation, string kind)
    {
        var operand = new ThisExpression(HandBuiltModel.Node(), HandBuiltModel.Struct("Counter"));

        Assert.Equal(kind, BodyEmitter.StatementSlotBinding(operand, readsLocation, readOnly: false).ToString());
    }

    [Theory]
    [InlineData(false, false, false, "None")]
    [InlineData(false, false, true, "None")]
    [InlineData(true, false, false, "Value")]
    [InlineData(true, false, true, "Value")]
    [InlineData(true, true, false, "None")]
    public void AStructReceiverBindsAccordingToTheCalleesPassingConvention(
        bool extension, bool borrowed, bool useThis, string kind)
    {
        var node = HandBuiltModel.Node();
        var scope = new Scope(null);
        var type = HandBuiltModel.OwnedStruct("Counter");
        var local = new LocalVariable("counter", type);
        Expression receiver = useThis ? new ThisExpression(node, type) : new LocalReferenceExpression(node, local);
        var unit = slots.Refinements.Built.Type("Void");
        var block = extension ? new ExtensionBlock("self", "", scope, new ExtensionBlockDeclarationNode())
        {
            ResolvedReceiverType = type,
            Receiver = new LocalVariable("self", type) { IsReceiver = true },
        } : null;
        var method = new Method("Read", unit, [], default) { DeclaringType = type, DeclaringBlock = block };
        var access = new MemberAccessExpression(node, receiver, method.Name, unit);
        var call = new InvocationExpression(node, access, [], unit, method, []);
        var signature = MemberSignature.Nothing with { Level = borrowed ? ThisTier.Borrowed : ThisTier.Frozen };
        using var signatures = StructReceivers.Enter(new Signatures(new Dictionary<object, MemberSignature> { [method] = signature },
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>()));

        Assert.Equal(kind, BodyEmitter.StatementReceiverBinding(call, receiver).ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACallWithAWrittenSlotBindsItsValueReceiverBeforeAHoistedArgument(bool routed)
    {
        var node = HandBuiltModel.Node();
        var scope = new Scope(null);
        var type = HandBuiltModel.Class("Counter");
        var unit = slots.Refinements.Built.Type("Void");
        var slot = new TypeParameter("N", 0, scope, null) { IsDependent = true, Domain = (MistType)slots.Int };
        var length = slots.Literal(20);
        var array = slots.ArrayOf(length);
        var receiver = new LocalReferenceExpression(node, new LocalVariable("counter", type));
        var items = new LocalReferenceExpression(node, new LocalVariable("items", array));
        var note = new Method("Note", unit, [], new MemberModifiers { IsStatic = true });
        var argument = new InvocationExpression(node, new MethodReferenceExpression(node, note), [], unit, note, []);
        var method = new Method("Read", unit, [new Parameter("items", slots.ArrayOf(slot)), new Parameter("unit", unit)], default)
        {
            DeclaringType = type,
            Scope = scope,
        };
        method.TypeParametersList.Add(slot);
        var access = new MemberAccessExpression(node, receiver, method.Name, unit, [length]);
        var call = new InvocationExpression(node, access, [items, argument], unit, method, [array, unit]);

        using var routes = routed ? SlotRoutes.Enter([slot]) : null;
        using var plan = UnitHoisting.Plan(call, discarded: true);

        Assert.Equal(new Expression[] { receiver, items, argument }, plan.Steps.Select(step => step.Expression));
        Assert.Equal(UnitHoisting.StepKind.Spill, plan.Steps[0].Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASpanElementReceiverKeepsItsReferenceKindWhenALaterArgumentIsHoisted(bool readOnly)
    {
        var node = HandBuiltModel.Node();
        var scope = new Scope(null);
        var counter = HandBuiltModel.Struct("Counter");
        var spanKind = readOnly ? WellKnownTypes.ReadOnlySpan : WellKnownTypes.Span;
        var span = new StructType(spanKind.Name, spanKind.Namespace, scope, null, null);
        span.TypeParametersList.Add(new TypeParameter("T", 0, scope, span));
        var counters = new LocalReferenceExpression(node, new LocalVariable("counters", slots.Closed(span, counter)));
        var receiver = new IndexExpression(node, counters, slots.Refinements.Literal(0), counter);
        var unit = slots.Refinements.Built.Type("Void");
        var slot = new TypeParameter("N", 0, scope, null) { IsDependent = true, Domain = (MistType)slots.Int };
        var length = slots.Capture(new LocalVariable("n", slots.Int)).Value;
        var array = slots.ArrayOf(length);
        var make = new Method("Make", array, [], new MemberModifiers { IsStatic = true });
        var note = new Method("Note", unit, [], new MemberModifiers { IsStatic = true });
        var items = new InvocationExpression(node, new MethodReferenceExpression(node, make), [], array, make, []);
        var argument = new InvocationExpression(node, new MethodReferenceExpression(node, note), [], unit, note, []);
        var method = new Method("Read", unit, [new Parameter("items", slots.ArrayOf(slot)), new Parameter("unit", unit)],
            new MemberModifiers { IsReadonly = true })
        {
            DeclaringType = counter,
            Scope = scope,
        };
        method.TypeParametersList.Add(slot);
        var access = new MemberAccessExpression(node, receiver, method.Name, unit, [length]);
        var call = new InvocationExpression(node, access, [items, argument], unit, method, [array, unit]);

        using var routes = SlotRoutes.Enter([slot]);
        using var plan = UnitHoisting.Plan(call, discarded: true);

        Assert.Equal(new Expression[] { receiver, items, argument, call }, plan.Steps.Select(step => step.Expression));
        var receiverStep = plan.Steps[0];
        Assert.Equal(UnitHoisting.StepKind.SpillLocation, receiverStep.Kind);
        Assert.Equal(readOnly, receiverStep.ReadOnly);
    }

    [Theory]
    [InlineData(ByRefDirection.Ref, false, false)]
    [InlineData(ByRefDirection.Ref, true, false)]
    [InlineData(ByRefDirection.In, false, false)]
    [InlineData(ByRefDirection.Out, true, false)]
    [InlineData(ByRefDirection.Ref, false, true)]
    public void ALocationAndSlotCarrierAreBoundInSourceOrderBeforeALaterUnitCall(ByRefDirection direction, bool carrierFirst, bool qualified)
    {
        var node = HandBuiltModel.Node();
        var scope = new Scope(null);
        var modifiers = new MemberModifiers { IsStatic = true };
        var nothing = slots.Refinements.Built.Type("Void");
        var slot = new TypeParameter("N", 0, scope, null) { IsDependent = true, Domain = (MistType)slots.Int };
        var length = slots.Capture(new LocalVariable("n", slots.Int)).Value;
        var array = slots.ArrayOf(length);
        var make = new Method("Make", array, [], modifiers);
        var location = new Method("Locate", slots.Int, [], new MemberModifiers { IsStatic = true, IsRef = true });
        var note = new Method("Note", nothing, [], modifiers);

        var carrier = new InvocationExpression(node, new MethodReferenceExpression(node, make), [], array, make, []);
        var reference = new InvocationExpression(node, new MethodReferenceExpression(node, location), [], slots.Int, location, []);
        var unit = new InvocationExpression(node, new MethodReferenceExpression(node, note), [], nothing, note, []);
        var referenceModifier = new ParameterModifier(direction == ByRefDirection.In, true, OwnershipKind.Unrestricted, direction);
        var destination = new Parameter("destination", slots.Int, referenceModifier);
        var items = new Parameter("items", slots.ArrayOf(slot));
        List<Parameter> parameters = [carrierFirst ? items : destination, carrierFirst ? destination : items, new Parameter("unit", nothing)];
        var use = new Method("Use", nothing, parameters, modifiers) { Scope = scope };
        use.TypeParametersList.Add(slot);
        Expression callee = qualified
            ? new MemberAccessExpression(node, new TypeReferenceExpression(node, HandBuiltModel.Class("Probe")), use.Name, nothing, [length])
            : new MethodReferenceExpression(node, use, [length]);
        var call = new InvocationExpression(node, callee,
            [carrierFirst ? carrier : reference, carrierFirst ? reference : carrier, unit], nothing, use,
            [carrierFirst ? array : slots.Int, carrierFirst ? slots.Int : array, nothing]);

        using var routes = SlotRoutes.Enter([slot]);
        using var plan = UnitHoisting.Plan(call, discarded: true);

        Assert.Equal(call.Arguments.Append(call), plan.Steps.Select(step => step.Expression));
        Assert.Equal(UnitHoisting.StepKind.SpillLocation, plan.Steps[carrierFirst ? 1 : 0].Kind);
        Assert.Equal(direction == ByRefDirection.In, plan.Steps[carrierFirst ? 1 : 0].ReadOnly);
    }

    [Theory]
    [InlineData(true, true, true, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(false, true, true, false)]
    public void OnlyVoidCallsThatBindAnOperandNeedStatements(bool returnsVoid, bool inline, bool captured, bool needsStatements)
    {
        var node = HandBuiltModel.Node();
        var scope = new Scope(null);
        var slot = new TypeParameter("N", 0, scope, null) { IsDependent = true, Domain = (MistType)slots.Int };
        IMistType length = captured ? slots.Capture(new LocalVariable("n", slots.Int)).Value : slots.Literal(20);
        var array = slots.ArrayOf(length);
        var result = returnsVoid ? slots.Refinements.Built.Type("Void") : slots.Int;
        var use = new Method("Use", result, [new Parameter("a", slots.ArrayOf(slot))], new MemberModifiers { IsStatic = true }) { Scope = scope };
        use.TypeParametersList.Add(slot);
        var make = new Method("Make", array, [], new MemberModifiers { IsStatic = true });
        var argument = inline
            ? (Expression)new InvocationExpression(node, new MethodReferenceExpression(node, make), [], array, make, [])
            : new LocalReferenceExpression(node, new LocalVariable("a", array));
        var call = new InvocationExpression(node, new MethodReferenceExpression(node, use, [length]), [argument], result, use, [array]);

        using var routes = SlotRoutes.Enter([slot]);

        int? expected = needsStatements ? 0 : null;
        Assert.Equal(expected, BodyEmitter.SlotBindingPrefix(call));
    }
}