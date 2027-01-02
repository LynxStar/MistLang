using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class ConcreteTypeBodyConstructionTests
{
    private readonly BindingFragments f = new();

    [Fact]
    public void ASlotInAClassIsRefusedAndTheMembersAroundItAreStillBuilt()
    {
        var holder = Build(Class("class Holder { Int32 before; type Item; Int32 after; }"));

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0336", diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(30, diagnostic.Position().Start.Column);
        Assert.Equal(["before", "after"], holder.FieldsList.Select(field => field.Name));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void EveryDefaultBlockAfterTheFirstIsRefusedAndTheFirstIsKept(int count)
    {
        var defaults = string.Join("\n", Enumerable.Range(0, count).Select(i => $"    default {{ f{i} = zero }}"));
        var declaration = Class($"class Holder {{\n{defaults}\n}}");
        var blocks = declaration.TypeBody.Members.Cast<DefaultBlockMemberMemberDeclarationNode>().Select(member => member.DefaultBlock).ToArray();

        var holder = Build(declaration);

        var refusals = f.Diagnostics.ToImmutableArray();
        Assert.Equal(Enumerable.Repeat("MIST0337", count - 1), refusals.Select(diagnostic => diagnostic.Number.Value));
        Assert.Equal(Enumerable.Range(3, count - 1).Select(line => (line, 5)),
            refusals.Select(diagnostic => (diagnostic.Position().Start.Line, diagnostic.Position().Start.Column)));
        Assert.All(refusals, diagnostic =>
        {
            Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
            Assert.Contains("'Holder'", diagnostic.Message);
        });
        Assert.Same(blocks[0], holder.DefaultBlock!.DeclarationNode);
        Assert.Equal("f0", Assert.Single(holder.DefaultBlock.Entries).FieldName);
    }

    [Fact]
    public void OneDefaultBlockIsTheTypesDefaultBlock()
    {
        var declaration = Class("class Holder { Int32 count; default { count = zero } }");
        var block = Assert.IsType<DefaultBlockMemberMemberDeclarationNode>(declaration.TypeBody.Members[1]).DefaultBlock;

        var holder = Build(declaration);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(block, holder.DefaultBlock!.DeclarationNode);
        Assert.Equal("count", Assert.Single(holder.DefaultBlock.Entries).FieldName);
    }

    [Fact]
    public void NestedOverridesStayWithTheirBindingAndEntriesKeepWrittenOrder()
    {
        var holder = Build(Class("class Holder { default { a: Int32 { x = 1 y = 2 } b = 3 c: Missing d: Int32 { z = 4 } } }"));

        Assert.Equal("MIST0298", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
        var entries = holder.DefaultBlock!.Entries;
        Assert.Equal(["a", "b", "c", "d"], entries.Select(entry => entry.FieldName));
        Assert.Equal(["x", "y"], Assert.IsType<DefaultBindingEntry>(entries[0]).NestedEntries.Select(entry => entry.FieldName));
        _ = Assert.IsType<DefaultValueEntry>(entries[1]);
        Assert.Empty(Assert.IsType<DefaultBindingEntry>(entries[2]).NestedEntries);
        var last = Assert.IsType<DefaultBindingEntry>(entries[3]);
        Assert.Equal("z", Assert.Single(last.NestedEntries).FieldName);
        Assert.Same(f.Built.Type("Int32"), last.BoundType);
    }

    [Fact]
    public void GroupedMembersJoinTheirOwnRegionInDeclarationOrder()
    {
        var holder = Build(Class("packed class Holder { Int32 a; packed { Int32 b; _: 3; static Int32 s; Int32 c; } _: 2; Int32 d; class Nested { } Int32 Read() { } }"));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal(["a", "b", "s", "c", "d"], holder.FieldsList.Select(field => field.Name));
        Assert.Equal([true, false], holder.PackedRegions.Select(region => region.WholeType));
        Assert.Equal(["a", "_", "d"], holder.PackedRegions[0].Entries.Select(entry => entry.Name));
        Assert.Equal(["b", "_", "c"], holder.PackedRegions[1].Entries.Select(entry => entry.Name));
        _ = Assert.Single(holder.MethodsList);
    }

    [Theory]
    [InlineData("relevant", OwnershipKind.Owned, false, "Linear", null, SubstructuralDiscipline.Linear, false)]
    [InlineData("class, relevant", OwnershipKind.Owned, true, "Class,Owned", "Copied,Class", SubstructuralDiscipline.None, true)]
    [InlineData("relevant, class", OwnershipKind.Unrestricted, false, "Class,Relevant", "Copied,Class", SubstructuralDiscipline.Relevant, false)]
    [InlineData("class", OwnershipKind.Unrestricted, true, "Class", null, SubstructuralDiscipline.None, false)]
    [InlineData("readonly", OwnershipKind.ReadonlyRef, false, "Readonly,Class,Affine", null, SubstructuralDiscipline.Affine, false)]
    [InlineData("class, linear", OwnershipKind.ReadonlyRef, false, "Class,Linear", null, SubstructuralDiscipline.Linear, false)]
    [InlineData("owned", OwnershipKind.Owned, false, "Owned", "Copied", SubstructuralDiscipline.None, true)]
    public void AProjectionEditsItsSlotAndSharesTheOtherBoundsWithTheCopiedSlot(string bounds, OwnershipKind mode, bool undisciplined,
        string slotKinds, string? copiedKinds, SubstructuralDiscipline discipline, bool owned)
    {
        var box = new ClassType("Box<>", "Probe", f.Types, null, Class($"class Box where T : {bounds} {{ }}"))
        {
            ProjectionMode = mode,
            IsUndisciplinedProjection = undisciplined,
        };
        var slot = new TypeParameter("T", 0, box.Scope, box) { ProjectedOwnership = mode };
        box.TypeParametersList.Add(slot);

        new ConcreteTypeBuilder(f.Builder, f.Builder.Resolver).Build(box);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal(slotKinds, string.Join(",", slot.ConstraintsList.Select(constraint => constraint.Kind)));
        Assert.Equal(copiedKinds, box.CopiedSlot is { } copied ? string.Join(",", copied.ConstraintsList.Select(constraint => constraint.Kind)) : null);
        Assert.Equal((discipline, owned), (box.Discipline, box.IsOwned));
    }

    [Theory]
    [InlineData(OwnershipKind.Owned, false, false)]
    [InlineData(OwnershipKind.Owned, true, true)]
    [InlineData(OwnershipKind.Unrestricted, false, true)]
    public void ANestedTypeThatCopiesTheElementIsBuiltOnlyWhereTheHolderCanCopy(OwnershipKind mode, bool undisciplined, bool built)
    {
        var ordinary = HandBuiltModel.Class("Reader<>");
        ordinary.TypeParametersList.Add(new TypeParameter("U", 0, ordinary.Scope, ordinary));
        f.Register(ordinary);
        var declaration = Class("class Rack { class Step { Reader<T> held; } }");
        var rack = new ClassType("Rack<>", "Probe", f.Types, null, declaration) { ProjectionMode = mode, IsUndisciplinedProjection = undisciplined };
        rack.TypeParametersList.Add(new TypeParameter("T", 0, rack.Scope, rack) { ProjectedOwnership = mode });
        var nested = Assert.IsType<NestedBodyTypeMemberMemberDeclarationNode>(Assert.Single(declaration.TypeBody.Members)).NestedBody;
        var step = new ClassType("Step", "Probe", rack.Scope, rack, new BodyTypeTypeDeclarationNode { TypeBody = nested });

        new ConcreteTypeBuilder(f.Builder, f.Builder.Resolver).Build(step);

        Assert.Same(rack.CopiedSlot, Assert.IsType<TypeScope>(step.Scope).Copied);
        Assert.NotNull(rack.CopiedSlot);
        Assert.Equal(built ? 1 : 0, step.FieldsList.Count);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private ClassType Build(BodyTypeTypeDeclarationNode declaration)
    {
        var holder = new ClassType("Holder", "Probe", f.Types, null, declaration);
        new ConcreteTypeBuilder(f.Builder, f.Builder.Resolver).Build(holder);
        return holder;
    }

    private static BodyTypeTypeDeclarationNode Class(string text)
    {
        return Assert.IsType<BodyTypeTypeDeclarationNode>(ParsedSyntax.Parse(text, MistParser.WithPositions.ParseTypeDeclaration));
    }
}