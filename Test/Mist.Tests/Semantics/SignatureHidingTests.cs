using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CallFragments;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class SignatureHidingTests
{
    private const string AmbiguousId = "MIST0386";

    [Theory]
    [InlineData("var chosen = holder.Closed(x);", "IntBox")]
    [InlineData("var chosen = new Square().Sides(x);", "Square")]
    [InlineData("var chosen = derived.ByRef(x);", "Base")]
    [InlineData("var chosen = derived.ByRef(ref x);", "Derived")]
    [InlineData("var chosen = derived.Nested(new Left.Widget());", "Base")]
    [InlineData("var chosen = derived.Nested(new Right.Widget());", "Derived")]
    public void ADerivedDeclaration_HidesOnlyAnInheritedOneOfTheSameSignature(string statement, string expectedOwner)
    {
        var f = InheritedMembers();
        var invocation = f.Initializer<InvocationExpression>(statement);

        Assert.Equal(expectedOwner, invocation.Method?.DeclaringType?.Name);
    }

    [Theory]
    [InlineData("var chosen = derived[1];", "Base")]
    [InlineData("var chosen = derived[\"x\"];", "Derived")]
    public void AnInheritedIndexer_IsACandidateBesideTheDerivedOne(string statement, string expectedOwner)
    {
        var index = InheritedMembers().Initializer<IndexExpression>(statement);

        Assert.Equal(expectedOwner, index.Indexer?.DeclaringType?.Name);
    }

    [Fact]
    public void AnIndexerInheritedFromAGenericBase_TakesTheSlotItsClosingProduces()
    {
        var f = new CallFragments();
        var slots = f.Class("Slots<>");
        _ = Indexer(slots, Parameter(slots, "T"), f.String);
        _ = f.Class("IntSlots", new ConstructedType(slots, [f.Int]));

        var index = f.Bind<IndexExpression>("new IntSlots()[1]");

        Assert.Equal("Standard.Int32", index.ParameterType?.FullyQualifiedName);
    }

    [Fact]
    public void AnIndexerReachedThroughAnAbstract_IsACandidate()
    {
        var f = new CallFragments();
        var indexed = Abstract(f, "IIndexed");
        _ = Indexer(indexed, f.Int, f.String);
        var readable = Abstract(f, "IReadable");
        readable.BaseAbstractTypes.Add(indexed);
        var row = f.Class("Row");
        row.BaseAbstractTypes.Add(readable);
        _ = Indexer(row, f.Int, f.String);
        _ = f.Declare("IReadable readable = new Row();");

        var index = f.Bind<IndexExpression>("readable[1]");

        Assert.Equal("IIndexed", index.Indexer?.DeclaringType?.Name);
    }

    [Fact]
    public void AMemberThatWouldHideAnInheritedOne_LeavesTheUseBoundToTheInherited()
    {
        var f = new CallFragments();
        var root = f.Class("Root");
        var leaf = f.Class("Leaf", root);
        _ = Method(root, "Take", f.Int, false, f.Int);
        _ = Method(leaf, "Take", f.Int, false, f.Int);

        var invocation = Assert.IsType<InvocationExpression>(f.BindPostfix("new Leaf().Take(1)"));

        Assert.Equal("Root", invocation.Method?.DeclaringType?.Name);
    }

    [Fact]
    public void ALaterDeclarationRepeatingASignature_LeavesTheUseBoundToTheFirst()
    {
        var f = new CallFragments();
        var repeated = f.Class("Repeated");
        var first = Generic(repeated, "Take", true, ["T"], _ => f.String, p => [p[0]]);
        _ = Generic(repeated, "Take", true, ["U"], _ => f.String, p => [p[0]]);

        var invocation = Assert.IsType<InvocationExpression>(f.BindPostfix("Repeated.Take(1)"));

        Assert.Empty(f.Errors(AmbiguousId));
        Assert.Same(first, invocation.Method);
    }

    [Fact]
    public void OverloadsAReceiversArgumentMakesIdentical_AreNotRepeats()
    {
        var f = new CallFragments();
        var keyed = f.Class("Keyed<>");
        _ = Method(keyed, "Take", f.String, false, Parameter(keyed, "K"));
        var written = Method(keyed, "Take", f.String, false, f.Int);

        var invocation = Assert.IsType<InvocationExpression>(f.BindPostfix("new Keyed<int>().Take(3)"));

        Assert.Same(written, invocation.Method);
    }

    private static CallFragments InheritedMembers()
    {
        var f = new CallFragments();
        var left = f.Class("Left");
        var right = f.Class("Right");
        var leftWidget = NestedWidget(left);
        var rightWidget = NestedWidget(right);
        var root = f.Class("Base");
        var derived = f.Class("Derived", root);
        _ = Method(root, "ByRef", f.String, false, f.Int);
        var byRef = Method(derived, "ByRef", f.String, false, f.Int);
        byRef.ParametersList[0] = Ref("a", f.Int);
        _ = Method(root, "Nested", f.String, false, leftWidget);
        _ = Method(derived, "Nested", f.String, false, rightWidget);
        _ = Indexer(root, f.Int, f.String);
        _ = Indexer(derived, f.String, f.String);
        f.Local("derived", derived);
        f.Local("x", f.Int);

        var shape = Abstract(f, "IShape");
        _ = Method(shape, "Sides", f.String, false, f.Int);
        var square = f.Class("Square");
        square.BaseAbstractTypes.Add(shape);
        _ = Method(square, "Sides", f.String, false, f.Int);

        var box = Abstract(f, "IBox<>");
        _ = Method(box, "Closed", f.String, false, Parameter(box, "T"));
        var intBox = f.Class("IntBox");
        intBox.BaseAbstractTypes.Add(new ConstructedType(box, [f.Int]));
        _ = Method(intBox, "Closed", f.String, false, f.Int);
        f.Local("holder", intBox);
        return f;
    }

    private static ClassType NestedWidget(ClassType owner)
    {
        var widget = new ClassType("Widget", "Probe", owner.Scope, owner, null) { Modifiers = DeclarationFragments.Public };
        owner.NestedTypes.Add(widget);
        return widget;
    }

    private static AbstractType Abstract(CallFragments f, string name)
    {
        var type = new AbstractType(name, "Probe", f.Fragment.Types, null, null);
        f.Fragment.Register(type);
        return type;
    }
}