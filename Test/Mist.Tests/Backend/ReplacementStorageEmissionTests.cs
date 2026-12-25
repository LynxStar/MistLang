using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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

    private string EmitSetter(ConcreteType owner, IMistType type, bool computedGetter = false)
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
        body.Statements = [LifetimeFragments.Run(new AssignmentExpression(node, target, LifetimeFragments.Ref(parameter), type))];
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        PropertyEmitter.Emit(property, emitReadonly: false, readonlyGetter: false, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}