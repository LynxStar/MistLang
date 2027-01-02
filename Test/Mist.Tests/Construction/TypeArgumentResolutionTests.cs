using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class TypeArgumentResolutionTests
{
    private readonly RecordedArguments entities = new();

    [Theory]
    [InlineData("type type", "<Plain, Other>", "Plain refinement:Plain:0 Other refinement:Other:1", "Plain Other")]
    [InlineData("type", "<Plain, Other, Last>", "Plain refinement:Plain:0 Other Last", "Plain Other Last")]
    [InlineData("type type", "<Plain>", "Plain refinement:Plain:0", "Plain")]
    [InlineData("type value", "<Plain, Bounded>", "Plain refinement:Plain:0 value:1 Bounded refinement:Bounded:1", "Plain Refinement")]
    [InlineData("type value", "<Plain, 5>", "Plain refinement:Plain:0 value:1 signed:5 refinement:signed:5:1", "Plain signed:5")]
    [InlineData("value:Known type", "<Plain, Other>", "value:0 Other refinement:Other:1", "Known Other")]
    [InlineData("value-pack", "<Plain>", "Plain refinement:Plain:0", "Plain")]
    [InlineData("pack value", "<Plain, Other, Last>", "Plain Other value:1 Last refinement:Last:1", "Plain Other Last")]
    [InlineData("value:Known pack", "<Plain, Other>", "value:0 Other", "Known Other")]
    public void EachArgumentIsReadForTheSlotItFillsInTheOrderWritten(string slots, string written, string log, string expected)
    {
        var arguments = TypeArgumentResolution.Resolve(RecordedArguments.Written(written), Slots(slots), isArray: false, entities);

        Assert.Equal(log, string.Join(" ", entities.Log));
        Assert.Equal(expected.Split(' ').Select(entities.Named), arguments);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WithoutDeclaredSlotsEveryArgumentIsOnlyResolved(bool judged)
    {
        var written = RecordedArguments.Written("<Plain, Ts..., 7>");

        var arguments = judged
            ? TypeArgumentResolution.ResolveJudgingSpreads(written, null, isArray: false, entities)
            : TypeArgumentResolution.Resolve(written, null, isArray: false, entities);

        Assert.Equal("Plain Ts signed:7", string.Join(" ", entities.Log));
        Assert.Equal([entities.Named("Plain"), entities.Named("Ts"), entities.Named("signed:7")], arguments);
    }

    [Theory]
    [InlineData("type type", true, "<View, Plain>", "View Plain")]
    [InlineData("type type", true, "<Plain, View>", "Plain error")]
    [InlineData("type type", false, "<View, Plain>", "error Plain")]
    [InlineData("type", true, "<owned Owner>", "Owner")]
    [InlineData("projected", true, "<owned Owner>", "Owned(Owner)")]
    [InlineData("type projected", false, "<Plain, owned Owner>", "Plain Owned(Owner)")]
    [InlineData(null, true, "<View, View>", "View error")]
    public void OnlyAnArrayElementAndAProjectedSlotStoreAQualifiedArgument(string? slots, bool isArray, string written, string expected)
    {
        var arguments = TypeArgumentResolution.Resolve(
            RecordedArguments.Written(written), slots is null ? null : Slots(slots), isArray, entities);

        Assert.Equal(expected.Split(' ').Select(name => name == "error" ? ErrorType.Instance : entities.Named(name)), arguments);
    }

    [Theory]
    [InlineData("type type", "<Ts..., Plain>", "0")]
    [InlineData("type type", "<Plain, Ts...>", "1")]
    [InlineData("type type", "<Ts..., Ts...>", "0 1")]
    [InlineData("type pack", "<Ts..., Plain, Ts...>", "0")]
    [InlineData("pack type", "<Ts..., Plain, Ts...>", "2")]
    [InlineData("pack", "<Ts..., Ts...>", "")]
    [InlineData("type", "<Plain, Ts...>", "1")]
    public void ASpreadIsReplacedOnlyWhereNoPackSlotTakesIt(string slots, string written, string refused)
    {
        var syntax = RecordedArguments.Written(written);
        TypeArgumentNode[] nodes = [syntax.TypeArgument, .. syntax.TypeArguments];
        var positions = refused.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();

        var arguments = TypeArgumentResolution.ResolveJudgingSpreads(syntax, Slots(slots), isArray: false, entities);

        Assert.Equal(positions, Enumerable.Range(0, arguments.Count).Where(position => arguments[position] is ErrorType));
        Assert.Equal(
            positions.Select(position => Assert.IsType<TypeReferenceTypeArgumentTypeArgumentNode>(nodes[position]).Type.First), entities.Refused);
        Assert.All(positions, _ => Assert.Contains("refuse-spread:Ts", entities.Log));
    }

    [Fact]
    public void AListReadForAMethodKeepsTheSpreadItsSlotsRefuse()
    {
        var arguments = TypeArgumentResolution.Resolve(RecordedArguments.Written("<Ts...>"), Slots("type"), isArray: false, entities);

        Assert.Same(entities.Named("Ts"), Assert.Single(arguments));
        Assert.Empty(entities.Refused);
    }

    [Fact]
    public void ASpreadThatIsNoTypeReferenceIsRefusedAtTheWholeArgument()
    {
        entities.LiftedTrue = entities.Named("Ts");
        var syntax = RecordedArguments.Written("<true>");

        var arguments = TypeArgumentResolution.ResolveJudgingSpreads(syntax, Slots("type"), isArray: false, entities);

        Assert.Same(ErrorType.Instance, Assert.Single(arguments));
        Assert.Same(syntax.TypeArgument, Assert.Single(entities.Refused));
    }

    [Fact]
    public void AnArgumentOfNoKnownFormIsRefusedAndTheNextOneStillResolves()
    {
        var syntax = new TypeArgumentListNode { TypeArgument = null!, TypeArguments = RecordedArguments.Written("<Plain, Other>").TypeArguments };

        var arguments = TypeArgumentResolution.Resolve(syntax, null, isArray: false, entities);

        Assert.Equal([ErrorType.Instance, entities.Named("Other")], arguments);
        Assert.Equal(["refuse-form", "Other"], entities.Log);
    }

    [Fact]
    public void OnlyTheSelectedAssemblyDecidesWhatAWrittenArgumentIs()
    {
        var target = GetType().Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(ScopeResolver).Assembly;
        Type[] decisions =
        [
            typeof(TypeArgumentResolution), typeof(ITypeArgumentEntities), typeof(StorageArguments), typeof(IStorageArgumentEntities), typeof(StoragePosition),
            typeof(IArgumentTypes), typeof(LiftedArguments), typeof(ILiftedArgumentEntities), typeof(ProjectionStorage), typeof(IProjectionStorage),
        ];

        Assert.All(decisions, type => Assert.Equal(target, type.Assembly.GetName().Name));
        Assert.All(decisions, type => Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null));
    }

    private List<ITypeParameter> Slots(string kinds)
    {
        var slots = new List<ITypeParameter>();
        foreach(var kind in kinds.Split(' '))
        {
            var ordinal = slots.Count;
            var parts = kind.Split(':');
            if(parts.Length > 1)
            {
                entities.SlotValues.Add($"{ordinal}", parts[1]);
            }

            slots.Add(new TypeParameter($"{ordinal}", ordinal, new Scope(null), null)
            {
                IsDependent = parts[0].StartsWith("value", StringComparison.Ordinal),
                PackKind = parts[0] == "pack" ? TypePackKind.Unbracketed : parts[0] == "value-pack" ? TypePackKind.Bracketed : TypePackKind.None,
                ProjectedOwnership = parts[0] == "projected" ? OwnershipKind.Owned : null,
            });
        }

        return slots;
    }
}