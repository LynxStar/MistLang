using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ProjectionArgumentTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOwnedStructWithMutableStorageProjectsIdenticallyInEitherDeclarationOrder(bool forward)
    {
        var f = new BindingFragments();
        var list = RegisterList(f);
        var engine = HandBuiltModel.OwnedClass("Engine");
        f.Register(engine);
        var handleDeclaration = ParsedSyntax.Parse("owned struct Handle { Engine Value; }", MistParser.WithPositions.ParseTypeDeclaration);
        var handle = new StructType("Handle", "Probe", f.Types, null, handleDeclaration);
        f.Register(handle);
        var holderDeclaration = ParsedSyntax.Parse("class Holder { UserList<Handle> Items; }", MistParser.WithPositions.ParseTypeDeclaration);
        var holder = new ClassType("Holder", "Probe", f.Types, null, holderDeclaration);

        ProgramModelBuilder.BuildMemberSignatures(forward ? [holder, handle] : [handle, holder], [], f.Builder)();

        var closed = Assert.IsType<ConstructedType>(Assert.Single(holder.FieldsList).Type);
        Assert.Same(list.UndisciplinedProjections[OwnershipKind.Owned], closed.Definition);
        Assert.Same(handle, Assert.Single(closed.TypeArguments));
        Assert.Same(engine, Assert.Single(handle.FieldsList).Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(OwnershipKind.Owned)]
    [InlineData(OwnershipKind.Borrowed)]
    [InlineData(OwnershipKind.Frozen)]
    [InlineData(OwnershipKind.ReadonlyRef)]
    public void AnExplicitOwnedBoundOwnsTheClassInEveryStorageMode(OwnershipKind mode)
    {
        var f = new BindingFragments();
        var declaration = ParsedSyntax.Parse("class Box where T : owned { }", MistParser.WithPositions.ParseTypeDeclaration);
        var box = new ClassType("Box<>", "Probe", f.Types, null, declaration) { ProjectionMode = mode };
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box) { ProjectedOwnership = mode });

        new ConcreteTypeBuilder(f.Builder, f.Builder.Resolver).Build(box);

        Assert.True(box.IsOwned);
        Assert.Equal(SubstructuralDiscipline.None, box.Discipline);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("Number", false, OwnershipKind.Unrestricted)]
    [InlineData("Number", true, OwnershipKind.Owned)]
    [InlineData("Engine", true, OwnershipKind.Owned)]
    [InlineData("Engine", false, OwnershipKind.Owned)]
    public void ResolutionAndConstraintCheckingUseTheSameProjection(string name, bool explicitOwner, OwnershipKind expected)
    {
        var f = new BindingFragments();
        var list = RegisterList(f);
        f.Register(HandBuiltModel.OwnedStruct("Number"));
        f.Register(HandBuiltModel.OwnedClass("Engine"));

        var argument = explicitOwner ? $"owned {name}" : name;
        var reference = ParsedSyntax.Parse($"UserList<{argument}>", MistParser.WithPositions.ParseTypeReference);
        var resolved = f.Builder.Resolver.Resolve(reference, f.Types);

        var closed = Assert.IsType<ConstructedType>(resolved);
        Assert.Same(list.UndisciplinedProjections[expected], closed.Definition);
        var recorded = Assert.Single(f.Built.Model.ConstructorConstraintClosures.TypeClosings);
        Assert.Same(closed.Definition, recorded.Definition);
        Assert.Same(Assert.Single(closed.TypeArguments), Assert.Single(recorded.Arguments));
        Assert.Equal(name, closed.TypeArguments[0].Name);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private static ClassType RegisterList(BindingFragments f)
    {
        var list = HandBuiltModel.Class("UserList<>");
        list.TypeParametersList.Add(new TypeParameter("T", 0, list.Scope, list) { ProjectedOwnership = OwnershipKind.Owned });
        list.UndisciplinedProjections.Add(OwnershipKind.Unrestricted, HandBuiltModel.Class("Ordinary<>"));
        list.UndisciplinedProjections.Add(OwnershipKind.Owned, HandBuiltModel.OwnedClass("Owned<>"));
        f.Register(list);
        return list;
    }
}