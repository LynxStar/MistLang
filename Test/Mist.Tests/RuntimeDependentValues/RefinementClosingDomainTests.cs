using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "1")]
public sealed class RefinementClosingDomainTests
{
    private readonly HandBuiltRefinements types = new();
    private readonly TypeParameter slot = new("N", 0, new Scope(null), null) { IsDependent = true };

    [Fact]
    public void ARefinementNameClosesTheSlotAfterItsDomainIsCompleted()
    {
        var domain = types.Refine(types.Int, ComparisonKind.GreaterThanOrEqual, 0L, "Nonnegative");
        var range = types.Between(domain, 5L, 10L, "Small");

        var argument = RefinementClosings.Argument(range, slot, types.Built.Interner, parameter =>
        {
            Assert.Same(slot, parameter);
            parameter.Domain = domain;
        });

        Assert.NotNull(argument);
        Assert.Same(range, argument.Refinement);
        Assert.Same(domain, argument.Contract);
        Assert.Same(argument, RefinementClosings.Argument(range, slot, types.Built.Interner, _ => Assert.Fail("Domain already resolved.")));
    }

    [Fact]
    public void APlainTypeDoesNotRequestDomainCompletion()
    {
        var argument = RefinementClosings.Argument(types.Int, slot, types.Built.Interner, _ => Assert.Fail("Argument is a plain type."));

        Assert.Null(argument);
    }

    [Fact]
    public void AnUnresolvedDomainCannotCloseTheSlot()
    {
        var range = types.Between(types.Int, 5L, 10L, "Small");
        var argument = RefinementClosings.Argument(range, slot, types.Built.Interner, parameter => Assert.Same(slot, parameter));

        Assert.Null(argument);
    }
}