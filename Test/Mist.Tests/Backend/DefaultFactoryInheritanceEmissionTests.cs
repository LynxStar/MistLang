using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.GenericDefaultShapes;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class DefaultFactoryInheritanceEmissionTests
{
    [Fact]
    public void AnIntrinsicBaseHasNoGeneratedFactoryToHide()
    {
        var parent = HandBuiltModel.Class("Parent");
        parent.Modifiers = DeclarationFragments.Public with { IsIntrinsic = true };
        var child = HandBuiltModel.Class("Child", parent);

        Assert.DoesNotContain("public new static", Emit(child), StringComparison.Ordinal);
    }

    [Fact]
    public void AConstructedBaseFactoryUsesItsClosedWitnessTypesWhenCheckingHiding()
    {
        var shapes = new GenericDefaultShapes();
        var parent = shapes.Box(name: "Parent");
        var child = shapes.Type("Child");
        child.BaseType = Construct(parent, Parameter(child, "U"));

        Assert.Contains("public new static Child<U> __CreateDefault(System.Func<U> __default_U)", Emit(child), StringComparison.Ordinal);
    }

    [Fact]
    public void DifferentWitnessSignaturesDoNotClaimToHideAnInheritedFactory()
    {
        var shapes = new GenericDefaultShapes();
        var child = shapes.Type("Child", baseType: Construct(shapes.Box(name: "Parent"), shapes.Integer));
        _ = Slot(child, "Value", Parameter(child, "T"));

        Assert.Contains("public static Child<T> __CreateDefault(System.Func<T> __default_T)", Emit(child), StringComparison.Ordinal);
        Assert.DoesNotContain("public new static", Emit(child), StringComparison.Ordinal);
    }

    [Fact]
    public void AnEarlierAncestorFactoryIsComparedThroughTheFullConstructionPath()
    {
        var shapes = new GenericDefaultShapes();
        var grandparent = shapes.Box(name: "Grandparent");
        var parent = shapes.Type("Parent");
        parent.BaseType = Construct(grandparent, Parameter(parent, "T"));
        _ = Slot(parent, "Second", Parameter(parent, "U"));
        var child = shapes.Type("Child");
        var value = Parameter(child, "V");
        child.BaseType = Construct(parent, value, shapes.Integer);

        Assert.Contains("public new static Child<V> __CreateDefault(System.Func<V> __default_V)", Emit(child), StringComparison.Ordinal);
    }

    [Fact]
    public void AnInheritedNestedTypeKeepsItsDefaultThroughEveryBaseConstructor()
    {
        var shapes = new GenericDefaultShapes();
        var parent = shapes.Type("Parent");
        var item = Parameter(parent);
        var node = new DeclarationFragments().Class("Node", parent);
        parent.NestedTypes.Add(node);
        _ = Slot(node, "Held", item);
        var middle = shapes.Type("Middle");
        middle.BaseType = Construct(parent, Parameter(middle, "U"));
        var child = shapes.Type("Child");
        child.BaseType = Construct(middle, Parameter(child, "V"));

        var text = Emit(child);

        Assert.Contains("Child(System.Func<V> __default_V)", text, StringComparison.Ordinal);
        Assert.Contains(": base(marker, __default_V)", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "Probe.Parent<T>.Child")]
    [InlineData(false, "Child")]
    public void AFactoryNamesItsOwnTypeInFullOnlyWhereTheBareNameIsAnInheritedType(bool inheritsParent, string expected)
    {
        var shapes = new GenericDefaultShapes();
        var parent = shapes.Type("Parent");
        _ = Parameter(parent);
        var child = new DeclarationFragments().Class("Child", parent);
        parent.NestedTypes.Add(child);
        child.BaseType = Construct(inheritsParent ? parent : shapes.Box(name: "Elsewhere"), shapes.Integer);

        var text = Emit(child);

        Assert.Contains($"static {expected} __CreateDefault(", text, StringComparison.Ordinal);
        Assert.Contains($"return new {expected}(", text, StringComparison.Ordinal);
    }

    private static string Emit(ConcreteType type)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var anyEmitted = false;
        DefaultEmitter.Emit(type, writer, diagnostics, ref anyEmitted);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}