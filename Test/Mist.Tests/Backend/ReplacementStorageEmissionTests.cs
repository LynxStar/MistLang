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
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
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