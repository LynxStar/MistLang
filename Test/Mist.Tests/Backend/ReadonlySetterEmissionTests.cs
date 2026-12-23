using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class ReadonlySetterEmissionTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };
    private static readonly MemberModifiers Readonly = Public with { IsReadonly = true };

    private readonly HandBuiltModel model = new();
    private readonly ClassType integer;

    public ReadonlySetterEmissionTests()
    {
        integer = model.Type("Int32");
        integer.Modifiers = new MemberModifiers { IsReadonly = true, IsIntrinsic = true };
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, false, "set")]
    [InlineData(false, true, "init")]
    [InlineData(true, false, "init")]
    public void ASetterIsSpelledInitWhenTheSourceOrTheReadonlyPropertyMakesItOne(bool declared, bool readonlySetter, string keyword)
    {
        Assert.Equal(keyword, AccessorEmitter.Header(new PropertyAccessor { IsAuto = true, IsInit = declared }, isSetter: true, isReadonly: false, access: "", init: readonlySetter ? true : null));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("class", "public int Score { get; init; }")]
    [InlineData("struct", "public readonly int Score { get; init; }")]
    [InlineData("readonly struct", "public int Score { get; init; }")]
    public void AReadonlyPropertySetOnlyByConstructorsIsEmittedInitOnly(string shape, string expected)
    {
        ConcreteType owner = shape == "class" ? HandBuiltModel.Class("Owner") : HandBuiltModel.Struct("Owner");
        owner.Modifiers = new MemberModifiers { IsReadonly = shape == "readonly struct" };
        var score = Declare(owner, Readonly);
        owner.ConstructorsList.Add(new Constructor(owner.Name, owner, [], Public) { DeclaringType = owner, Body = HandBuiltModel.Block() });

        Assert.Equal(expected, Emitted([owner], score, owner));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("not readonly", "public int Score { get; set; }")]
    [InlineData("static", "public static int Score { get; set; }")]
    [InlineData("setter with its own promise", "public int Score { get; set; }")]
    [InlineData("async constructor", "public int Score { get; set; }")]
    public void APropertySetOutsideACSharpConstructorKeepsItsSetter(string reason, string expected)
    {
        var owner = HandBuiltModel.Struct("Owner");
        var modifiers = reason switch { "not readonly" => Public, "static" => Readonly with { IsStatic = true }, _ => Readonly };
        var score = Declare(owner, modifiers, reason == "setter with its own promise" ? new MemberModifiers { IsLocal = true } : null);
        owner.ConstructorsList.Add(new Constructor(owner.Name, owner, [], Public with { IsAsync = reason == "async constructor" }) { DeclaringType = owner, Body = HandBuiltModel.Block() });

        Assert.Equal(expected, Emitted([owner], score, owner));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("implemented", false)]
    [InlineData("inherited", false)]
    [InlineData("mapped", false)]
    [InlineData("qualified", false)]
    [InlineData("CLR base", false)]
    [InlineData("get-only abstract", true)]
    [InlineData("init abstract", true)]
    [InlineData("another name", true)]
    public void APropertyAnsweringASetAccessorKeepsItsSetter(string shape, bool init)
    {
        var owner = HandBuiltModel.Class("Owner");
        var contract = new AbstractType("IScored", "Probe", new Scope(null), null, null);
        var score = Declare(owner, shape == "qualified" ? new MemberModifiers { IsReadonly = true } : Readonly, closing: shape == "qualified" ? contract : null);
        var derived = HandBuiltModel.Class("Derived", owner);
        var slot = new Property(shape is "mapped" or "another name" ? "Points" : "Score", integer, Public)
        {
            DeclaringType = contract,
            Getter = new PropertyAccessor(),
            Setter = shape == "get-only abstract" ? null : new PropertyAccessor { IsInit = shape == "init abstract" },
        };
        contract.PropertiesList.Add(slot);

        switch(shape)
        {
            case "mapped":
                owner.ConformancesList.Add(new ConformanceDeclaration(owner, contract, "Probe", [new PropertyMapping(score, slot, contract)], [], HandBuiltModel.Node()));
                break;
            case "CLR base":
                var native = HandBuiltModel.Class("Native");
                native.Assembly = new MistAssembly("System.Runtime", MistAssemblyKind.Ambient);
                native.PropertiesList.Add(new Property("Score", integer, Public)
                {
                    DeclaringType = native,
                    SlotKind = NativeSlotKind.Defaulted,
                    Getter = new PropertyAccessor(),
                    Setter = new PropertyAccessor(),
                });
                owner.BaseType = native;
                break;
            default:
                (shape == "inherited" ? derived : owner).BaseAbstractTypes.Add(contract);
                break;
        }

        var emitted = Emitted([owner, derived], score, owner).Split('\n')[0].Trim();
        Assert.EndsWith(init ? " { get; init; }" : " { get; set; }", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AStructThatAbsorbsTheReadonlyPropertyDeclaresAPlainSetterForItsInitializerMethod()
    {
        var root = HandBuiltModel.Struct("Root");
        var score = Declare(root, Readonly);
        var leaf = HandBuiltModel.Struct("Leaf");
        leaf.BaseType = root;

        Assert.Equal("public readonly int Score { get; init; }", Emitted([root, leaf], score, root));
        Assert.Equal("public int Score { get; set; }", Emitted([root, leaf], score, leaf));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AReadonlyStructThatAbsorbsTheReadonlyPropertyDeclaresItInitOnly()
    {
        var root = HandBuiltModel.Struct("Root");
        var score = Declare(root, Readonly);
        var leaf = HandBuiltModel.Struct("Leaf");
        leaf.BaseType = root;
        leaf.Modifiers = new MemberModifiers { IsReadonly = true };

        Assert.Equal("public int Score { get; init; }", Emitted([root, leaf], score, leaf));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, "MistInitializerWrites.Set<Owner, int>(__constructed0, \"Score\", __initialized0);")]
    [InlineData(false, "__constructed0.Score = __initialized0;")]
    public void AnInitializerEntryAppliedThroughALambdaReachesTheInitOnlySetterFromInsideTheBody(bool isReadonly, string expected)
    {
        var owner = HandBuiltModel.Class("Owner");
        var score = Declare(owner, isReadonly ? Readonly : Public);
        var node = HandBuiltModel.Node();
        var value = HandBuiltModel.Literal(integer, 5L);
        var entry = new ObjectInitializerAssignment(node, "Score", value, integer, member: new PropertyResult(score, owner, []));
        var allocation = new NewExpression(node, owner, [], null, [entry], []);
        using var setters = ReadonlySetters.Enter([owner], model.Interner);

        Assert.Contains(expected, ConstructorInitializers.Apply(allocation, _ => "created", _ => "5"), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("the generic class")]
    [InlineData("a class deriving from it")]
    [InlineData("a parameter bounded by it")]
    public void AnInitializerEntryOnATypeParameterClosesTheOwnerThroughItsConstraint(string bound)
    {
        var owner = HandBuiltModel.Class("Owner");
        owner.TypeParametersList.Add(new TypeParameter("T", 0, owner.Scope, owner));
        var score = Declare(owner, Readonly);
        var closed = new ConstructedType(owner, [integer]);
        var derived = HandBuiltModel.Class("Derived");
        derived.BaseType = closed;
        var other = new TypeParameter("Y", 1, new Scope(null), null);
        other.ConstraintsList.Add(new TypeConstraint(closed));
        var created = new TypeParameter("X", 0, new Scope(null), null);
        created.ConstraintsList.Add(new TypeConstraint(bound switch
        {
            "the generic class" => closed,
            "a class deriving from it" => derived,
            _ => other,
        }));
        var node = HandBuiltModel.Node();
        var entry = new ObjectInitializerAssignment(node, "Score", HandBuiltModel.Literal(integer, 5L), integer, member: new PropertyResult(score, closed, []));
        var allocation = new NewExpression(node, created, [], null, [entry], []);
        using var setters = ReadonlySetters.Enter([owner, derived], model.Interner);

        Assert.Contains($"MistInitializerWrites.Set<{TypeNameEmitter.Emit(closed)}, {TypeNameEmitter.Emit(integer)}>(", ConstructorInitializers.Apply(allocation, _ => "created", _ => "5"), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("the closed nested type")]
    [InlineData("a class deriving from it")]
    [InlineData("a parameter bounded by it")]
    public void ATypeNestedInAGenericClosesThroughTheTypeEnclosingIt(string shape)
    {
        var outer = HandBuiltModel.Class("Outer");
        outer.TypeParametersList.Add(new TypeParameter("T", 0, outer.Scope, outer));
        var inner = new ClassType("Inner", "Probe", outer.Scope, outer, null);
        var closed = new ConstructedType(inner, [], new ConstructedType(outer, [integer]));
        var derived = HandBuiltModel.Class("Derived");
        derived.BaseType = closed;
        var bounded = new TypeParameter("X", 0, new Scope(null), null);
        bounded.ConstraintsList.Add(new TypeConstraint(closed));

        Assert.Same(closed, UnsafeReach.ClosedOwner(inner, shape switch
        {
            "the closed nested type" => closed,
            "a class deriving from it" => derived,
            _ => bounded,
        }));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(Accessibility.Private)]
    [InlineData(Accessibility.Protected)]
    public void AnInitializerEntryNamesANestedOwnerOnlyInsideTheBody(Accessibility accessibility)
    {
        var program = HandBuiltModel.Class("Program");
        var owner = new ClassType("Owner", "Probe", program.Scope, program, null) { Modifiers = new MemberModifiers { Accessibility = accessibility } };
        var score = Declare(owner, Readonly);
        var created = new TypeParameter("X", 0, new Scope(null), null);
        created.ConstraintsList.Add(new TypeConstraint(owner));
        var node = HandBuiltModel.Node();
        var entry = new ObjectInitializerAssignment(node, "Score", HandBuiltModel.Literal(integer, 5L), integer, member: new PropertyResult(score, owner, []));
        var allocation = new NewExpression(node, created, [], null, [entry], []);
        using var setters = ReadonlySetters.Enter([program, owner], model.Interner);
        using var accessors = new InitializerAccessors(new DiagnosticBag());

        Assert.Contains($"MistInitializerWrites.Set<{TypeNameEmitter.Emit(owner)}, {TypeNameEmitter.Emit(integer)}>(", ConstructorInitializers.Apply(allocation, _ => "created", _ => "5"), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void TypeParametersThatBoundEachOtherCloseNoOwner()
    {
        var owner = HandBuiltModel.Class("Owner");
        owner.TypeParametersList.Add(new TypeParameter("T", 0, owner.Scope, owner));
        var first = new TypeParameter("X", 0, new Scope(null), null);
        var second = new TypeParameter("Y", 1, new Scope(null), null);
        first.ConstraintsList.Add(new TypeConstraint(second));
        second.ConstraintsList.Add(new TypeConstraint(first));

        Assert.Same(owner, UnsafeReach.ClosedOwner(owner, first));
    }

    private Property Declare(ConcreteType owner, MemberModifiers modifiers, MemberModifiers? promise = null, IMistType? closing = null)
    {
        var property = new Property("Score", integer, modifiers)
        {
            DeclaringType = owner,
            DeclarationNode = HandBuiltModel.Node(),
            ImplementedClosing = closing,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true, OwnModifiers = promise },
        };
        owner.PropertiesList.Add(property);
        return property;
    }

    private string Emitted(IReadOnlyList<ConcreteType> program, Property property, ConcreteType emittedIn)
    {
        using var setters = ReadonlySetters.Enter(program, model.Interner);
        var members = ReadonlyEmission.For(emittedIn);
        var writer = new CSharpWriter();
        PropertyEmitter.Emit(property, members.OnProperty(property), members.OnGetterOf(property), writer, new DiagnosticBag(), self: emittedIn as StructType);
        return writer.ToString().Trim();
    }
}