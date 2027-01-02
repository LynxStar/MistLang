using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class CopyingMemberTests
{
    private readonly BindingFragments f = new();
    private readonly ClassType ordinary = new("Reader<>", "Probe", new Scope(null), null, null);
    private readonly ClassType admitting = new("Keeper<>", "Probe", new Scope(null), null, null);

    public CopyingMemberTests()
    {
        ordinary.TypeParametersList.Add(new TypeParameter("U", 0, ordinary.Scope, ordinary));
        var held = new TypeParameter("U", 0, admitting.Scope, admitting);
        held.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        admitting.TypeParametersList.Add(held);
        foreach(var definition in new[] { ordinary, admitting })
        {
            f.Types.DeclareTopLevelType(definition.Name, definition);
        }
    }

    [Theory]
    [InlineData("a parameter closing an ordinary generic", true)]
    [InlineData("a parameter closing a generic that admits an owned element", false)]
    [InlineData("a parameter of the element", false)]
    [InlineData("an ordinary array result", true)]
    [InlineData("an owned array result", false)]
    [InlineData("a call to a copying method", true)]
    [InlineData("a call to another method", false)]
    [InlineData("an ordinary closing under its own condition", false)]
    public void AMemberNeedsACopyOnlyWhereItUsesTheElementAsAnOrdinaryValue(string shape, bool expected)
    {
        var written = shape switch
        {
            "a parameter closing an ordinary generic" => "public Int32 Probed(Reader<T> given) { }",
            "a parameter closing a generic that admits an owned element" => "public Int32 Probed(Keeper<T> given) { }",
            "an ordinary closing under its own condition" => "public Int32 Probed(Reader<T> given) where T: owned { }",
            "a parameter of the element" => "public Int32 Probed(T given) { }",
            "an ordinary array result" => "public T[] Probed() { }",
            "an owned array result" => "public T[] Probed() { }",
            "a call to a copying method" => "public Int32 Probed() { Copying(given); }",
            _ => "public Int32 Probed() { Plain(); }",
        };
        var holder = Holder(OwnershipKind.Unrestricted, false, $$"""
            class Rack {
                {{written}}
                public Int32 Copying(Reader<T> given) { }
                public Int32 Plain() { }
            }
            """);
        var member = Assert.IsType<MethodMemberMemberDeclarationNode>(((BodyTypeTypeDeclarationNode)holder.DeclarationNode!).TypeBody.Members[0]).Method;

        if(shape == "an owned array result")
        {
            // Modifier* consumes a leading owned before the parser reaches ReturnOwnership.
            member.ReturnOwnership = ParsedSyntax.Parse("owned", MistParser.WithPositions.ParseOwnershipSpecifier);
        }

        Assert.Equal(expected, CopyingMembers.NeedsCopy(holder, member, f.Builder.Resolver));
    }

    [Theory]
    [InlineData(OwnershipKind.Unrestricted, false, nameof(CopyAccess.Always))]
    [InlineData(OwnershipKind.Owned, true, nameof(CopyAccess.WhereCopied))]
    [InlineData(OwnershipKind.Owned, false, nameof(CopyAccess.Never))]
    [InlineData(OwnershipKind.Borrowed, false, nameof(CopyAccess.Never))]
    [InlineData(OwnershipKind.Frozen, false, nameof(CopyAccess.Never))]
    public void AProjectionOffersACopyingMethodAsItsElementAllows(OwnershipKind mode, bool undisciplined, string expected)
    {
        var holder = Holder(mode, undisciplined, "class Rack { public Int32 Copying(Reader<T> given) { } }");
        var copying = Assert.IsType<MethodMemberMemberDeclarationNode>(Assert.Single(((BodyTypeTypeDeclarationNode)holder.DeclarationNode!).TypeBody.Members)).Method;

        Resolve(copying, holder);

        Assert.Equal(expected, CopyingMembers.Access(holder, copying, f.Builder.Resolver).ToString());
        if(expected == nameof(CopyAccess.Never))
        {
            Assert.Empty(holder.MethodsList);
            return;
        }

        var method = Assert.Single(holder.MethodsList);
        var closed = Assert.IsType<ConstructedType>(Assert.Single(method.ParametersList).Type);
        if(expected == nameof(CopyAccess.Always))
        {
            Assert.Empty(method.EnclosingConditions);
            Assert.Same(holder.DisciplineSlot, Assert.Single(closed.TypeArguments));
        }
        else
        {
            Assert.Same(holder.CopiedSlot, Assert.Single(method.EnclosingConditions));
            Assert.Same(holder.CopiedSlot, Assert.Single(closed.TypeArguments));
        }

        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("int", true)]
    [InlineData("owned class", false)]
    [InlineData("linear class", false)]
    public void AnOwnedProjectionConformsOnlyWhereItsElementCanBeCopied(string element, bool expected)
    {
        var shapes = new OwnedTypeArgumentShapes();
        var holder = Holder(OwnershipKind.Owned, true, "class Rack { }");
        var copied = CopyingMembers.CopiedSlot(holder);
        var argument = element switch
        {
            "int" => shapes.Int32,
            "owned class" => (IMistType)shapes.Engine,
            _ => shapes.Token,
        };
        var closing = TypeSubstitution.ForParameters([holder.DisciplineSlot!], [argument]);

        Assert.Equal(expected, CopyingMembers.Conforms(holder, new ConstructedType(ordinary, [copied]), closing));
        Assert.True(CopyingMembers.Conforms(holder, new ConstructedType(ordinary, [holder.DisciplineSlot!]), closing));
    }

    [Theory]
    [InlineData("int", true)]
    [InlineData("owned class", false)]
    public void AConditionallyCopiedSequenceGivesItsElementOnlyWhereItConforms(string element, bool expected)
    {
        var shapes = new OwnedTypeArgumentShapes();
        var holder = Holder(OwnershipKind.Owned, true, "class Rack { }");
        IMistType argument = element == "int" ? shapes.Int32 : shapes.Engine;
        holder.BaseAbstractTypes.Add(new ConstructedType(new AbstractType("IEnumerable<>", "Standard", null, null, null), [CopyingMembers.CopiedSlot(holder)]));

        Assert.Same(expected ? argument : null, EnumerableElement.Of(new ConstructedType(holder, [argument])));
    }

    private void Resolve(MethodDeclarationNode declaration, ClassType host)
    {
        var resolver = f.Builder.Resolver;
        var parameters = new ParameterBuilder(resolver, f.Builder.Attributes, f.Diagnostics);
        new MethodBuilder(f.Builder, resolver, new DelegateResolver(f.Builder, parameters, resolver), new ConstraintResolver(f.Builder, resolver)).Resolve(declaration, host);
    }

    private ClassType Holder(OwnershipKind mode, bool undisciplined, string text)
    {
        var declaration = Assert.IsType<BodyTypeTypeDeclarationNode>(ParsedSyntax.Parse(text, MistParser.WithPositions.ParseTypeDeclaration));
        var holder = new ClassType("Rack<>", "Probe", f.Types, null, declaration)
        { ProjectionMode = mode, IsUndisciplinedProjection = undisciplined };
        holder.TypeParametersList.Add(new TypeParameter("T", 0, holder.Scope, holder) { ProjectedOwnership = mode });
        return holder;
    }
}