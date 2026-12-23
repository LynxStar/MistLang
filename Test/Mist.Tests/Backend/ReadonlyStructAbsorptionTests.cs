using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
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
    [InlineData(false, true, "__Side_field")]
    [InlineData(true, true, "__Side_field")]
    [InlineData(false, false, "Side")]
    public void TheAncestorFactory_ReadsAPropertyFromTheSlotTheAbsorbingStructDeclares(bool isReadonly, bool bodied, string slot)
    {
        var root = Struct("Root", isReadonly: true);
        _ = Property(root, "Side", bodied ? new PropertyAccessor { Body = HandBuiltModel.Block(), IsInit = true } : null);

        var member = Assert.Single(StructAncestorFactory.Members(Flatten(root), Struct("Leaf", isReadonly, root)));

        Assert.Equal((slot, slot), (member.Name, member.Carried));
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

    [Fact]
    [Trait("Tier", "2")]
    public void AnAncestorsConstructorBody_WritesAReadonlyPropertysOwnSetterByReference()
    {
        var root = Struct("Root", isReadonly: false);
        var side = Property(root, "Side", new PropertyAccessor { IsAuto = true }, isReadonly: true);
        var leaf = Struct("Leaf", isReadonly: true, root);
        var writer = new CSharpWriter();

        using var setters = ReadonlySetters.Enter([root, leaf], model.Interner);
        using(Absorbing(leaf))
        {
            BodyEmitter.EmitExpression(Assign(Target(root, side, throughThis: false), 9L), writer, new DiagnosticBag());
        }

        Assert.Equal($"ǀAbsorbedSide(ref {AsRef}(in this)) = 9", writer.ToString().TrimEnd());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, "__Side_field")]
    [InlineData(true, AsRef + "(in this.__Side_field)")]
    public void ASetterBodyOfAnAncestor_WritesItsStorageByReferenceOnlyInAReadonlyStruct(bool isReadonly, string storage)
    {
        var root = Struct("Root", isReadonly: false);
        var setter = new PropertyAccessor();
        var side = Property(root, "Side", setter, isReadonly: true);
        setter.ExpressionBody = Assign(new BackingFieldReferenceExpression(HandBuiltModel.Node(), side), 9L);
        side.UsesBackingField = true;
        var leaf = Struct("Leaf", isReadonly, root);
        var writer = new CSharpWriter();

        using var setters = ReadonlySetters.Enter([root, leaf], model.Interner);
        TypeEmitter.EmitTypeBody(leaf, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, new DiagnosticBag());

        Assert.Contains($" {storage} = 9", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false, "public int Side { get; internal set; }")]
    [InlineData(true, false, "public int Side { get; init; }")]
    [InlineData(false, true, "internal set { __Side_field = 7; }")]
    [InlineData(true, true, $"internal set {{ {AsRef}(in this.__Side_field) = 7; }}")]
    public void AnInheritedInitAccessor_KeepsItsBodyWhereTheAncestorsConstructorAndAnObjectInitializerReachIt(bool isReadonly, bool bodied, string setter)
    {
        var root = Struct("Root", isReadonly);
        var body = HandBuiltModel.Block();
        var side = Property(root, "Side", new PropertyAccessor { IsInit = true, IsAuto = !bodied, Body = bodied ? body : null });
        side.UsesBackingField = bodied;
        body.Statements = [new ExpressionStatement(Assign(new BackingFieldReferenceExpression(HandBuiltModel.Node(), side), 7L))];
        root.ConstructorsList.Add(new Constructor("Root", root, [], DeclarationFragments.Public)
        {
            DeclaringType = root,
            Body = HandBuiltModel.Block(new ExpressionStatement(Assign(Target(root, side, throughThis: false), 3L))),
        });
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        TypeEmitter.EmitTypeBody(Struct("Leaf", isReadonly, root), new ConstraintClosureMap(), new VariadicUseRegistry(), writer, diagnostics);

        var text = string.Join(' ', writer.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains(setter, text, StringComparison.Ordinal);
        Assert.Contains(isReadonly && !bodied ? $"ǀAbsorbedSide(ref {AsRef}(in this)) = 3;" : "{ Side = 3; }", text, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, "public int Side { get; init; }", "(in this)) = 3;")]
    [InlineData(false, "public int Side { get; set; }", "{ Side = 3; }")]
    public void AnInheritedWritableAutoProperty_IsInitOnlyWhereAReadonlyStructAbsorbsIt(bool isReadonly, string declaration, string write)
    {
        var root = Struct("Root", isReadonly: false);
        var side = Property(root, "Side", new PropertyAccessor { IsAuto = true });
        root.ConstructorsList.Add(new Constructor("Root", root, [], DeclarationFragments.Public)
        {
            DeclaringType = root,
            Body = HandBuiltModel.Block(new ExpressionStatement(Assign(Target(root, side, throughThis: false), 3L))),
        });
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        TypeEmitter.EmitTypeBody(Struct("Leaf", isReadonly, root), new ConstraintClosureMap(), new VariadicUseRegistry(), writer, diagnostics);

        var text = string.Join(' ', writer.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains(declaration, text, StringComparison.Ordinal);
        Assert.Contains(write, text, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("auto", true)]
    [InlineData("static", false)]
    [InlineData("bodied", false)]
    [InlineData("init", false)]
    [InlineData("own", false)]
    [InlineData("writable", false)]
    public void OnlyAPlainSetterAReadonlyStructAbsorbsBecomesInitOnly(string shape, bool absorbed)
    {
        var root = Struct("Root", isReadonly: false);
        var setter = new PropertyAccessor { IsAuto = shape != "bodied", IsInit = shape == "init", Body = shape == "bodied" ? HandBuiltModel.Block() : null };
        var side = new Property("Side", model.Type("Int32"), DeclarationFragments.Public with { IsStatic = shape == "static" })
        {
            DeclaringType = root,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = setter,
        };
        var leaf = Struct("Leaf", isReadonly: shape != "writable", root);

        Assert.Equal(absorbed, ReadonlySetters.AbsorbedReadonly(side, shape == "own" ? root : leaf));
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

    private Property Property(StructType owner, string name, PropertyAccessor? setter = null, bool isReadonly = false)
    {
        var property = new Property(name, model.Type("Int32"), DeclarationFragments.Public with { IsReadonly = isReadonly })
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = setter,
        };
        owner.PropertiesList.Add(property);
        return property;
    }
}