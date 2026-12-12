using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A union of type parameters that one instantiation closes to a single type, `A | B` with both `Token`, is released as that
/// type: a holder of it is droppable and its release is the member's own, guarded for a reference that may be unset, never
/// the bare value. A union that stays a union is released through its carrier.
/// </summary>
[Trait("Tier", "1")]
public sealed class CollapsedUnionReleaseTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("a linear class for both", "old?.Drop()")]
    [InlineData("a linear struct for both", "old.Drop()")]
    [InlineData("an outer type parameter for both", "global::MistOwnership.Released(old)")]
    [InlineData("a linear class and Int32", "old.Drop()")]
    public void AUnionOfTypeParametersIsReleasedAsTheTypeItClosesTo(string closing, string release)
    {
        var holder = HandBuiltModel.Class("Two");
        holder.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var a = Parameter(holder, "A");
        var b = Parameter(holder, "B");
        var field = new Field("V", new UnionType([a, b]), OwnershipKind.Unrestricted, default) { DeclaringType = holder };
        holder.FieldsList.Add(field);
        var (first, second) = Closing(closing);

        using(TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([a, b], [first, second])))
        {
            Assert.Equal(release, DropInsertion.DropChain("old", field.Type));
            Assert.Contains(field, DropInsertion.DroppableFields(holder));
        }
    }

    private (IMistType, IMistType) Closing(string closing)
    {
        switch(closing)
        {
            case "a linear class for both":
                return (f.Token, f.Token);
            case "a linear struct for both":
                var pen = HandBuiltModel.Struct("Pen");
                pen.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
                pen.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = pen });
                return (pen, pen);
            case "an outer type parameter for both":
                var outer = Parameter(f.Sink, "T");
                return (outer, outer);
            default:
                return (f.Token, f.Int32);
        }
    }

    private static TypeParameter Parameter(IHasTypeParameters owner, string name)
    {
        var parameter = DeclarationFragments.Parameter(owner, new Scope(null), name);
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
        return parameter;
    }
}