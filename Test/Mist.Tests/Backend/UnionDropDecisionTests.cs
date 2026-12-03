using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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
        var item = new TypeParameter("T", 0, new Scope(null), null);
        item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));

        Assert.True(DropInsertion.Releases(new UnionType([f.Token, Text])));
        Assert.True(DropInsertion.Releases(new UnionType([f.Once, f.Token])));
        Assert.True(DropInsertion.Releases(new UnionType([item, f.Void])));
        Assert.False(DropInsertion.Releases(new UnionType([f.Once, Text])));
        Assert.False(DropInsertion.Releases(new UnionType([Text, f.Void])));
    }

    [Fact]
    public void ACalleeLeavesAFrozenOrBorrowedUnionParameterToItsCaller()
    {
        var owned = LifetimeFragments.Owned("o", f.Optional(f.Token));
        var method = f.Function(
            "Peek",
            HandBuiltModel.Block(),
            LifetimeFragments.Owned("a", f.Optional(f.Token), OwnershipKind.Frozen),
            LifetimeFragments.Owned("b", f.Optional(f.Token), OwnershipKind.Borrowed),
            LifetimeFragments.Owned("c", f.TokenOrText, OwnershipKind.Frozen),
            owned);

        Assert.Equal([(owned, LifetimeRelease.AtExit)], DropInsertion.ReleasedParameters(method, method.Body!, LifetimePlan.Empty));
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

        Assert.Equal([slot], DropInsertion.FieldsOwedBy(drop, holder));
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