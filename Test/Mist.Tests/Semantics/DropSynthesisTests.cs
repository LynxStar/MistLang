using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class DropSynthesisTests
{
    private readonly HandBuiltModel model = new();

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("a linear class holding a linear field", true)]
    [InlineData("an array of relevant elements", true)]
    [InlineData("a Result with a droppable error", true)]
    [InlineData("an optional awaited task", true)]
    [InlineData("a task lookalike", false)]
    [InlineData("a relevant class holding a relevant field", true)]
    [InlineData("an affine class holding an affine field", true)]
    [InlineData("an owned class holding an affine field", true)]
    [InlineData("a linear struct holding a linear field", true)]
    [InlineData("a linear class holding an optional linear field", true)]
    [InlineData("a linear class holding a union with a linear member", true)]
    [InlineData("a linear class holding a linear type parameter", true)]
    [InlineData("a linear class holding a union of a linear type parameter and a value", true)]
    [InlineData("a relevant class holding a union of a relevant type parameter and a value", true)]
    [InlineData("a linear class holding a union of two linear type parameters", true)]
    [InlineData("a linear class holding a union of an unconstrained type parameter and a value", false)]
    [InlineData("a linear struct holding a union of a linear type parameter and a value", true)]
    [InlineData("a linear class holding an optional linear type parameter", true)]
    [InlineData("a linear class holding a holder whose Drop is synthesized", true)]
    [InlineData("a subclass of an owned class holding an affine field", true)]
    [InlineData("an ordinary class holding a relevant field", false)]
    [InlineData("a linear class that declares Drop", false)]
    [InlineData("a linear class holding only a value with nothing to release", false)]
    [InlineData("a linear class holding a holder with nothing to release", false)]
    [InlineData("a relevant class holding a type that inherits IDisposable", false)]
    [InlineData("a relevant class holding an optional type that inherits IDisposable", false)]
    public void ATypeHasASynthesizedDropOnlyWhereItHoldsADroppableFieldUnderAHolder(string shape, bool synthesizes)
    {
        var holder = Holder(shape);

        Assert.Equal(synthesizes, DropSynthesis.Synthesizes(CloneDerivation.Empty, holder));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("whose subclass holds a linear field", true)]
    [InlineData("whose subclass holds nothing to release", false)]
    [InlineData("that is sealed", false)]
    public void AFieldTypedAsAnUnsealedBaseIsDroppableWhereASubclassReleasesSomething(string shape, bool synthesizes)
    {
        var ticket = Disciplined(HandBuiltModel.Class("Ticket"), SubstructuralDiscipline.Linear, declaresDrop: true);
        var parent = Disciplined(HandBuiltModel.Class("Parent"), SubstructuralDiscipline.Linear, declaresDrop: false);
        parent.Modifiers = parent.Modifiers with { IsSealed = shape == "that is sealed" };
        var child = Holding(Disciplined(HandBuiltModel.Class("Child", parent), SubstructuralDiscipline.Linear, declaresDrop: false), shape == "whose subclass holds nothing to release" ? model.Type("Int32") : ticket);
        var holder = Holding(Disciplined(HandBuiltModel.Class("Holder"), SubstructuralDiscipline.Linear, declaresDrop: false), parent);

        DropSynthesis.MarkSubclassDrops([ticket, parent, child, holder]);

        Assert.Equal((synthesizes, synthesizes), (DropSynthesis.Synthesizes(CloneDerivation.Empty, parent), DropSynthesis.Synthesizes(CloneDerivation.Empty, holder)));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AStructWithItsOwnStorageSynthesizesOnlyWithoutAnInheritedDeclaration(bool declares, bool synthesizes)
    {
        var payload = Disciplined(HandBuiltModel.Class("Payload"), SubstructuralDiscipline.Relevant, declaresDrop: true);
        var root = Disciplined(HandBuiltModel.Struct("Root"), SubstructuralDiscipline.Relevant, declares);
        var leaf = Holding(Disciplined(HandBuiltModel.Struct("Leaf"), SubstructuralDiscipline.Relevant, declaresDrop: false), payload);
        leaf.BaseType = root;

        Assert.Equal(synthesizes, DropSynthesis.Synthesizes(CloneDerivation.Empty, leaf));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void InheritedDisposalRequiresDisposableFlagsOnBothDefinitions(bool projectedBase, bool expected)
    {
        var parent = HandBuiltModel.Class("Stream<>");
        parent.IsDisposableDrop = projectedBase;
        var child = HandBuiltModel.Class("Reader", new ConstructedType(parent, [model.Type("Int32")]));
        child.IsDisposableDrop = true;

        Assert.Equal(expected, DropSynthesis.InheritsDisposal(child));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void NestedSealedLeafMarksOnlyTheRootAndEnablesAnEarlierHolderOnTheNextPass()
    {
        var earlier = HandBuiltModel.Class("Base");
        var root = HandBuiltModel.Class("Base");
        var middle = HandBuiltModel.Class("Middle", root);
        var leaf = Disciplined(HandBuiltModel.Class("Leaf", middle), SubstructuralDiscipline.Linear, declaresDrop: true);
        leaf.Modifiers = leaf.Modifiers with { IsSealed = true };
        middle.NestedTypes.Add(leaf);
        var child = Holding(HandBuiltModel.OwnedClass("Holder", earlier), root);

        DropSynthesis.Run([earlier, child, middle, root, middle]);

        Assert.True(earlier.DropsInSubclass);
        Assert.True(root.DropsInSubclass);
        Assert.False(middle.DropsInSubclass);
        Assert.True(DropSynthesis.SynthesizesInChain(CloneDerivation.Empty, leaf));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void RecursiveStorageCutsOnlyTheActiveEdge(bool hasExit)
    {
        var outer = HandBuiltModel.OwnedClass("Node");
        var inner = Holding(HandBuiltModel.OwnedClass("Node"), outer);
        _ = Holding(outer, inner);
        if(hasExit)
        {
            _ = Holding(inner, Disciplined(HandBuiltModel.Class("Resource"), SubstructuralDiscipline.Linear, declaresDrop: true));
        }

        Assert.Equal(hasExit, DropSynthesis.Synthesizes(CloneDerivation.Empty, outer));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void CyclicBasesWithoutAReleaseTerminateWithoutMarkingEitherClass()
    {
        var first = HandBuiltModel.Class("First");
        var second = HandBuiltModel.Class("Second", first);
        first.BaseType = second;

        DropSynthesis.Run([first, second]);

        Assert.False(first.DropsInSubclass);
        Assert.False(second.DropsInSubclass);
        Assert.False(DropSynthesis.SynthesizesInChain(CloneDerivation.Empty, first));
    }

    private ConcreteType Holder(string shape)
    {
        var ticket = Disciplined(HandBuiltModel.Class("Ticket"), SubstructuralDiscipline.Linear, declaresDrop: true);
        var pass = Disciplined(HandBuiltModel.Class("Pass"), SubstructuralDiscipline.Affine, declaresDrop: true);
        var note = Disciplined(HandBuiltModel.Class("Note"), SubstructuralDiscipline.Relevant, declaresDrop: true);
        var item = new TypeParameter("T", 0, new Scope(null), null);
        item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
        var other = new TypeParameter("U", 1, new Scope(null), null);
        other.ConstraintsList.Add(new KeywordConstraint(shape.StartsWith("a relevant", StringComparison.Ordinal) ? TypeParameterConstraintKind.Relevant : TypeParameterConstraintKind.Linear));
        var free = new TypeParameter("V", 2, new Scope(null), null);

        var holder = shape switch
        {
            "a linear struct holding a linear field" or "a linear struct holding a union of a linear type parameter and a value"
                => Disciplined(HandBuiltModel.Struct("Pack"), SubstructuralDiscipline.Linear, declaresDrop: false),
            "a relevant class holding a relevant field" or "a relevant class holding a union of a relevant type parameter and a value"
                or "a relevant class holding a type that inherits IDisposable" or "a relevant class holding an optional type that inherits IDisposable"
                => Disciplined(HandBuiltModel.Class("Pack"), SubstructuralDiscipline.Relevant, declaresDrop: false),
            "an affine class holding an affine field" => Disciplined(HandBuiltModel.Class("Pack"), SubstructuralDiscipline.Affine, declaresDrop: false),
            "an owned class holding an affine field" => HandBuiltModel.OwnedClass("Pack"),
            "a subclass of an owned class holding an affine field" => HandBuiltModel.Class("Pack", HandBuiltModel.OwnedClass("Base")),
            "an ordinary class holding a relevant field" => HandBuiltModel.Class("Pack"),
            _ => Disciplined(HandBuiltModel.Class("Pack"), SubstructuralDiscipline.Linear, declaresDrop: shape == "a linear class that declares Drop"),
        };

        IMistType held = shape switch
        {
            "an array of relevant elements" => new ConstructedType(model.Type("Array<,>"), [note, new LiftedType(model.Type("Int32"), 1)]),
            "a Result with a droppable error" => new ConstructedType(model.Type("Result<,>"), [model.Type("Int32"), ticket]),
            "an optional awaited task" => new UnionType([new ConstructedType(model.Type("Task<>"), [model.Type("Int32")]), model.Type("Void")]),
            "a task lookalike" => new ConstructedType(HandBuiltModel.Class("Task<>"), [ticket]),
            "a relevant class holding a relevant field" or "an ordinary class holding a relevant field" => note,
            "an affine class holding an affine field" or "an owned class holding an affine field" or "a subclass of an owned class holding an affine field" => pass,
            "a linear class holding an optional linear field" => new UnionType([ticket, model.Type("Void")]),
            "a linear class holding a union with a linear member" => new UnionType([ticket, model.Type("Int32")]),
            "a linear class holding a linear type parameter" => item,
            "a linear class holding a union of a linear type parameter and a value" or "a relevant class holding a union of a relevant type parameter and a value"
                or "a linear struct holding a union of a linear type parameter and a value" => new UnionType([other, model.Type("Int32")]),
            "a linear class holding an optional linear type parameter" => new UnionType([item, model.Type("Void")]),
            "a linear class holding a union of two linear type parameters" => new UnionType([item, other]),
            "a linear class holding a union of an unconstrained type parameter and a value" => new UnionType([free, model.Type("Int32")]),
            "a linear class holding a holder whose Drop is synthesized" => Holding(Disciplined(HandBuiltModel.Class("Inner"), SubstructuralDiscipline.Linear, declaresDrop: false), ticket),
            "a linear class holding only a value with nothing to release" => model.Type("Int32"),
            "a relevant class holding a type that inherits IDisposable" => InheritingDisposal(),
            "a relevant class holding an optional type that inherits IDisposable" => new UnionType([InheritingDisposal(), model.Type("Void")]),
            "a linear class holding a holder with nothing to release" => Holding(Disciplined(HandBuiltModel.Class("Inner"), SubstructuralDiscipline.Linear, declaresDrop: false), model.Type("Int32")),
            _ => ticket,
        };

        return Holding(holder, held);
    }

    private static ClassType InheritingDisposal()
    {
        var parent = HandBuiltModel.Class("Stream");
        var child = HandBuiltModel.Class("FileStream", parent);
        parent.HasDrop = parent.IsDisposableDrop = child.HasDrop = child.IsDisposableDrop = true;
        return child;
    }

    private static ConcreteType Holding(ConcreteType holder, IMistType held)
    {
        holder.FieldsList.Add(new Field("Held", held, OwnershipKind.Unrestricted, default) { DeclaringType = holder });
        return holder;
    }

    private ConcreteType Disciplined(ConcreteType type, SubstructuralDiscipline discipline, bool declaresDrop)
    {
        type.Modifiers = new MemberModifiers { Discipline = discipline };

        if(declaresDrop)
        {
            type.MethodsList.Add(new Method("Drop", model.Type("Void"), [], new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = type });
        }

        return type;
    }
}