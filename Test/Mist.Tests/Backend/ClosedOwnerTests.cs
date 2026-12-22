using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class ClosedOwnerTests
{
    private readonly ClassType integer = HandBuiltModel.Class("Int32");
    private readonly ClassType outer = HandBuiltModel.Class("Outer");
    private readonly ConstructedType closedOuter;

    public ClosedOwnerTests()
    {
        outer.TypeParametersList.Add(new TypeParameter("T", 0, outer.Scope, outer));
        closedOuter = new ConstructedType(outer, [integer]);
    }

    [Fact]
    public void ANonGenericTypeNestedInAGeneric_IsClosedByTheReceiversEnclosingConstruction()
    {
        var own = Nested("Own");
        var receiver = new ConstructedType(own, [], closedOuter);

        Assert.Same(receiver, UnsafeReach.ClosedOwner(own, receiver));
    }

    [Fact]
    public void AnInheritedNonGenericTypeNestedInAGeneric_IsClosedThroughTheReceiversBase()
    {
        var shared = Nested("Shared");
        var own = Nested("Own", new ConstructedType(shared, [], new ConstructedType(outer, [.. outer.TypeParametersList])));

        var owner = Assert.IsType<ConstructedType>(UnsafeReach.ClosedOwner(shared, new ConstructedType(own, [], closedOuter)));

        Assert.Same(shared, owner.Definition);
        Assert.Same(integer, Assert.Single(owner.Enclosing!.TypeArguments));
    }

    [Fact]
    public void ANestedTypeWithNoGenericAroundIt_IsItsOwnOwner()
    {
        var own = new ClassType("Own", "Probe", new Scope(null), HandBuiltModel.Class("Plain"), null);

        Assert.Same(own, UnsafeReach.ClosedOwner(own, own));
    }

    private ClassType Nested(string name, MistType? baseType = null)
    {
        return new ClassType(name, "Probe", new Scope(null), outer, null) { BaseType = baseType };
    }
}