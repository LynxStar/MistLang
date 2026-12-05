using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class RestrictedValueTypesTests
{
    private readonly OwnedTypeArgumentShapes shapes = new();

    [Theory]
    [InlineData("engine", true)]
    [InlineData("token", true)]
    [InlineData("affine", true)]
    [InlineData("relevant-class", false)]
    [InlineData("mist-argument", true)]
    [InlineData("mist-struct-argument", true)]
    [InlineData("standard-argument", true)]
    [InlineData("clr-argument", true)]
    [InlineData("enclosing-argument", true)]
    [InlineData("array-element", true)]
    [InlineData("tuple", true)]
    [InlineData("named-tuple", true)]
    [InlineData("union", true)]
    [InlineData("optional", true)]
    [InlineData("newtype", true)]
    [InlineData("alias", true)]
    [InlineData("function-parameter", true)]
    [InlineData("function-result", true)]
    [InlineData("class-field", true)]
    [InlineData("struct-field", true)]
    [InlineData("auto-property", true)]
    [InlineData("explicit-backing-field", true)]
    [InlineData("anonymous-field", true)]
    [InlineData("owned-parameter", true)]
    [InlineData("linear-parameter", true)]
    [InlineData("relevant-parameter", false)]
    [InlineData("owned-type-bound", true)]
    [InlineData("copyable-owned-type-bound", true)]
    [InlineData("transitive-owned-type-bound", true)]
    [InlineData("relevant-type-bound", false)]
    [InlineData("nested-field", true)]
    [InlineData("nested-argument", true)]
    [InlineData("int", false)]
    [InlineData("string", false)]
    [InlineData("ordinary-class", false)]
    [InlineData("list", false)]
    [InlineData("ordinary-dictionary", false)]
    [InlineData("unconstrained-parameter", false)]
    [InlineData("ordinary-type-bound", false)]
    [InlineData("copyable-owned-class", false)]
    [InlineData("static-field", false)]
    [InlineData("computed-property", false)]
    [InlineData("task", false)]
    [InlineData("task-list-field", false)]
    [InlineData("task-function", false)]
    public void FollowsTheTypesThatCanRestrictAnAssignmentResult(string shape, bool expected)
    {
        var restricted = shapes.Token;
        var task = new ConstructedType(new ClassType("Task<>", "Standard", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public with { Discipline = SubstructuralDiscipline.Relevant } }, [shapes.Int32]);
        var copyableOwned = Class("Stamp", new MemberModifiers { IsOwned = true, IsReadonly = true });
        var type = shape switch
        {
            "mist-argument" => new ConstructedType(Class("Marker<>", default), [restricted]),
            "mist-struct-argument" => new ConstructedType(Struct("Marker<>"), [restricted]),
            "standard-argument" => new ConstructedType(new ClassType("Marker<>", "Standard", new Scope(null), null, null), [restricted]),
            "clr-argument" => Dictionary(shapes.Text, restricted),
            "enclosing-argument" => Nested(restricted),
            "array-element" => shapes.ArrayOf(restricted),
            "tuple" => Tuple(shapes.Int32, restricted),
            "named-tuple" => new NamedTupleType(Tuple(shapes.Int32, restricted), ["number", "ticket"]),
            "union" => new UnionType([shapes.Text, restricted]),
            "optional" => new UnionType([shapes.Void, restricted]),
            "newtype" => new Newtype("Wrapped", "Probe", new Scope(null), null, DeclarationFragments.At<NewtypeDeclarationNode>()) { SourceType = restricted },
            "alias" => new DeclarationFragments().Alias("Wrapped", restricted),
            "function-parameter" => new FunctionType([restricted], shapes.Int32),
            "function-result" => new FunctionType([shapes.Int32], restricted),
            "class-field" => WithField(Class("Holder", default), restricted),
            "struct-field" => WithField(Struct("Holder"), restricted),
            "auto-property" => WithProperty(restricted, automatic: true),
            "explicit-backing-field" => WithProperty(new FunctionType([], restricted), automatic: false, usesBackingField: true),
            "anonymous-field" => new AnonymousType(["Ticket"], [restricted]),
            "owned-type-bound" => BoundedBy(shapes.Engine),
            "copyable-owned-type-bound" => BoundedBy(copyableOwned),
            "transitive-owned-type-bound" => BoundedBy(BoundedBy(copyableOwned)),
            "relevant-type-bound" => BoundedBy(shapes.Of("relevant-class")),
            "ordinary-type-bound" => BoundedBy(shapes.Counter),
            "copyable-owned-class" => copyableOwned,
            "nested-field" => WithField(Class("Holder", default), new FunctionType([], shapes.ArrayOf(new UnionType([shapes.Void, restricted])))),
            "nested-argument" => Dictionary(shapes.Text, new NamedTupleType(Tuple(shapes.Int32, new AnonymousType(["Ticket"], [restricted])), ["n", "data"])),
            "ordinary-dictionary" => Dictionary(shapes.Text, shapes.Int32),
            "static-field" => WithField(Class("Holder", default), restricted, isStatic: true),
            "computed-property" => WithProperty(restricted, automatic: false),
            "task" => task,
            "task-function" => new FunctionType([], task),
            "task-list-field" => WithField(Class("Batch", default), shapes.ListOf(task)),
            _ => shapes.Of(shape),
        };

        Assert.Equal(expected, RestrictedValueTypes.Contains(type, shapes.Clones));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ARecursiveGenericFieldTerminatesAndOtherFieldsAreStillExamined(bool grows, bool hasRestrictedField)
    {
        var packet = Class("Packet<>", default);
        var data = DeclarationFragments.Parameter(packet, packet.Scope, "T");
        var nested = new ConstructedType(packet, [grows ? shapes.ArrayOf(data) : data]);
        _ = WithField(packet, nested, name: "Next");
        _ = WithField(packet, hasRestrictedField ? shapes.Token : data);
        var closed = new ConstructedType(packet, [shapes.ArrayOf(shapes.Int32)]);

        Assert.Equal(hasRestrictedField, RestrictedValueTypes.Contains(closed, shapes.Clones));
    }

    private static StructType Struct(string name)
    {
        return new StructType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>());
    }

    private static ConstructedType Dictionary(IMistType key, IMistType value)
    {
        var type = new ClassType("Dictionary<,>", "System.Collections.Generic", new Scope(null), null, null)
        {
            ClrMetadataName = "System.Collections.Generic.Dictionary`2",
        };
        return new ConstructedType(type, [key, value]);
    }

    private static ConstructedType Nested(IMistType argument)
    {
        var outer = Class("Outer<>", default);
        var inner = new DeclarationFragments().Class("Inner", parent: outer);
        return new ConstructedType(inner, [], new ConstructedType(outer, [argument]));
    }

    private static ConcreteType WithField(ConcreteType owner, IMistType type, bool isStatic = false, string name = "Stored")
    {
        owner.FieldsList.Add(new Field(name, type, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = isStatic }) { DeclaringType = owner });
        return owner;
    }

    private static ConcreteType WithProperty(IMistType type, bool automatic, bool usesBackingField = false)
    {
        var owner = Class("Holder", default);
        owner.PropertiesList.Add(new Property("Stored", type, default)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = automatic },
            Setter = usesBackingField ? new PropertyAccessor() : null,
            UsesBackingField = usesBackingField,
        });
        return owner;
    }

    private IMistType BoundedBy(IMistType type)
    {
        var parameter = (TypeParameter)shapes.Of("unconstrained-parameter");
        parameter.ConstraintsList.Add(new TypeConstraint(type));
        return parameter;
    }
}