using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class ReadonlyStructAbsorptionTests
{
    private const string AsRef = "System.Runtime.CompilerServices.Unsafe.AsRef";

    private readonly HandBuiltModel model = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void AReadonlyStruct_AbsorbsGetOnlyInitAndComputedPropertiesAsDeclared_EvenThroughAWritableAncestor(bool throughWritable)
    {
        var root = Struct("Root", isReadonly: !throughWritable);
        var side = Property(root, "Side");
        var tall = Property(root, "Tall", new PropertyAccessor { IsAuto = true, IsInit = true });
        var area = new Property("Area", model.Type("Int32"), DeclarationFragments.Public)
        {
            DeclaringType = root,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block() },
        };
        root.PropertiesList.Add(area);
        var leaf = Struct("Leaf", isReadonly: true, throughWritable ? Struct("Middle", isReadonly: false, root) : root);

        Assert.Equal<Property>([side, tall, area], Flatten(leaf).Properties);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AWritableStructBelowAReadonlyOne_StillAbsorbsAGetOnlyPropertyWithAPrivateSetter()
    {
        var root = Struct("Root", isReadonly: true);
        _ = Property(root, "Side");
        var leaf = Struct("Leaf", isReadonly: false, Struct("Middle", isReadonly: true, root));

        var absorbed = Assert.Single(Flatten(leaf).Properties);

        Assert.Equal((true, false, Accessibility.Private), (absorbed.Setter!.IsAuto, absorbed.Setter.IsInit, absorbed.Setter.Accessibility));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, "Side")]
    [InlineData(true, "__Side_field")]
    public void TheAncestorFactory_ReadsAPropertyFromTheSlotTheAbsorbingStructDeclares(bool isReadonly, string carried)
    {
        var root = Struct("Root", isReadonly: true);
        _ = Property(root, "Side", new PropertyAccessor { Body = HandBuiltModel.Block(), IsInit = true });

        var member = Assert.Single(StructAncestorFactory.Members(Flatten(root), Struct("Leaf", isReadonly, root)));

        Assert.Equal(("__Side_field", carried), (member.Name, member.Carried));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAncestorsConstructorBody_WritesTheReadonlyStorageItWasAbsorbedIntoByReference(bool throughThis)
    {
        var root = Struct("Root", isReadonly: true);
        var id = Field(root, "Id");
        var side = Property(root, "Side");
        var writer = new CSharpWriter();

        using(var absorbed = Absorbing(Struct("Leaf", isReadonly: true, root)))
        {
            BodyEmitter.EmitExpression(Assign(Target(root, id, throughThis), 7L), writer, new DiagnosticBag());
            writer.AppendLine();
            BodyEmitter.EmitExpression(Assign(Target(root, side, throughThis), 9L), writer, new DiagnosticBag());
            writer.AppendLine();
            absorbed.EmitAccessors(writer);
        }

        Assert.Equal(
            [
                $"{AsRef}(in this.Id) = 7",
                $"ǀAbsorbedSide(ref {AsRef}(in this)) = 9",
                "[System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = \"<Side>k__BackingField\")]",
                "private static extern ref int ǀAbsorbedSide(ref Leaf target);",
            ],
            writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd()));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnAncestorsConstructorBody_WritesStorageAWritableStructAbsorbedDirectly()
    {
        var root = Struct("Root", isReadonly: false);
        var id = Field(root, "Id");
        var side = Property(root, "Side");
        var writer = new CSharpWriter();

        using(Absorbing(Struct("Leaf", isReadonly: false, root)))
        {
            BodyEmitter.EmitExpression(Assign(Target(root, id, throughThis: false), 7L), writer, new DiagnosticBag());
            writer.AppendLine();
            BodyEmitter.EmitExpression(Assign(Target(root, side, throughThis: false), 9L), writer, new DiagnosticBag());
        }

        Assert.Equal(["this.Id = 7", "Side = 9"], writer.ToString().Split('\n').Select(line => line.TrimEnd()));
    }

    private static AbsorbedStorage Absorbing(StructType leaf)
    {
        return AbsorbedStorage.Enter(leaf, Flatten(leaf));
    }

    private static FlattenedStruct Flatten(StructType type)
    {
        return new StructFlattener(new DiagnosticBag(PipelineStage.Backend)).Flatten(type);
    }

    private static AssignmentExpression Assign(Expression target, long value)
    {
        return new AssignmentExpression(HandBuiltModel.Node(), target, HandBuiltModel.Literal(target.Type, value), target.Type);
    }

    private static Expression Target(StructType owner, object member, bool throughThis)
    {
        var node = HandBuiltModel.Node();
        return (member, throughThis) switch
        {
            (Field field, false) => new FieldReferenceExpression(node, field),
            (Property property, false) => new PropertyReferenceExpression(node, property),
            (Field field, true) => new MemberAccessExpression(node, new ThisExpression(node, owner), field.Name, field.Type, member: new FieldResult(field, owner, [])),
            (Property property, true) => new MemberAccessExpression(node, new ThisExpression(node, owner), property.Name, property.Type, member: new PropertyResult(property, owner, [])),
            _ => throw new ArgumentOutOfRangeException(nameof(member)),
        };
    }

    private static StructType Struct(string name, bool isReadonly, StructType? baseType = null)
    {
        var type = HandBuiltModel.Struct(name);
        type.Modifiers = DeclarationFragments.Public with { IsReadonly = isReadonly };
        type.BaseType = baseType;
        return type;
    }

    private Field Field(StructType owner, string name)
    {
        var field = new Field(name, model.Type("Int32"), OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        return field;
    }

    private Property Property(StructType owner, string name, PropertyAccessor? setter = null)
    {
        var property = new Property(name, model.Type("Int32"), DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = setter,
        };
        owner.PropertiesList.Add(property);
        return property;
    }
}