using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A struct absorbing a generic ancestor closed at a literal spells what it copies from that ancestor
/// with the literal's carrier, never with the ancestor's own carrier parameter, which the absorbing
/// struct does not declare.
/// </summary>
public sealed class InheritedSlotClosingTests
{
    private readonly HandBuiltModel built = new();

    [Fact]
    [Trait("Tier", "1")]
    public void AnAncestorsField_RecordsTheConstructedBasesItWasReachedThrough_AndAnOwnFieldRecordsNone()
    {
        var (root, n) = Generic("Root<>", "N");
        _ = AddField(root, "held", Cell(n));
        var middle = Struct("Middle<>");
        var m = Dependent(middle, "M");
        var rootOfM = new ConstructedType(root, [m]);
        middle.BaseType = rootOfM;
        _ = AddField(middle, "extra", built.Type("Int32"));
        var middleOfSeven = new ConstructedType(middle, [Seven()]);
        var leaf = Struct("Leaf");
        leaf.BaseType = middleOfSeven;
        _ = AddField(leaf, "own", built.Type("Int32"));

        var flattened = new StructFlattener(new DiagnosticBag(PipelineStage.Backend)).Flatten(leaf);

        Assert.Collection(
            flattened.Fields,
            held => Assert.Equal([middleOfSeven, rootOfM], held.Path),
            extra => Assert.Equal([middleOfSeven], extra.Path),
            own => Assert.Empty(own.Path));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, "<TN>")]
    [InlineData(true, "<Const_7>")]
    public void ASlotTypeArgumentOfACall_IsSpelledAsTheCarrierOfTheLiteralItIsSubstitutedBy(bool substituted, string expected)
    {
        var (_, n) = Generic("SBase<>", "N");
        var take = new Method("Take", built.Type("Int32"), [], new MemberModifiers { IsStatic = true });
        var m = new TypeParameter("M", 0, new Scope(null), null) { IsDependent = true, Domain = built.Type("Int32"), DeclaringMethod = take };
        take.TypeParametersList.Add(m);

        using(substituted ? TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([n], [Seven()])) : null)
        {
            Assert.Equal(expected, BodyEmitter.EmitTypeArguments([n], [m]));
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnAncestorsFieldInitializer_IsSpelledWithTheClosingTheAbsorbingStructWrites()
    {
        var (root, n) = Generic("Root<>", "N");
        var held = AddField(root, "held", Cell(n));
        held.Initializer = new NewExpression(HandBuiltModel.Node(), Cell(n), [], null, [], null);
        var leaf = Struct("Leaf");
        leaf.BaseType = new ConstructedType(root, [Seven()]);
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        var writer = new CSharpWriter();

        FieldEmitter.Emit(Assert.Single(new StructFlattener(diagnostics).Flatten(leaf).Fields), leaf, inReadonlyType: false, writer, diagnostics);

        var line = writer.ToString().Trim();
        Assert.Contains("Cell<Const_7> held = new ", line, StringComparison.Ordinal);
        Assert.EndsWith("Cell<Const_7>();", line, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void NestedProperties_NamesAnInheritedAutoPropertyAtTheClosingTheDerivedStructWrites_AndNeitherAComputedNorAFixedOne()
    {
        var (root, n) = Generic("Root<>", "N");
        _ = AddProperty(root, "Held", Cell(n), new PropertyAccessor { IsAuto = true });
        _ = AddProperty(root, "Fixed", Cell(Seven()), new PropertyAccessor { IsAuto = true });
        _ = AddProperty(root, "Made", Cell(n), new PropertyAccessor { Body = HandBuiltModel.Block() });
        var (leaf, m) = Generic("Leaf<>", "M");
        leaf.BaseType = new ConstructedType(root, [m]);
        using var routes = SlotRoutes.Enter([Assert.Single(cellType!.Value.Struct.TypeParametersList), n, m]);

        var (property, type, carriers) = Assert.Single(SlotAnchors.NestedProperties(leaf, new DiagnosticBag(PipelineStage.Backend)));

        Assert.Equal("Held", property.Name);
        Assert.Same(m, Assert.Single(Assert.IsType<ConstructedType>(type).TypeArguments));
        Assert.Equal([SlotAnchors.TargetParameter(m)], carriers);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnAbsorbedPropertyWhoseInitializerReadsAValueRoutedSlot_IsDeclaredWithoutIt_AndOneOverALiteralKeepsIt()
    {
        var (root, n) = Generic("Root<>", "N");
        AddProperty(root, "Held", Cell(n), new PropertyAccessor { IsAuto = true }).Initializer =
            new NewExpression(HandBuiltModel.Node(), Cell(n), [], null, [], null);
        var (leaf, m) = Generic("Leaf<>", "M");
        leaf.BaseType = new ConstructedType(root, [m]);
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        var absorbed = Assert.Single(new StructFlattener(diagnostics).Flatten(leaf).Properties);

        var literal = emit();
        using var routes = SlotRoutes.Enter([Assert.Single(cellType!.Value.Struct.TypeParametersList), n, m]);
        var routed = emit();

        Assert.Contains("Held { get; private set; } = new ", literal, StringComparison.Ordinal);
        Assert.EndsWith("Held { get; private set; }", routed, StringComparison.Ordinal);

        string emit()
        {
            var writer = new CSharpWriter();
            PropertyEmitter.Emit(absorbed, emitReadonly: false, readonlyGetter: false, writer, diagnostics, self: leaf);
            return writer.ToString().Trim();
        }
    }

    private LiftedType Seven()
    {
        return new LiftedType(built.Type("Int32"), 7L);
    }

    private ConstructedType Cell(IMistType argument)
    {
        var (cell, _) = cellType ??= Generic("Cell<>", "N");
        return new ConstructedType(cell, [argument]);
    }

    private (StructType Struct, TypeParameter Parameter)? cellType;

    private (StructType Struct, TypeParameter Parameter) Generic(string name, string parameter)
    {
        var type = Struct(name);
        return (type, Dependent(type, parameter));
    }

    private TypeParameter Dependent(StructType owner, string name)
    {
        var parameter = new TypeParameter(name, owner.TypeParametersList.Count, owner.Scope, owner) { IsDependent = true, Domain = built.Type("Int32") };
        owner.TypeParametersList.Add(parameter);
        TypeParameterDomainResolver.ProjectValues(owner);
        return parameter;
    }

    private static StructType Struct(string name)
    {
        return new StructType(name, "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Public } };
    }

    private static Property AddProperty(StructType owner, string name, IMistType type, PropertyAccessor getter)
    {
        var property = new Property(name, type, new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = owner, Getter = getter };
        owner.PropertiesList.Add(property);
        return property;
    }

    private static Field AddField(StructType owner, string name, IMistType type)
    {
        var field = new Field(name, type, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = owner,
        };
        owner.FieldsList.Add(field);
        return field;
    }
}