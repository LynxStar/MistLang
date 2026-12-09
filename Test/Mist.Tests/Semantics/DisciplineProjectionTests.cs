using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class DisciplineProjectionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AForwardedQualificationSelectsTheSameReceiverAsADirectClosing(bool intern)
    {
        var types = new TypeInterner();
        var owned = new ClassType("Box<>", "Demo", new Scope(null), null, null);
        var borrowed = new ClassType("BoxBorrowed<>", "Demo", new Scope(null), null, null) { ProjectionSource = owned };
        owned.BorrowedProjection = borrowed;
        var slot = new TypeParameter("T", 0, owned.Scope, owned) { ProjectedOwnership = OwnershipKind.Owned };
        owned.TypeParametersList.Add(slot);
        borrowed.TypeParametersList.Add(new TypeParameter("T", 0, borrowed.Scope, borrowed) { ProjectedOwnership = OwnershipKind.Borrowed });
        var page = new ClassType("Page", "Demo", new Scope(null), null, null);
        var loan = types.GetOrCreateQualifiedType(page, OwnershipKind.Borrowed);
        var open = new ConstructedType(owned, [slot]);
        var carried = TypeSubstitution.Empty.With(slot, loan).Apply(open, intern ? types : null);
        var direct = types.GetOrCreateConstructedType(owned, [loan]);

        Assert.Same(borrowed, direct.Definition);
        Assert.Same(page, Assert.Single(direct.TypeArguments));
        Assert.True(TypeIdentity.Same(direct, carried));
        Assert.False(TypeIdentity.Same(direct, types.GetOrCreateConstructedType(owned, [page])));
        Assert.Equal("Box<borrowed Page>", TypeDisplay.Mist(carried));
    }
}