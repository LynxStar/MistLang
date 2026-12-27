using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class UnionDropDecisionTests
{
    private readonly LifetimeFragments f = new();

    private IMistType Text => f.Model.Type("String");

    [Fact]
    public void AUnionWithADroppableMemberReleasesThroughItsCarrier()
    {
        Assert.Equal("Drop", DropInsertion.ExitAction(new UnionType([f.Token, Text])));
        Assert.Equal("u.Drop()", DropInsertion.DropChain("u", new UnionType([f.Token, Text])));
        Assert.Equal("u.Drop()", DropInsertion.DropChain("u", new UnionType([f.Plain, f.Once])));
    }

    [Fact]
    public void AUnionWhoseMembersHaveNoDropOwesNothing()
    {
        Assert.Null(DropInsertion.ExitAction(new UnionType([Text, f.Model.Type("Int32")])));
        Assert.Null(DropInsertion.ExitAction(new UnionType([Text, f.Void])));
        Assert.Null(UnionDropEmitter.Carrier(new UnionType([Text, f.Void])));
    }

    [Fact]
    public void AnOptionalReleasesItsValueOnlyWhenOneIsThere()
    {
        var optional = new UnionType([f.Token, f.Void]);

        Assert.Equal("Drop", DropInsertion.ExitAction(optional));
        Assert.Equal("m?.Drop()", DropInsertion.DropChain("m", optional));
        Assert.Null(UnionDropEmitter.Carrier(optional));
    }

    /// <summary>
    /// A drop that hands back a droppable value is chained, and once the first link may be absent every
    /// later link may be too.
    /// </summary>
    [Fact]
    public void AnOptionalsDropChainStaysConditionalThroughEveryLink()
    {
        var box = Droppable("Box", SubstructuralDiscipline.Linear, returns: f.Token);

        Assert.Equal("(b?.Drop())?.Drop()", DropInsertion.DropChain("b", new UnionType([box, f.Void])));
        Assert.Equal("(b.Drop()).Drop()", DropInsertion.DropChain("b", box));
    }

    [Fact]
    public void AScopesEndLeavesAnAffineMemberToBeForgotten()
    {
        Assert.Equal("u.DropAtScopeExit()", DropInsertion.ScopeExitChain("u", new UnionType([f.Once, f.Token])));
        Assert.Equal("u.Drop()", DropInsertion.ScopeExitChain("u", new UnionType([f.Token, Text])));
        Assert.Equal("m?.Drop()", DropInsertion.ScopeExitChain("m", new UnionType([f.Token, f.Void])));
    }

    [Fact]
    public void AUnionOwesAReleaseAtScopeExitWhenAMemberIsLinearOrRelevant()
    {
        Assert.True(DropInsertion.Releases(new UnionType([f.Token, Text])));
        Assert.True(DropInsertion.Releases(new UnionType([f.Once, f.Token])));
        Assert.True(DropInsertion.Releases(new UnionType([f.Shared, f.Void])));
        Assert.False(DropInsertion.Releases(new UnionType([f.Once, Text])));
        Assert.False(DropInsertion.Releases(new UnionType([Text, f.Void])));
    }

    [Fact]
    public void ALocalOfALinearTypeParameterOwesNoReleaseTheSyntacticFallbackWouldDecide()
    {
        var item = new TypeParameter("T", 0, new Scope(null), null);
        item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));

        Assert.False(DropInsertion.Releases(item));
        Assert.False(DropInsertion.Releases(new UnionType([item, f.Void])));
        Assert.False(DropInsertion.DropsAtScopeExit(new ResultModel().Result(new UnionType([item, f.Void]), Text)));
    }

    [Theory]
    [InlineData(true, "value.Drop();")]
    [InlineData(false, "")]
    public void AnAffineBoundReleasesOnlyWhenItsActualArgumentOwesADrop(bool linear, string expected)
    {
        var item = new TypeParameter("T", 0, new Scope(null), null);
        item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Affine));
        using var closing = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([item], [linear ? f.Token : f.Once]));

        Assert.Equal(expected, DropInsertion.EndChain("value", item, blocking: true));
    }

    [Fact]
    public void AUnionFieldIsDroppableAndMakesALinearContainerSynthesizeADrop()
    {
        var holder = HandBuiltModel.Class("Pocket");
        holder.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var slot = new Field("Slot", new UnionType([f.Token, f.Void]), OwnershipKind.Owned, default) { DeclaringType = holder };
        holder.FieldsList.Add(slot);

        Assert.Equal([slot], DropInsertion.DroppableFields(holder));
        Assert.True(DropInsertion.SynthesizesDrop(holder));
        Assert.Equal("this.Slot?.Drop();", DropInsertion.FieldDrop(slot));
    }

    [Fact]
    public void ADeclaredDropStillOwesItsUnionField()
    {
        var holder = HandBuiltModel.Class("Sack");
        holder.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var slot = new Field("Slot", new UnionType([f.Token, Text]), OwnershipKind.Owned, default) { DeclaringType = holder };
        var drop = new Method("Drop", f.Void, [], default) { DeclaringType = holder, Body = HandBuiltModel.Block() };
        holder.FieldsList.Add(slot);
        holder.MethodsList.Add(drop);

        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Cover(slot);
        plan.Owe(slot);

        Assert.Equal<(Field, LifetimeRelease)>([(slot, LifetimeRelease.AtExit)], DropInsertion.ReleasedFields(drop, holder, plan));
        Assert.Equal("this.Slot.Drop();", DropInsertion.FieldDrop(slot));
    }

    [Fact]
    public void AnOptionalFieldOfADisciplinedTypeParameterIsDroppedWhenPresent()
    {
        var box = HandBuiltModel.Class("LBox");
        box.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var parameter = new TypeParameter("T", 0, box.Scope, box);
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
        var item = new Field("Item", new UnionType([parameter, f.Void]), OwnershipKind.Unrestricted, default) { DeclaringType = box };
        box.FieldsList.Add(item);

        Assert.Equal([item], DropInsertion.DroppableFields(box));
        Assert.Equal("MistOwnership.Released(this.Item);", DropInsertion.FieldDrop(item));
    }

    [Fact]
    public void TheCarriersDropReleasesEachDroppableMemberUnderItsTag()
    {
        Assert.Equal(
            """

            public void Drop()
            {
                if (_tag == 1)
                {
                    ((Once)_value).Drop();
                }
                if (_tag == 2)
                {
                    ((Token)_value).Drop();
                }
            }

            public void DropAtScopeExit()
            {
                if (_tag == 2)
                {
                    ((Token)_value).Drop();
                }
            }

            """,
            Emitted(new UnionType([f.Once, f.Token, Text])));
    }

    [Fact]
    public void ACarrierWhoseMembersAllDropAtScopeExitDeclaresOneRelease()
    {
        Assert.Equal(
            """

            public void Drop()
            {
                if (_tag == 2)
                {
                    ((Token)_value).Drop();
                }
            }

            """,
            Emitted(new UnionType([Text, f.Token])));
        Assert.Equal("", Emitted(new UnionType([Text, f.Model.Type("Int32")])));
    }

    [Fact]
    public void AHolderLeavesAMemberThatInheritsIDisposableAndAWithScopeReleasesIt()
    {
        var stream = Disposable("Stream", parent: null);
        var file = Disposable("File", stream);
        var mixed = new UnionType([stream, file]);
        var holder = HandBuiltModel.Class("Pocket");
        holder.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        foreach(var (name, type) in new (string, IMistType)[] { ("Direct", stream), ("Inherited", file), ("Maybe", new UnionType([file, f.Void])), ("Either", mixed) })
        {
            holder.FieldsList.Add(new Field(name, type, OwnershipKind.Unrestricted, default) { DeclaringType = holder });
        }

        Assert.Equal(["this.Direct.Dispose();", "this.Either.DropHeld();"], DropInsertion.DroppableFields(holder).Select(DropInsertion.FieldDrop));
        Assert.Equal("u.Drop()", DropInsertion.DropChain("u", mixed));
        Assert.Equal("f?.Dispose()", DropInsertion.DropChain("f", new UnionType([file, f.Void])));
    }

    [Fact]
    public void AnArrayLeavesAnElementThatInheritsIDisposableAsAnyHolderDoes()
    {
        var stream = Disposable("Stream", parent: null);
        var file = Disposable("File", stream);
        var holder = HandBuiltModel.Class("Shelf");
        holder.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var items = new Field("Items", ArrayOf(new UnionType([f.Shared, file])), OwnershipKind.Unrestricted, default) { DeclaringType = holder };
        holder.FieldsList.Add(items);

        BodyEmitter.ResetTemporaries();

        Assert.Equal("MistOwnership.EndedEach(xs, __e1 => { __e1.DropHeld(); })", DropInsertion.ScopeExitChain("xs", items.Type));
        Assert.Equal("MistOwnership.EndedEach(this.Items, __e2 => { __e2.DropHeld(); });", DropInsertion.FieldDrop(items));
        Assert.Equal("MistOwnership.EndedEach(xs, __e3 => { __e3.Drop(); })", DropInsertion.ScopeExitChain("xs", ArrayOf(new UnionType([f.Shared, stream]))));
        Assert.Equal("MistOwnership.EndedEach(xs, __e4 => { __e4.Drop(); })", DropInsertion.ScopeExitChain("xs", ArrayOf(f.Shared)));
        Assert.Null(DropInsertion.ExitAction(ArrayOf(file)));
    }

    [Fact]
    public void AnExplicitlyImplementedDisposeIsReachedThroughTheInterface()
    {
        var hidden = HandBuiltModel.Class("Listener");
        hidden.HasDrop = hidden.IsDisposableDrop = true;

        Assert.Equal("((System.IDisposable)x).Dispose()", DropInsertion.DropChain("x", hidden));
        Assert.Equal("((System.IDisposable?)x)?.Dispose()", DropInsertion.DropChain("x", new UnionType([hidden, f.Void])));
    }

    private ConstructedType ArrayOf(IMistType element)
    {
        return new ConstructedType(f.Model.Type("Array<,>"), [element, new LiftedType(f.Int32, 2L)]);
    }

    private ClassType Disposable(string name, ClassType? parent)
    {
        var type = parent is null ? HandBuiltModel.Class(name) : HandBuiltModel.Class(name, parent);
        type.HasDrop = type.IsDisposableDrop = true;
        if(parent is null)
        {
            type.MethodsList.Add(new Method("Dispose", f.Void, [], new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = type });
        }

        return type;
    }

    private static ClassType Droppable(string name, SubstructuralDiscipline discipline, IMistType returns)
    {
        var type = HandBuiltModel.Class(name);
        type.Modifiers = new MemberModifiers { Discipline = discipline };
        type.MethodsList.Add(new Method("Drop", returns, [], default) { DeclaringType = type });
        return type;
    }

    private static string Emitted(UnionType union)
    {
        var writer = new CSharpWriter();
        UnionDropEmitter.Emit(union, writer);
        return writer.ToString();
    }
}