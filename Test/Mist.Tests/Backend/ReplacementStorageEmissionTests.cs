using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ReplacementStorageEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void ABackingReferenceReleasesOnlyAnInstalledValue()
    {
        var emitted = EmitSetter(f.Box, f.Shared);

        Assert.Contains("MistExchange.Assign<Shared>(ref __Slot_field, value,", emitted);
        Assert.Contains("is not null", emitted);
        Assert.Contains(".Drop();", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABackingStructUsesThePropertyStateAndIncomingArgumentState(bool computedGetter)
    {
        var counted = f.RelevantStruct("Counted");
        f.AddSourceTypes(f.Box, counted);

        var emitted = EmitSetter(f.Box, counted, computedGetter);

        Assert.Contains("MistConstruction.State ǀconstructedProperty_Slot;", emitted);
        Assert.Contains("MistConstruction.Assign(MistConstruction.Locate(ref __Slot_field, ref ǀconstructedProperty_Slot)", emitted);
        Assert.Contains("HasArgument(0)", emitted);
        Assert.Contains(".ǀconstruction_Drop(", emitted);
    }

    [Fact]
    public void AStructOwnersFieldInitializerReleasesThroughTheOwnersFieldState()
    {
        var owner = f.RelevantStruct("Container");
        var counted = f.RelevantStruct("Counted");
        f.AddSourceTypes(owner, counted);
        var field = new Field("Slot", counted, OwnershipKind.Unrestricted, default) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        var node = HandBuiltModel.Node();
        var entry = new ObjectInitializerAssignment(node, field.Name, LifetimeFragments.Ref(f.Local("incoming", counted)), field.Type, member: new FieldResult(field, owner, []));
        var creation = new NewExpression(node, owner, [], null, [entry], null);
        var setter = new CSharpWriter();
        var construction = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        FieldEmitter.Emit(field, false, setter, diagnostics);
        BodyEmitter.EmitConstructionValue(creation, owner, construction, diagnostics);

        var key = ConstructionLowering.FieldKey(field);
        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains($"TryEnterSetter({key}, out var ǀsetter)", setter.ToString());
        Assert.Contains($"MistConstruction.Assign(MistConstruction.Locate(ref this.Slot, ref MistConstruction.State.Field(ref ǀreceiver, {key})), value,", setter.ToString());
        Assert.Contains(".ǀconstruction_Drop(", setter.ToString());
        Assert.Matches(@"Begin\(out var (\w+)\), new Probe\.Container\(\1\) \{", construction.ToString());
        Assert.Matches($@"Slotǀinit = \w+\.InitializeProperty\(.*incoming.*, {Regex.Escape(key)}\)", construction.ToString());
    }

    [Fact]
    public void AStructSetterDiscardsTheResultOfTheTrackedBackingReferenceStore()
    {
        var owner = f.RelevantStruct("Container");
        f.AddSourceTypes(owner);

        var emitted = EmitSetter(owner, f.Shared);

        Assert.Contains("_ = MistConstruction.Read(MistExchange.Assign<Shared>(ref __Slot_field,", emitted);
        Assert.Contains(".Drop();", emitted);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AReferenceInitializerUsesTheFieldsReplacingSetterWithoutWrappingTheInput(bool structOwner, bool optional)
    {
        ConcreteType owner = structOwner ? f.RelevantStruct("Container") : f.Box;
        IMistType type = optional ? f.Optional(f.Shared) : f.Shared;
        f.AddSourceTypes(owner);
        var field = new Field("Slot", type, OwnershipKind.Unrestricted, default) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        var node = HandBuiltModel.Node();
        var input = LifetimeFragments.Ref(f.Local("incoming", type));
        var entry = new ObjectInitializerAssignment(node, field.Name, input, field.Type, member: new FieldResult(field, owner, []));
        var creation = new NewExpression(node, owner, [], null, [entry], null);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        FieldEmitter.Emit(field, false, writer, diagnostics);
        var emitted = BodyEmitter.Render(creation, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("Slotǀinit = incoming", emitted);
        Assert.Contains("Slotǀinit", writer.ToString());
        Assert.Contains($"MistExchange.Assign<Shared{(optional ? "?" : "")}>(ref this.Slot, value,", writer.ToString());
        Assert.Contains(".Drop();", writer.ToString());
    }

    [Fact]
    public void AClassStoredInAStructFieldIsEligibleForTheNextReplacement()
    {
        var owner = f.RelevantStruct("Container");
        var field = new Field("Item", f.Shared, OwnershipKind.Unrestricted, default) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        f.AddSourceTypes(owner);
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), LifetimeFragments.Ref(field), f.New(5, f.Shared), f.Shared);
        var drop = owner.MethodsList.Single();
        drop.Body!.Statements = [LifetimeFragments.Run(assignment)];
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Replace(assignment, field, Holding.Owned);
        using var active = LifetimeLowering.Enter(plan);
        using var construction = ConstructionLowering.Enter();
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        MethodEmitter.Emit(drop, false, writer, diagnostics, owner);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("MistConstruction.Assign(MistConstruction.Locate(ref this.Item,", writer.ToString());
        Assert.Contains("MistConstruction.Read<Shared>(new Shared(5), true)", writer.ToString());
        Assert.Contains(".Drop();", writer.ToString());
    }

    [Fact]
    public void AStackOnlyOwnerPassesItsStateSeparatelyFromItsPayload()
    {
        var owner = f.RelevantStruct("Container");
        owner.Modifiers = owner.Modifiers with { IsRef = true };
        var counted = f.RelevantStruct("Counted");
        var field = new Field("Slot", counted, OwnershipKind.Unrestricted, default) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        f.AddSourceTypes(owner, counted);
        var local = f.Local("holder", owner);
        var node = HandBuiltModel.Node();
        var slot = new MemberAccessExpression(node, LifetimeFragments.Ref(local), field.Name, counted, member: new FieldResult(field, owner, []));
        var store = new AssignmentExpression(node, slot, LifetimeFragments.Fresh(counted), counted);
        using var construction = ConstructionLowering.Enter();

        var emitted = LifetimeFragments.Emitted(HandBuiltModel.Block(
            LifetimeFragments.Declare(local, LifetimeFragments.Fresh(owner)), LifetimeFragments.Run(store)));

        Assert.Matches(@"new Probe\.Container\((__e\d+)\);\s*var (\w+) = \1\.ReturnConstructed;", emitted);
        Assert.Contains("MistConstruction.Locate(ref holder.Slot, ref MistConstruction.State.Field(", emitted);
        Assert.DoesNotContain("Project<Probe.Container", emitted);
        Assert.Contains("MistConstruction.Assign(", EmitSetter(owner, counted, computedGetter: true));
    }

    [Fact]
    public void AnExplicitStackOwnerDefaultPopulatesTheDestinationState()
    {
        var (owner, _, _) = StackOwner();
        var local = f.Local("holder", owner);
        var value = new DefaultExpression(HandBuiltModel.Node(), owner);
        using var construction = ConstructionLowering.Enter();

        var emitted = LifetimeFragments.Emitted(HandBuiltModel.Block(LifetimeFragments.Declare(local, value)));

        Assert.Matches(@"holder = Probe\.Container\.__CreateDefault\((\w+)\);\s*var \w+ = \1\.ReturnConstructed;", emitted);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyATakeLeavesTheStackOwnerUnconstructedBeforeTheNextFieldWrite(bool take)
    {
        var (owner, counted, field) = StackOwner();
        var local = f.Local("holder", owner);
        var old = f.Local("old", owner);
        var node = HandBuiltModel.Node();
        var replace = new ReplaceExpression(node, LifetimeFragments.Ref(local), new DefaultExpression(node, owner), owner, isTake: take);
        var write = new AssignmentExpression(node, Slot(LifetimeFragments.Ref(local), field), LifetimeFragments.Fresh(counted), counted);
        using var construction = ConstructionLowering.Enter();

        var emitted = LifetimeFragments.Emitted(HandBuiltModel.Block(
            LifetimeFragments.Declare(local, LifetimeFragments.Fresh(owner)),
            LifetimeFragments.Declare(old, replace),
            LifetimeFragments.Run(write)));

        var fill = take ? @"MistConstruction\.ReadOwner\(\2, Probe\.Container\.__CreateDefault\(\), false\)" : @"Probe\.Container\.__CreateDefault\(\2\)";
        Assert.Matches(@"ReplaceOwner\(ref holder, ref (\w+), MistConstruction\.Begin\(out var (\w+)\), " + fill
            + @", (\w+)\);\s*var \w+ = \3\.ReturnConstructed;[\s\S]*Locate\(ref holder\.Slot, ref MistConstruction\.State\.Field\(ref \1, "
            + Regex.Escape(ConstructionLowering.FieldKey(field)), emitted);
    }

    [Fact]
    public void AWritableRefParameterStoresThroughTheCallersStackOwnerState()
    {
        var (owner, counted, field) = StackOwner();
        var parameter = new Parameter("holder", owner, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref));
        var slot = Slot(LifetimeFragments.Ref(new LocalVariable("holder", owner) { Parameter = parameter }), field);
        var change = new Method("Change", f.Void, [parameter], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
            Body = HandBuiltModel.Block(LifetimeFragments.Run(new AssignmentExpression(HandBuiltModel.Node(), slot, LifetimeFragments.Fresh(counted), counted))),
        };
        f.Sink.MethodsList.Add(change);
        var local = f.Local("held", owner);
        using var construction = ConstructionLowering.Enter();

        var callee = EmitMethod(change);
        var caller = LifetimeFragments.Emitted(HandBuiltModel.Block(
            LifetimeFragments.Declare(local, LifetimeFragments.Fresh(owner)), LifetimeFragments.Run(f.Call(change, LifetimeFragments.Ref(local)))));

        Assert.Matches($@"var (\w+) = ǀconstructionCall\.RefArgument\(0\);[\s\S]*State\.Field\(ref \1, {Regex.Escape(ConstructionLowering.FieldKey(field))}\)", callee);
        Assert.Matches(@"var (\w+) = \w+\.ReturnConstructed;[\s\S]*ReferenceArgument\(ref held, ref \1, \w+, 0\)", caller);
    }

    [Fact]
    public void AFactoryReturnsTheStateOfTheStackOwnerItConstructs()
    {
        var (owner, counted, field) = StackOwner();
        var make = new Method("Make", owner, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
            Body = HandBuiltModel.Block(LifetimeFragments.Return(LifetimeFragments.Fresh(owner))),
        };
        f.Sink.MethodsList.Add(make);
        var local = f.Local("made", owner);
        var store = new AssignmentExpression(HandBuiltModel.Node(), Slot(LifetimeFragments.Ref(local), field), LifetimeFragments.Fresh(counted), counted);
        using var construction = ConstructionLowering.Enter();

        var factory = EmitMethod(make);
        var caller = LifetimeFragments.Emitted(HandBuiltModel.Block(LifetimeFragments.Declare(local, f.Call(make)), LifetimeFragments.Run(store)));

        Assert.Matches(@"ReturnOwner\(MistConstruction\.Begin\(out var (\w+)\), new Probe\.Container\(\1\), ǀconstructionCall\)", factory);
        Assert.Matches(@"made = [\w.]*Make\((\w+)\);\s*var (\w+) = \1\.ReturnConstructed;[\s\S]*Locate\(ref made\.Slot, ref MistConstruction\.State\.Field\(ref \2,", caller);
    }

    [Fact]
    public void AStackOwnersAutoPropertyOfAnotherStackOwnerKeepsTheValueOutOfATuple()
    {
        var (inner, _, _) = StackOwner();
        var outer = f.RelevantStruct("Outer");
        outer.Modifiers = outer.Modifiers with { IsRef = true };
        f.AddSourceTypes(outer);
        var property = new Property("Held", inner, default)
        {
            DeclaringType = outer,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        outer.PropertiesList.Add(property);
        using var construction = ConstructionLowering.Enter();
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        PropertyEmitter.Emit(property, emitReadonly: false, readonlyGetter: false, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("MistConstruction.ReadOwner(ǀgetter.Call,", writer.ToString());
        Assert.Matches(@"MistConstruction\.AssignOwner\(ref .*?, ref .*?, ǀsetter\.Passed\(0\), value,", writer.ToString());
        Assert.DoesNotContain("(Probe.Container Value,", writer.ToString());
    }

    [Fact]
    public void ARefArgumentSharesTheAutoGettersBackingSlotState()
    {
        var owner = f.RelevantStruct("Container");
        var parameter = new Parameter("slot", f.Shared, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref));
        var put = new Method("Put", f.Void, [parameter], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
            Body = HandBuiltModel.Block(),
        };
        f.Sink.MethodsList.Add(put);
        f.AddSourceTypes(owner, f.Sink);
        using var construction = ConstructionLowering.Enter();

        var emitted = EmitSetter(owner, f.Shared, byRef: put);

        var key = ConstructionLowering.PropertyKey(owner.PropertiesList.Single());
        var cleanup = DropInsertion.StorageDrop(DropInsertion.DroppableStorage(owner).Single(), "state");
        Assert.Contains($"ReferenceArgument(ref __Slot_field, ref MistConstruction.State.Field(ref ǀaccessorReceiver, {key})", emitted);
        Assert.Equal($"if (state.Field({key})) {{ this.__Slot_field.Drop(); }}", cleanup);
        Assert.True(ConstructionLowering.TracksProjectedParameter(parameter));
    }

    [Fact]
    public void AReturnedStackOwnerIsCopiedWithIndependentState()
    {
        var (owner, _, _) = StackOwner();
        var local = f.Local("copy", owner);
        using var construction = ConstructionLowering.Enter();

        var emitted = LifetimeFragments.Emitted(HandBuiltModel.Block(LifetimeFragments.Declare(local, Returned(owner))));

        Assert.Matches(@"copy = MistConstruction\.ReadOwner\(\w+, .*?Begin\(out var (\w+)\), ref [\w.]*Select\(\1\).*?, \1\.ResultReference\)", emitted);
    }

    [Fact]
    public void AReturnedStackOwnersPropertyUsesTheSelectedReceiverStateOnce()
    {
        var (owner, counted, _) = StackOwner();
        var property = new Property("Item", counted, default)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        owner.PropertiesList.Add(property);
        var target = new MemberAccessExpression(HandBuiltModel.Node(), Returned(owner), property.Name, counted, member: new PropertyResult(property, owner, []));
        using var construction = ConstructionLowering.Enter();

        var emitted = Store(target);

        _ = Assert.Single(Regex.Matches(emitted, @"Select\("));
        Assert.Matches(@"Begin\(out var (\w+)\), ref [\w.]*Select\(\1\).*?StoreProperty\(.*?ref \1\.ResultReference,", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReturnedStackOwnerProjectsNestedStorageAndStateTogether(bool whole)
    {
        var (selected, child, field) = NestedSelection();
        using var construction = ConstructionLowering.Enter();

        var emitted = Store(whole ? selected : Slot(selected, field));

        _ = Assert.Single(Regex.Matches(emitted, @"Select\("));
        Assert.Contains(whole ? "AssignOwner(ref " : "Locate(ref ", emitted);
        Assert.Matches($@"Begin\(out var (\w+)\), ref [\w.]*Select\(\1\)\)\.Child.*?State\.Field\(ref \1\.ResultReference, {Regex.Escape(ConstructionLowering.FieldKey(child))}\)", emitted);
    }

    [Fact]
    public void ARefLocalSharesTheStateOfTheReturnedOwnersChild()
    {
        var (selected, child, _) = NestedSelection();
        var alias = new LocalVariable("alias", child.Type) { IsRef = true };
        using var construction = ConstructionLowering.Enter();

        var emitted = LifetimeFragments.Emitted(HandBuiltModel.Block(LifetimeFragments.Declare(alias, selected)));

        Assert.Matches($@"ReturnReference\((\w+), ref .*?\.Child, ref MistConstruction\.State\.Field\(ref \w+\.ResultReference, "
            + $@"{Regex.Escape(ConstructionLowering.FieldKey(child))}\)\);\s*ref MistConstruction\.State \w+ = ref \1\.ResultReference;", emitted);
    }

    private (Expression Selected, Field Child, Field Payload) NestedSelection()
    {
        var (inner, _, field) = StackOwner();
        var outer = f.RelevantStruct("Outer");
        outer.Modifiers = outer.Modifiers with { IsRef = true };
        var child = new Field("Child", inner, OwnershipKind.Unrestricted, default) { DeclaringType = outer };
        outer.FieldsList.Add(child);
        f.AddSourceTypes(outer);
        return (Slot(Returned(outer), child), child, field);
    }

    private InvocationExpression Returned(StructType owner)
    {
        var select = new Method("Select", owner, [], new MemberModifiers { IsStatic = true, IsRef = true })
        {
            DeclaringType = f.Sink,
            Body = HandBuiltModel.Block(),
        };
        f.Sink.MethodsList.Add(select);
        return f.Call(select);
    }

    private static string Store(Expression target)
    {
        var write = new AssignmentExpression(HandBuiltModel.Node(), target, LifetimeFragments.Fresh(target.Type), target.Type);
        return LifetimeFragments.Emitted(HandBuiltModel.Block(LifetimeFragments.Run(write)));
    }

    private (StructType Owner, StructType Counted, Field Field) StackOwner()
    {
        var owner = f.RelevantStruct("Container");
        owner.Modifiers = owner.Modifiers with { IsRef = true };
        var counted = f.RelevantStruct("Counted");
        var field = new Field("Slot", counted, OwnershipKind.Unrestricted, default) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        f.AddSourceTypes(owner, counted, f.Sink);
        return (owner, counted, field);
    }

    private static MemberAccessExpression Slot(Expression holder, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), holder, field.Name, field.Type, member: new FieldResult(field, field.DeclaringType!, []));
    }

    private static string EmitMethod(Method method)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        MethodEmitter.Emit(method, false, writer, diagnostics, method.DeclaringType!);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private string EmitSetter(ConcreteType owner, IMistType type, bool computedGetter = false, Method? byRef = null)
    {
        var node = HandBuiltModel.Node();
        var parameter = f.Local("value", type);
        var body = HandBuiltModel.Block();
        var property = new Property("Slot", type, default)
        {
            DeclaringType = owner,
            UsesBackingField = true,
            Getter = new PropertyAccessor { IsAuto = !computedGetter },
            Setter = new PropertyAccessor { ValueParameter = parameter, Body = body },
        };
        owner.PropertiesList.Add(property);
        var target = new BackingFieldReferenceExpression(node, property);
        property.Getter.ExpressionBody = computedGetter ? target : null;
        body.Statements = [LifetimeFragments.Run(byRef is null
            ? new AssignmentExpression(node, target, LifetimeFragments.Ref(parameter), type)
            : f.Call(byRef, target))];
        if(byRef is not null)
        {
            ConstructionLowering.DiscoverCalls(f.Model.Model);
        }

        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        PropertyEmitter.Emit(property, emitReadonly: false, readonlyGetter: false, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}