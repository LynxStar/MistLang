using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class AbstractInheritanceRootTests
{
    [Fact]
    public void UnresolvedRoot_DoesNotHideTheFollowingAbstractOrItsClosedBase()
    {
        var parent = new AbstractType("IParent<>", "Test", null, null, null);
        var parentParameter = new TypeParameter("T", 0, parent.Scope, parent);
        parent.TypeParametersList.Add(parentParameter);

        var child = new AbstractType("IChild<>", "Test", null, null, null);
        var childParameter = new TypeParameter("U", 0, child.Scope, child);
        child.TypeParametersList.Add(childParameter);
        child.BaseAbstractTypes.Add(new ConstructedType(parent, [childParameter]));

        var argument = new StructType("Int32", "System", null, null, null);
        var closedChild = new ConstructedType(child, [argument]);

        var reached = AbstractInheritance.Reached([ErrorType.Instance, closedChild], interner: null).ToList();

        Assert.Collection(reached,
            root =>
            {
                Assert.Same(child, root.Definition);
                Assert.Same(closedChild, root.Type);
            },
            inherited =>
            {
                Assert.Same(parent, inherited.Definition);
                var closed = Assert.IsType<ConstructedType>(inherited.Type);
                Assert.Same(parent, closed.Definition);
                Assert.Same(argument, Assert.Single(closed.TypeArguments));
            });
    }
}