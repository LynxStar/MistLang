using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class StructUnsafeReachTests
{
    private readonly HandBuiltModel model = new();
    private readonly StructType tree = HandBuiltModel.Struct("Tree");
    private readonly StructType bush = HandBuiltModel.Struct("Bush");
    private readonly DiagnosticBag diagnostics = new();

    private IMistType Integer { get; } = new StructType("Int32", "Standard", new Scope(null), null, null);

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, "UnsafeAccessorKind.Field", "(in Tree __target);")]
    [InlineData(true, "UnsafeAccessorKind.StaticField", "(Tree __target);")]
    public void AStructsFieldAccessor_TakesAnInstanceByReferenceAndNamesTheStructItselfForAStatic(bool isStatic, string kind, string target)
    {
        var accessors = new UnsafeAccessors(bush, "In", diagnostics);

        _ = accessors.Field(PrivateField("weight", tree, isStatic), tree);

        var declared = Assert.Single(accessors.Declarations);
        Assert.Contains(kind + ",", declared[0], StringComparison.Ordinal);
        Assert.EndsWith(target, declared[1], StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnInheritedStructFieldsAccessor_TargetsEachStructThatHoldsACopyAtTheTypeItsBaseCloses()
    {
        var plant = HandBuiltModel.Struct("Plant");
        plant.TypeParametersList.Add(new TypeParameter("T", 0, plant.Scope, plant));
        tree.BaseType = new ConstructedType(plant, [Integer]);
        var seed = new Field("seed", plant.TypeParametersList[0], OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Protected })
        {
            DeclaringType = plant,
        };
        var accessors = new UnsafeAccessors(bush, "In", diagnostics);

        Assert.Equal("__In_Probe_Tree_seed", accessors.Field(seed, tree));
        Assert.Equal("__In_Probe_Plant_Access<int>.__seed", accessors.Field(seed, tree.BaseType));

        Assert.EndsWith("ref int __In_Probe_Tree_seed(in Tree __target);", Assert.Single(accessors.Declarations)[1], StringComparison.Ordinal);
        Assert.EndsWith("ref T __seed(in Probe.Plant<T> __target);", Assert.Single(accessors.Holders).Members[1], StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnInheritedStructFieldReadOnTheDerivedStruct_IsReachedOnTheDerivedStruct()
    {
        var plant = HandBuiltModel.Struct("Plant");
        tree.BaseType = plant;
        var height = PrivateField("height", plant);

        var (emitted, declared) = Emit(new MemberAccessExpression(HandBuiltModel.Node(), Local("copy", tree), "height", Integer, member: new FieldResult(height, plant, [])));

        Assert.Equal("__Out_Probe_Tree_height(copy)", emitted);
        Assert.Contains("(in Tree __target);", declared, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACallOfAStructsPrivateStaticMethod_PassesADefaultTarget()
    {
        var make = PrivateMethod("Make", Integer, isStatic: true);
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), tree), "Make", Integer);

        Assert.Equal("__Out_Probe_Tree_Make(default)", Emit(new InvocationExpression(HandBuiltModel.Node(), callee, [], Integer, make, null)).Emitted);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AConditionalCallOfAStructsPrivateVoidMethod_UnwrapsTheOptionalBeforeTheAccessor()
    {
        var bump = PrivateMethod("Bump", model.Type("Void"));
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), Local("maybe", Optional(tree)), "Bump", model.Type("Void"), isConditional: true);
        using var signatures = StructReceivers.Enter(new Signatures(new Dictionary<object, MemberSignature> { [bump] = MemberSignature.Nothing with { Readonly = true } },
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>()));

        var emitted = Emit(new InvocationExpression(HandBuiltModel.Node(5), callee, [], model.Type("Void"), bump, null)).Emitted;

        Assert.Equal("__Out_When(maybe, __reached5 => __Out_Probe_Tree_Bump(__reached5.GetValueOrDefault()))", emitted);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACompoundWriteToAStructsPrivateComputedProperty_UpdatesTheReceiverInPlace()
    {
        var target = new MemberAccessExpression(HandBuiltModel.Node(), Local("copy", tree), "Note", Integer, member: new PropertyResult(Computed(), tree, []));
        var compound = new CompoundAssignmentExpression(
            HandBuiltModel.Node(), target, BinaryOperatorKind.Add, HandBuiltModel.Literal(Integer, 2L), Integer, null, IncrementForm.None);

        var (emitted, declared) = Emit(compound);

        Assert.Equal(
            "__Out_UpdatedInPlace(copy, (object?)null, (in __t, __k) => __Out_Probe_Tree_get_Note(__t), (in __t, __k, __v) => __Out_Probe_Tree_set_Note(__t, __v), __o => __o + (2), false)",
            emitted);
        Assert.Contains("__Out_UpdatedInPlace<__TTarget, __TKey, __T>(in __TTarget target, ", declared, StringComparison.Ordinal);
        Assert.Contains("private delegate void __Out_Set<__TTarget, __TKey, __T>(in __TTarget target, __TKey key, __T value);", declared, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnInitializerSettingAStructsPrivateField_ReturnsTheValueItsEntriesWrote()
    {
        var weight = PrivateField("weight", tree);
        var constructor = new Constructor(".ctor", tree, [], new MemberModifiers()) { DeclaringType = tree };
        var entry = new ObjectInitializerAssignment(
            HandBuiltModel.Node(), "weight", HandBuiltModel.Literal(Integer, 1L), Integer, member: new FieldResult(weight, tree, []));

        Assert.Equal(
            "__Out_Bound(new Tree(), __initialized0 => { __Out_Probe_Tree_weight(__initialized0) = 1; return __initialized0; })",
            Emit(new NewExpression(HandBuiltModel.Node(), tree, [], constructor, [entry], [])).Emitted);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, "__Out_Probe_Tree_Grown(box.Inner)")]
    [InlineData(true, "__Out_Probe_Tree_Grown((Tree)(box.Inner))")]
    public void ACallOnAReadonlyStructField_RunsOnACopyOfIt(bool isReadonly, string expected)
    {
        var box = HandBuiltModel.Class("Box");
        var inner = new Field("Inner", tree, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = isReadonly }) { DeclaringType = box };
        var receiver = new MemberAccessExpression(HandBuiltModel.Node(), Local("box", box), "Inner", tree, member: new FieldResult(inner, box, []));
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Grown", Integer);

        Assert.Equal(expected, Emit(new InvocationExpression(HandBuiltModel.Node(), callee, [], Integer, PrivateMethod("Grown", Integer), null)).Emitted);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void APrivateCallOnAPrivateAutoProperty_RunsOnTheValueItsGetterReturns()
    {
        var proto = new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), tree), "Proto", tree,
            member: new PropertyResult(Auto("Proto", tree, isStatic: true), tree, []));
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), proto, "Bump", Integer);

        Assert.Equal(
            "__Out_Probe_Tree_Bump(__Out_Probe_Tree_get_Proto(default))",
            Emit(new InvocationExpression(HandBuiltModel.Node(), callee, [], Integer, PrivateMethod("Bump", Integer), null)).Emitted);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void APublicCallOnAPrivateAutoProperty_RunsOnTheValueItsGetterReturns(bool isImplicit)
    {
        var leaf = HandBuiltModel.Struct("Leaf");
        var part = Auto("Part", leaf);
        Expression read = isImplicit ? new PropertyReferenceExpression(HandBuiltModel.Node(), part)
            : new MemberAccessExpression(HandBuiltModel.Node(), Local("copy", tree), "Part", leaf, member: new PropertyResult(part, tree, []));
        var grow = new Method("Grow", Integer, [], new MemberModifiers()) { DeclaringType = leaf };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), read, "Grow", Integer);

        Assert.Equal(
            $"__Out_Probe_Tree_get_Part({(isImplicit ? "this" : "copy")}).Grow()",
            Emit(new InvocationExpression(HandBuiltModel.Node(), callee, [], Integer, grow, null)).Emitted);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnAssignmentReadAsAValueThroughAStructsPrivateProperty_WritesTheStructInPlace()
    {
        var note = new Property("Note", Integer, new MemberModifiers { Accessibility = Accessibility.Private })
        {
            DeclaringType = tree,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block() },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block() },
        };
        var target = new MemberAccessExpression(HandBuiltModel.Node(), Local("copy", tree), "Note", Integer, member: new PropertyResult(note, tree, []));

        Assert.Equal(
            "__Out_AssignedInPlace(copy, (object?)null, (int)(2), (in __t, __k, __v) => __Out_Probe_Tree_set_Note(__t, __v))",
            Emit(new AssignmentExpression(HandBuiltModel.Node(), target, HandBuiltModel.Literal(Integer, 2L), Integer)).Emitted);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AWriteToAPrivateAutoProperty_StoresThroughItsBackingField()
    {
        var target = new MemberAccessExpression(HandBuiltModel.Node(), Local("copy", tree), "Count", Integer, member: new PropertyResult(Auto("Count", Integer), tree, []));
        var maybe = new MemberAccessExpression(
            HandBuiltModel.Node(), Local("copy", tree), "Maybe", Optional(Integer), member: new PropertyResult(Auto("Maybe", Optional(Integer)), tree, []));
        var two = HandBuiltModel.Literal(Integer, 2L);

        Assert.Equal("__Out_Probe_Tree_Count(copy) = 2", Emit(new AssignmentExpression(HandBuiltModel.Node(), target, two, Integer)).Emitted);
        Assert.Equal(
            "__Out_Probe_Tree_Count(copy) += 2",
            Emit(new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, two, Integer, null, IncrementForm.None)).Emitted);
        Assert.Equal(
            "__Out_Probe_Tree_Maybe(copy) ??= 2",
            Emit(new AssignmentExpression(HandBuiltModel.Node(), maybe, two, Optional(Integer), isCoalescing: true)).Emitted);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, "ref int")]
    [InlineData(true, "ref readonly int")]
    public void APrivateFieldsAccessor_ReturnsAReadonlyReferenceWhereTheFieldIsReadonly(bool isReadonly, string returned)
    {
        var weight = new Field("weight", Integer, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Private, IsReadonly = isReadonly })
        {
            DeclaringType = tree,
        };

        var (emitted, declared) = Emit(new MemberAccessExpression(HandBuiltModel.Node(), Local("copy", tree), "weight", Integer, member: new FieldResult(weight, tree, [])));

        Assert.Equal("__Out_Probe_Tree_weight(copy)", emitted);
        Assert.Contains($"static extern {returned} __Out_Probe_Tree_weight(", declared, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnInitializerSettingAnInheritedStructProperty_TargetsTheCreatedStruct()
    {
        var plant = HandBuiltModel.Struct("Plant");
        tree.BaseType = plant;
        var height = Auto("Height", Integer, declaring: plant);
        var constructor = new Constructor(".ctor", tree, [], new MemberModifiers()) { DeclaringType = tree };
        using var accessors = new InitializerAccessors(diagnostics);

        Assert.Equal(
            "global::__MistInitializerAccess.__Initialize_Probe_Tree_set_Height(made, 1);",
            InitializerAccessors.Set(new NewExpression(HandBuiltModel.Node(), tree, [], constructor, [], []), height, "made", "1"));
    }

    private (string Emitted, string Declared) Emit(Expression expression)
    {
        BodyEmitter.ResetTemporaries();
        using var promotion = AsyncPromotion.Enter(model.Model);
        using var reach = UnsafeReach.Enter(bush, HandBuiltModel.Conversion(bush, tree, bush), "Out", diagnostics);
        var emitted = BodyEmitter.Render(expression, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return (emitted, string.Join("\n", reach.Declarations.SelectMany(lines => lines)));
    }

    private Field PrivateField(string name, StructType declaring, bool isStatic = false)
    {
        return new Field(name, Integer, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Private, IsStatic = isStatic })
        {
            DeclaringType = declaring,
        };
    }

    private Method PrivateMethod(string name, IMistType returns, bool isStatic = false)
    {
        return new Method(name, returns, [], new MemberModifiers { Accessibility = Accessibility.Private, IsStatic = isStatic }) { DeclaringType = tree };
    }

    private Property Computed()
    {
        return new Property("Note", Integer, new MemberModifiers { Accessibility = Accessibility.Private })
        {
            DeclaringType = tree,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block() },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block() },
        };
    }

    private Property Auto(string name, IMistType type, bool isStatic = false, StructType? declaring = null)
    {
        return new Property(name, type, new MemberModifiers { Accessibility = Accessibility.Private, IsStatic = isStatic })
        {
            DeclaringType = declaring ?? tree,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
    }

    private IMistType Optional(IMistType type)
    {
        return model.Interner.GetOrCreateUnionType([type, model.Type("Void")]);
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }
}