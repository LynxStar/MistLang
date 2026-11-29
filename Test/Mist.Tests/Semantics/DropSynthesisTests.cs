using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// drop-semantics Requirement 10: a type with a droppable field and no declared <c>Drop</c> has one the program model gives
/// it, so a call binds to it as to a declared one, but only where the type has a single holder to release what it holds.
/// </summary>
[Trait("Tier", "1")]
public sealed class DropSynthesisTests
{
    private readonly HandBuiltModel model = new();

    [Theory]
    [InlineData("a linear class holding a linear field", true)]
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
    public void ATypeHasASynthesizedDropOnlyWhereItHoldsADroppableFieldUnderAHolder(string shape, bool synthesizes)
    {
        var holder = Holder(shape);

        Assert.Equal(synthesizes, DropSynthesis.Synthesizes(holder));
    }

    [Theory]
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

        Assert.Equal((synthesizes, synthesizes), (DropSynthesis.Synthesizes(parent), DropSynthesis.Synthesizes(holder)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RunGivesASynthesizedDropOnlyToATypeThatDeclaresNone(bool declares)
    {
        var holder = Holder(declares ? "a linear class that declares Drop" : "a linear class holding a linear field");

        DropSynthesis.Run([holder], model.Type("Void"));

        Assert.Equal(!declares, holder.SynthesizedDrop is { IsSynthesizedDrop: true, Name: "Drop", ParametersList.Count: 0 });
    }

    [Fact]
    public void MemberLookupFindsASynthesizedDrop()
    {
        var holder = Holder("a linear class holding a linear field");
        holder.SynthesizedDrop = new Method("Drop", model.Type("Void"), [], new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = holder, IsSynthesizedDrop = true };

        var found = Assert.IsType<MethodGroupResult>(TypeMemberLookup.Find(holder, new LookupRequest("Drop", MemberVisibility.InstanceOnly, null)));

        Assert.Same(holder.SynthesizedDrop, Assert.Single(found.Methods));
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
                => Disciplined(HandBuiltModel.Class("Pack"), SubstructuralDiscipline.Relevant, declaresDrop: false),
            "an affine class holding an affine field" => Disciplined(HandBuiltModel.Class("Pack"), SubstructuralDiscipline.Affine, declaresDrop: false),
            "an owned class holding an affine field" => HandBuiltModel.OwnedClass("Pack"),
            "a subclass of an owned class holding an affine field" => HandBuiltModel.Class("Pack", HandBuiltModel.OwnedClass("Base")),
            "an ordinary class holding a relevant field" => HandBuiltModel.Class("Pack"),
            _ => Disciplined(HandBuiltModel.Class("Pack"), SubstructuralDiscipline.Linear, declaresDrop: shape == "a linear class that declares Drop"),
        };

        IMistType held = shape switch
        {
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
            "a linear class holding a holder with nothing to release" => Holding(Disciplined(HandBuiltModel.Class("Inner"), SubstructuralDiscipline.Linear, declaresDrop: false), model.Type("Int32")),
            _ => ticket,
        };

        return Holding(holder, held);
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