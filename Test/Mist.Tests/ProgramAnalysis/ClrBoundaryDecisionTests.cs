using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 11's decisions over types and declarations: what never crosses into .NET, what .NET may
/// give back as owned, and what a Mist member .NET calls back may not take.
/// </summary>
[Trait("Tier", "1")]
public sealed class ClrBoundaryDecisionTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("a linear value", true)]
    [InlineData("a union holding a linear value", true)]
    [InlineData("a value task", true)]
    [InlineData("a relevant value", true)]
    [InlineData("an affine value", false)]
    [InlineData("an owned value with no discipline", false)]
    [InlineData("a type parameter constrained linear", true)]
    [InlineData("a type parameter constrained relevant", true)]
    [InlineData("a type parameter constrained affine", false)]
    [InlineData("a tuple holding a linear value", true)]
    public void OnlyALinearOrRelevantValueIsAnObligationDotNetWouldDrop(string value, bool obligation)
    {
        var relevant = OwnedSlotFragments.Class("Lease", new MemberModifiers { IsOwned = true, Discipline = SubstructuralDiscipline.Relevant });
        _ = OwnedSlotFragments.Hold(relevant, "Id", f.Int32);
        var type = value switch
        {
            "a linear value" => f.Ticket,
            "a union holding a linear value" => f.Model.Interner.GetOrCreateUnionType([f.Ticket, f.Model.Type("String")]),
            "a value task" => f.Model.Interner.GetOrCreateConstructedType(Task("ValueTask<>", SubstructuralDiscipline.Linear), [f.Int32]),
            "a relevant value" => relevant,
            "an affine value" => f.Pass,
            "a type parameter constrained linear" => Constrained(TypeParameterConstraintKind.Linear),
            "a type parameter constrained relevant" => Constrained(TypeParameterConstraintKind.Relevant),
            "a type parameter constrained affine" => Constrained(TypeParameterConstraintKind.Affine),
            "a tuple holding a linear value" => OwnedSlotFragments.Tuple(f.Int32, f.Ticket),
            _ => f.Engine,
        };

        Assert.Equal(obligation, ClrBoundary.Obligation(type));
    }

    [Theory]
    [InlineData("a value task of a copyable result", true)]
    [InlineData("an owned value", false)]
    [InlineData("a copyable value", false)]
    public void OnlyAFreshDotNetTaskIsAnOwnedResult(string result, bool owns)
    {
        var valueTask = Task("ValueTask<>", SubstructuralDiscipline.Linear);
        IMistType type = result switch
        {
            "a value task of a copyable result" => f.Model.Interner.GetOrCreateConstructedType(valueTask, [f.Int32]),
            "an owned value" => f.Engine,
            _ => f.Int32,
        };

        Assert.Equal(owns, ClrBoundary.OwnsResult(Projected("Fetch", type), type, f.Clones()));
    }

    [Theory]
    [InlineData("takes this owned", true)]
    [InlineData("takes an owned value owned", true)]
    [InlineData("takes an owned value borrowed ref", true)]
    [InlineData("borrows this beside an owned parameter", true)]
    [InlineData("borrows an owned parameter beside another", true)]
    [InlineData("borrows its one owned value", false)]
    [InlineData("reads this frozen beside a frozen owned parameter", false)]
    [InlineData("takes only copyable values", false)]
    public void ADotNetCallbackTakesNoTierDotNetCannotGive(string filler, bool fault)
    {
        var frozen = new ParameterModifier(false, false, OwnershipKind.Frozen);
        var borrowed = new ParameterModifier(false, false, OwnershipKind.Borrowed);
        var (level, parameters) = filler switch
        {
            "takes this owned" => (ThisTier.Owned, Array.Empty<Parameter>()),
            "takes an owned value owned" => (ThisTier.ReadonlyRef, [new Parameter("other", f.Engine, new ParameterModifier(false, false, OwnershipKind.Owned))]),
            "takes an owned value borrowed ref" => (ThisTier.ReadonlyRef, [new Parameter("other", f.Engine, new ParameterModifier(false, true, OwnershipKind.Borrowed))]),
            "borrows this beside an owned parameter" => (ThisTier.Borrowed, [new Parameter("other", f.Engine, frozen)]),
            "borrows an owned parameter beside another" => (ThisTier.ReadonlyRef, [new Parameter("left", f.Engine, borrowed), new Parameter("right", f.Engine, frozen)]),
            "borrows its one owned value" => (ThisTier.Borrowed, []),
            "reads this frozen beside a frozen owned parameter" => (ThisTier.Frozen, [new Parameter("other", f.Engine, frozen)]),
            _ => (ThisTier.ReadonlyRef, [new Parameter("n", f.Int32)]),
        };
        var method = new Method("CompareTo", f.Int32, [.. parameters], default) { DeclaringType = f.Engine };

        Assert.Equal(fault, ClrBoundary.CallbackFault(method, f.Engine, level, f.Clones()) is not null);
    }

    private static TypeParameter Constrained(TypeParameterConstraintKind kind)
    {
        var host = HandBuiltModel.Class("Pass<>");
        var parameter = DeclarationFragments.Parameter(host, host.Scope, "T");
        parameter.ConstraintsList.Add(new KeywordConstraint(kind));
        return parameter;
    }

    private ClassType Task(string name, SubstructuralDiscipline discipline)
    {
        var task = f.Model.Type(name);
        task.Modifiers = new MemberModifiers { IsIntrinsic = true, Discipline = discipline };
        return task;
    }

    private static Method Projected(string name, IMistType returns)
    {
        var host = HandBuiltModel.Class("Api");
        return new Method(name, returns, [], new MemberModifiers { IsClrProjected = true }) { DeclaringType = host };
    }
}