using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ConditionedMemberClosingTests
{
    private readonly TypeInterner interner = new();
    private readonly ClassType keep = HandBuiltModel.Class("Keep<>");
    private readonly ClassType box = HandBuiltModel.Class("Box<>");
    private readonly StructType number = HandBuiltModel.Struct("Int32");
    private readonly ClassType text = HandBuiltModel.Class("String");
    private readonly List<ClosingUse> uses = [];

    public ConditionedMemberClosingTests()
    {
        _ = DeclarationFragments.Parameter(keep, keep.Scope, "K");
        var item = DeclarationFragments.Parameter(box, box.Scope, "T");
        var condition = Struct(new TypeParameter("T", 0, box.Scope, box) { EnclosingParameter = item });
        var check = DeclarationFragments.Method(box, "Check", number);
        check.EnclosingConditions.Add(condition);
        var body = new BodyScope(check.Scope!);
        uses.Add(new TypeUse(Closing(keep, condition), HandBuiltModel.Node(20), body));
        uses.Add(new TypeUse(interner.GetOrCreateUnionType([Closing(keep, condition), number]), HandBuiltModel.Node(21), body));
    }

    [Fact]
    public void AMembersUsesAreClosedOnlyWhereItsConditionHolds()
    {
        var reached = Reach(Closing(box, number), Closing(box, text));

        Assert.Contains(Closing(keep, number), reached);
        Assert.Contains(reached, type => type is UnionType);
        AssertNeverClosedOver(text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOpenArgumentClosesTheMemberOnlyIfItProvesTheCondition(bool proves)
    {
        var holder = HandBuiltModel.Class("Holder<>");
        var argument = DeclarationFragments.Parameter(holder, holder.Scope, "A");
        if(proves)
        {
            _ = Struct(argument);
        }

        uses.Add(new TypeUse(Closing(box, argument), HandBuiltModel.Node(30), holder.Scope));

        var reached = Reach(Closing(holder, number), Closing(holder, text));

        Assert.Contains(Closing(keep, number), reached);
        Assert.Equal(proves, Reach(Closing(box, argument), holder.Scope).OfType<ConstructedType>()
            .Any(type => ReferenceEquals(type.Definition, keep) && ReferenceEquals(type.TypeArguments[0], argument)));
        AssertNeverClosedOver(text);
    }

    [Fact]
    public void AFormWrittenOnTheWayToAClosingIsNotAddedToTheProgramsTypes()
    {
        var holder = HandBuiltModel.Class("Holder<>");
        var argument = DeclarationFragments.Parameter(holder, holder.Scope, "A");
        uses.Add(new TypeUse(Closing(box, argument), HandBuiltModel.Node(30), holder.Scope));

        Assert.Contains(Closing(keep, number), Reach(Closing(holder, number)));

        AssertNeverClosedOver(argument);
    }

    [Fact]
    public void AFormLeftOpenBehindASeedIsReachedButNotAddedToTheProgramsTypes()
    {
        var holder = HandBuiltModel.Class("Holder<>");
        var argument = Struct(DeclarationFragments.Parameter(holder, holder.Scope, "A"));

        var reached = Reach(Closing(box, argument), holder.Scope);

        Assert.Contains(reached, type => type is ConstructedType { TypeArguments: [var closing] } kept && ReferenceEquals(kept.Definition, keep) && ReferenceEquals(closing, argument));
        AssertNeverClosedOver(argument);
    }

    private void AssertNeverClosedOver(IMistType argument)
    {
        Assert.DoesNotContain(interner.ConstructedTypes, type => ReferenceEquals(type.Definition, keep) && ReferenceEquals(type.TypeArguments[0], argument));
    }

    private List<IMistType> Reach(params ConstructedType[] seeds)
    {
        return Reach(seeds, null);
    }

    private List<IMistType> Reach(ConstructedType seed, Scope boundIn)
    {
        return Reach([seed], boundIn);
    }

    private List<IMistType> Reach(IEnumerable<ConstructedType> seeds, Scope? boundIn)
    {
        return [.. new DeclarationClosings(CloneDerivation.Empty, new ClosingDependencies(uses), interner)
            .Reach(seeds.Select((seed, index) => new TypeUse(seed, HandBuiltModel.Node(index), boundIn))).Select(use => use.Type)];
    }

    private ConstructedType Closing(ClassType definition, IMistType argument)
    {
        return interner.GetOrCreateConstructedType(definition, [argument]);
    }

    private static TypeParameter Struct(TypeParameter parameter)
    {
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Struct));
        return parameter;
    }
}