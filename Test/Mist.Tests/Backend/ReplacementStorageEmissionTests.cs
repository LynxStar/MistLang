using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ReplacementStorageEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void ABackingReferenceReleasesOnlyAnInstalledValue()
    {
        var emitted = EmitSetter(f.Shared);

        Assert.Contains("MistExchange.Assign<Shared>(ref __Slot_field, value,", emitted);
        Assert.Contains("is not null", emitted);
        Assert.Contains(".Drop();", emitted);
    }

    [Fact]
    public void ABackingStructUsesThePropertyStateAndIncomingArgumentState()
    {
        var counted = HandBuiltModel.Struct("Counted");
        counted.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        counted.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = counted });
        f.AddSourceTypes(f.Box, counted);

        var emitted = EmitSetter(counted);

        Assert.Contains("MistConstruction.Assign(MistConstruction.Locate(ref __Slot_field, ref ǀconstructedProperty_Slot)", emitted);
        Assert.Contains("HasArgument(0)", emitted);
        Assert.Contains(".Drop();", emitted);
    }

    [Fact]
    public void AReferenceInitializerUsesTheFieldsReplacingSetterWithoutWrappingTheInput()
    {
        f.AddSourceTypes(f.Box);
        var field = new Field("Slot", f.Shared, OwnershipKind.Unrestricted, default) { DeclaringType = f.Box };
        f.Box.FieldsList.Add(field);
        var node = HandBuiltModel.Node();
        var input = LifetimeFragments.Ref(f.Local("incoming", f.Shared));
        var entry = new ObjectInitializerAssignment(node, field.Name, input, field.Type, member: new FieldResult(field, f.Box, []));
        var creation = new NewExpression(node, f.Box, [], null, [entry], null);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        FieldEmitter.Emit(field, false, writer, diagnostics);
        var emitted = BodyEmitter.Render(creation, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("ǀSlotǀinit = incoming", emitted);
        Assert.Contains("ǀSlotǀinit", writer.ToString());
        Assert.Contains("MistExchange.Assign<Shared>(ref this.Slot, value,", writer.ToString());
        Assert.Contains(".Drop();", writer.ToString());
    }

    private string EmitSetter(IMistType type)
    {
        var node = HandBuiltModel.Node();
        var parameter = f.Local("value", type);
        var body = HandBuiltModel.Block();
        var property = new Property("Slot", type, default)
        {
            DeclaringType = f.Box,
            UsesBackingField = true,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { ValueParameter = parameter, Body = body },
        };
        f.Box.PropertiesList.Add(property);
        var target = new BackingFieldReferenceExpression(node, property);
        body.Statements = [LifetimeFragments.Run(new AssignmentExpression(node, target, LifetimeFragments.Ref(parameter), type))];
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        PropertyEmitter.Emit(property, emitReadonly: false, readonlyGetter: false, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}