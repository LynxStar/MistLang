using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// What a holder's drop releases of its storage: a field of a type parameter constrained owned, every slot in declaration
/// order, and in a declared drop a relevant slot on every path that does not hand it on, as the purity judge also reads it.
/// </summary>
public sealed class StorageReleaseDecisionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(TypeParameterConstraintKind.Owned, true)]
    [InlineData(TypeParameterConstraintKind.Class, false)]
    public void AFieldOfATypeParameterConstrainedOwnedIsReleasedByItsHolder(TypeParameterConstraintKind constraint, bool released)
    {
        var holder = HandBuiltModel.OwnedClass("GH");
        var item = new TypeParameter("T", 0, new Scope(null), holder);
        item.ConstraintsList.Add(new KeywordConstraint(constraint));
        holder.TypeParametersList.Add(item);
        var value = new Field("V", item, OwnershipKind.Unrestricted, default) { DeclaringType = holder };
        holder.FieldsList.Add(value);

        Assert.Equal(released, DropInsertion.SynthesizesDrop(holder));
        Assert.Equal(released ? ["V"] : [], DropInsertion.DroppableFields(holder).Select(field => field.Name));
        if(released)
        {
            Assert.Equal("MistOwnership.Released(this.V);", DropInsertion.FieldDrop(value));
        }
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AHoldersFieldsAndAutomaticPropertiesAreReleasedInDeclarationOrder()
    {
        var keeper = Keeper();
        keeper.PropertiesList.Add(Automatic(keeper, "P1", offset: 1));
        keeper.FieldsList.Add(new Field("F1", f.Shared, OwnershipKind.Unrestricted, default) { DeclaringType = keeper, DeclarationNode = HandBuiltModel.Node(2) });
        keeper.PropertiesList.Add(Automatic(keeper, "P2", offset: 3));
        var writer = new CSharpWriter();
        var any = false;

        DropEmitter.Emit(keeper, writer, ref any);

        Assert.Equal(["P1", "F1", "P2"], DropInsertion.DroppableStorage(keeper).Select(slot => slot.Name));
        var emitted = writer.ToString();
        Assert.True(emitted.IndexOf("this.P1.Drop();", StringComparison.Ordinal) < emitted.IndexOf("this.F1.Drop();", StringComparison.Ordinal));
        Assert.True(emitted.IndexOf("this.F1.Drop();", StringComparison.Ordinal) < emitted.IndexOf("this.P2.Drop();", StringComparison.Ordinal));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("field", "on one branch", true)]
    [InlineData("field", "always", false)]
    [InlineData("field", "after an early return", true)]
    [InlineData("field", "behind a short circuit", true)]
    [InlineData("property", "on one branch", true)]
    [InlineData("property", "always", false)]
    [InlineData("property", "never", true)]
    public void ADeclaredDropReleasesRelevantStorageUnlessEveryPathHandsItOn(string kind, string shape, bool released)
    {
        var keeper = Keeper();
        Expression held;
        if(kind == "field")
        {
            var note = new Field("Note", f.Shared, OwnershipKind.Unrestricted, default) { DeclaringType = keeper };
            keeper.FieldsList.Add(note);
            held = Ref(note);
        }
        else
        {
            var note = Automatic(keeper, "Note", offset: 0);
            keeper.PropertiesList.Add(note);
            held = new PropertyReferenceExpression(HandBuiltModel.Node(), note);
        }

        var keep = f.Taking("Keep", f.Shared);
        Statement handed = Run(f.Call(keep, held));
        Statement[] body = shape switch
        {
            "on one branch" => [f.If(HandBuiltModel.Block(handed))],
            "always" => [handed],
            "after an early return" => [f.If(HandBuiltModel.Block(new ReturnStatement(null, null))), handed],
            "behind a short circuit" => [Run(f.Both(f.Condition(), f.Call(Kept(), held)))],
            _ => [],
        };
        var drop = new Method("Drop", f.Void, [], default) { DeclaringType = keeper, Body = HandBuiltModel.Block(body), DeclarationNode = HandBuiltModel.Node() };
        keeper.MethodsList.Add(drop);

        var plan = LocalLifetimes.Plan(drop.Body!, drop, keeper);

        Assert.Equal(released ? ["Note"] : [], DropInsertion.ReleasedStorage(drop, keeper, plan).Select(found => found.Slot.Name));
        Assert.Equal(released, PurityJudge.ExitDrops(drop.Body!, drop).Any(exit => exit.Name == "Note"));
    }

    private Method Kept()
    {
        var kept = new Method("Kept", f.Boolean, [new Parameter("u", f.Shared)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        f.Sink.MethodsList.Add(kept);
        return kept;
    }

    private ClassType Keeper()
    {
        var keeper = f.Relevant("Keeper");
        keeper.MethodsList.Clear();
        return keeper;
    }

    private Property Automatic(ClassType holder, string name, int offset)
    {
        return new Property(name, f.Shared, default)
        {
            DeclaringType = holder,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
            DeclarationNode = HandBuiltModel.Node(offset),
        };
    }
}