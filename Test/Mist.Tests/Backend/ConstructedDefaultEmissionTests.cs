using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.GenericDefaultShapes;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ConstructedDefaultEmissionTests
{
    private const string Marker = "global::Mist.Emission.CSharp.__DefaultInit";

    private readonly GenericDefaultShapes shapes = new();

    [Fact]
    public void ConstructorlessGeneric_TakesAWitnessForTheParameterItsStorageZeroes()
    {
        var emitted = Emit(shapes.Box());

        Assert.Contains($"public Box(global::System.Func<T> __default_T) : this(default({Marker}), __default_T)\n", emitted, StringComparison.Ordinal);
        Assert.Contains($"protected Box({Marker} marker, global::System.Func<T> __default_T)\n", emitted, StringComparison.Ordinal);
        Assert.Contains("this.Value = __default_T();", emitted, StringComparison.Ordinal);
        Assert.Contains("public static Box<T> __CreateDefault(global::System.Func<T> __default_T)\n", emitted, StringComparison.Ordinal);
        Assert.Contains($"return new Box<T>(default({Marker}), __default_T);", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void GenericWithoutAZeroedParameter_KeepsItsPublicConstructorAsItsDefault()
    {
        var lifted = shapes.Type("Lifted");
        _ = Parameter(lifted, "K");
        _ = Slot(lifted, "Count", shapes.Integer);

        var emitted = Emit(lifted);

        Assert.Contains("public Lifted()\n", emitted, StringComparison.Ordinal);
        Assert.Contains("return new Lifted<K>();", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("constructorless", "public IntBox() : base(default(global::Mist.Emission.CSharp.__DefaultInit), () => default(")]
    [InlineData("constructor-and-a-block", "protected IntBox(global::Mist.Emission.CSharp.__DefaultInit marker) : base(marker, () => default(")]
    public void TypeOverAConstructedBase_StartsFromThatBasesSentinelWithItsWitnessFilled(string shape, string expected)
    {
        var intBox = shapes.Type("IntBox", baseType: Construct(shapes.Box("constructor-and-a-block"), shapes.Integer));

        if(shape != "constructorless")
        {
            _ = Constructor(intBox);
            Block(intBox);
        }

        var emitted = Emit(intBox);

        Assert.Contains(expected, emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("base()", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void GenericOverAConstructionOfItsOwnParameter_PassesItsWitnessThrough()
    {
        var derived = shapes.Type("Derived");
        derived.BaseType = Construct(shapes.Box(), Parameter(derived, "U"));

        Assert.Contains(
            $"protected Derived({Marker} marker, global::System.Func<U> __default_U) : base(marker, __default_U)\n",
            Emit(derived), StringComparison.Ordinal);
    }

    [Fact]
    public void StructOverAConstructedStructBase_AssignsInheritedStorageItsSubstitutedDefault()
    {
        var container = shapes.Box("constructor-and-a-block", isStruct: true, name: "Container");
        var intBox = shapes.Type("IntBox", isStruct: true, baseType: Construct(container, shapes.Inner()));

        var emitted = Emit(intBox);

        Assert.Contains("this.Value = Inner.__CreateDefault();", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain(": base(", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DefaultOfAConstruction_CallsTheOneFactoryWithItsArgumentsDefault(bool admitted)
    {
        var box = Construct(shapes.Box(), admitted ? shapes.Inner() : shapes.Connection());

        Assert.Equal(admitted ? "global::Probe.Box<Inner>.__CreateDefault(() => Inner.__CreateDefault())" : null, DefaultSynthesis.Expression(box));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DefaultConstraintClosedOverAConstruction_IsWitnessedByItsDefault(bool admitted)
    {
        var parameter = Parameter(shapes.Type("Maker"), defaultConstrained: true);
        var box = Construct(shapes.Box(), admitted ? shapes.Inner() : shapes.Connection());

        Assert.Equal(
            [admitted ? "() => global::Probe.Box<Inner>.__CreateDefault(() => Inner.__CreateDefault())" : null],
            DefaultConstraintWitness.Arguments([parameter], [box]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConstructorlessNew_PassesTheSameSemanticWitnessAsDefault(bool isStruct)
    {
        var box = Construct(shapes.Box(isStruct: isStruct), shapes.Inner());
        var allocation = new NewExpression(HandBuiltModel.Node(), box, [], null, [], null);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitExpression(allocation, writer, diagnostics);

        Assert.Equal("new global::Probe.Box<Inner>(() => Inner.__CreateDefault())", writer.ToString());
        Assert.Equal("global::Probe.Box<Inner>.__CreateDefault(() => Inner.__CreateDefault())", DefaultSynthesis.Expression(box));
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ExplicitConstructor_DoesNotPassTheStorageDefaultWitness()
    {
        var declaration = shapes.Box("constructor-and-a-block");
        var box = Construct(declaration, shapes.Inner());
        var allocation = new NewExpression(HandBuiltModel.Node(), box, [], declaration.ConstructorsList[0], [], null);
        var writer = new CSharpWriter();

        BodyEmitter.EmitExpression(allocation, writer, new DiagnosticBag());

        Assert.Equal("new global::Probe.Box<Inner>()", writer.ToString());
        Assert.Contains("() => Inner.__CreateDefault()", DefaultSynthesis.Expression(box), StringComparison.Ordinal);
    }

    private static string Emit(ConcreteType type)
    {
        var writer = new CSharpWriter();
        var anyEmitted = false;

        DefaultEmitter.Emit(type, writer, new DiagnosticBag(), ref anyEmitted);

        return writer.ToString().Replace("\r\n", "\n", StringComparison.Ordinal);
    }
}