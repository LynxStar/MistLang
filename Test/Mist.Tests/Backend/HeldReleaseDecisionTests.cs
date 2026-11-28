using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// What a holder releases: a with block a value of a type parameter under a discipline or owned, a completed value task the
/// result nobody took (a default one holds none, and a task, awaitable again, is left alone), and a type under any
/// discipline, or owned, every droppable field and automatic property it holds.
/// </summary>
[Trait("Tier", "1")]
public sealed class HeldReleaseDecisionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(TypeParameterConstraintKind.Linear, true)]
    [InlineData(TypeParameterConstraintKind.Relevant, true)]
    [InlineData(TypeParameterConstraintKind.Affine, true)]
    [InlineData(TypeParameterConstraintKind.Owned, true)]
    [InlineData(TypeParameterConstraintKind.Class, false)]
    public void AWithBlockReleasesAValueOfATypeParameterThroughTheRuntime(TypeParameterConstraintKind constraint, bool released)
    {
        var item = new TypeParameter("X", 0, new Scope(null), null);
        item.ConstraintsList.Add(new KeywordConstraint(constraint));

        Assert.Equal(released, DropInsertion.ReleasesInstalled(item));
        Assert.Equal(released ? "MistOwnership.Released(x)" : "x", DropInsertion.DropChain("x", item));
    }

    [Theory]
    [InlineData(true, true, true, "if (v.AsTask().GetAwaiter().GetResult() is { } __e1) { __e1.Drop(); }")]
    [InlineData(true, true, false, "if ((await v) is { } __e1) { __e1.Drop(); }")]
    [InlineData(true, false, true, "MistTasks.Complete(v);")]
    [InlineData(true, false, false, "await v;")]
    [InlineData(false, true, true, "MistTasks.Complete(v);")]
    [InlineData(false, true, false, "await v;")]
    public void CompletingAValueTaskReleasesTheResultNobodyTook(bool valueTask, bool linearResult, bool blocking, string expected)
    {
        var definition = ((ConstructedType)(valueTask ? f.ValueTask : f.Task)).Definition;
        var task = f.Model.Interner.GetOrCreateConstructedType(definition, [linearResult ? f.Token : f.Int32]);
        BodyEmitter.ResetTemporaries();

        Assert.Equal(expected, TaskReleases.Completion("v", task, blocking));
    }

    [Theory]
    [InlineData(SubstructuralDiscipline.Affine, false, true)]
    [InlineData(SubstructuralDiscipline.None, true, true)]
    [InlineData(SubstructuralDiscipline.None, false, false)]
    public void ATypeUnderAnyDisciplineOrOwnedReleasesItsDroppableFields(SubstructuralDiscipline discipline, bool owned, bool synthesizes)
    {
        var wallet = HandBuiltModel.Class("Wallet");
        wallet.Modifiers = new MemberModifiers { Discipline = discipline, IsOwned = owned };
        var held = new Field("Held", f.Optional(f.Once), OwnershipKind.Unrestricted, default) { DeclaringType = wallet };
        wallet.FieldsList.Add(held);

        Assert.Equal(synthesizes, DropInsertion.SynthesizesDrop(wallet));
        Assert.Equal(synthesizes ? "Drop" : null, DropInsertion.ExitAction(wallet));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void ARecursiveOwnedTypeIsDecidedByWhatElseItHolds(bool holdsDroppable, bool synthesizes)
    {
        var node = HandBuiltModel.OwnedClass("Node");
        node.FieldsList.Add(new Field("Next", f.Optional(node), OwnershipKind.Unrestricted, default) { DeclaringType = node });
        if(holdsDroppable)
        {
            node.FieldsList.Add(new Field("Pass", f.Once, OwnershipKind.Unrestricted, default) { DeclaringType = node });
        }

        Assert.Equal(synthesizes, DropInsertion.SynthesizesDrop(node));
        Assert.Equal(synthesizes ? ["Next", "Pass"] : [], DropInsertion.DroppableFields(node).Select(field => field.Name));
    }

    [Theory]
    [InlineData(true, "this.Note.Drop();")]
    [InlineData(false, null)]
    public void AnAutomaticPropertyIsReleasedWithItsHolder(bool automatic, string? expected)
    {
        var keeper = f.Relevant("Keeper");
        keeper.MethodsList.Clear();
        var note = new Property("Note", f.Shared, default)
        {
            DeclaringType = keeper,
            Getter = automatic ? new PropertyAccessor { IsAuto = true } : new PropertyAccessor { Body = HandBuiltModel.Block() },
            Setter = automatic ? new PropertyAccessor { IsAuto = true } : null,
        };
        keeper.PropertiesList.Add(note);

        var released = DropInsertion.DroppableProperties(keeper).Select(DropInsertion.PropertyDrop).ToList();

        Assert.Equal(expected is null ? [] : [expected], released);
        Assert.Equal(automatic, DropInsertion.SynthesizesDrop(keeper));
    }
}