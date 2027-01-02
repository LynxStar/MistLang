using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class TypeAliasConstructionTests
{
    private readonly Entities entities = new();

    [Theory]
    [InlineData("Plain", 0)]
    [InlineData("Box<Plain>", 0)]
    [InlineData("Outer<Plain>.Inner", 0)]
    [InlineData("(Plain)", 1)]
    [InlineData("((Outer<Plain>.Inner))", 2)]
    public void ALoneNamedTypeIsTheSubstitutionTargetInsideAnyParentheses(string target, int wrappers)
    {
        var written = Declare(target).DeclarationNode.Type;
        var expected = written.First.Type;
        for(var i = 0; i < wrappers; i++)
        {
            expected = Assert.IsType<ParenthesizedTypeRefSingleTypeRefNode>(expected).Inner.First;
        }

        Assert.Same(expected, TypeAliasConstruction.SubstitutionTarget(written));
    }

    [Theory]
    [InlineData("int")]
    [InlineData("Plain[]")]
    [InlineData("Plain?")]
    [InlineData("Outer<Plain>.Inner[]")]
    [InlineData("Outer<Plain>.Inner?")]
    [InlineData("(Plain)[]")]
    [InlineData("(Plain)?")]
    [InlineData("(Plain[])")]
    [InlineData("(Plain | Other)")]
    [InlineData("Plain | Other")]
    [InlineData("Plain > 1")]
    [InlineData("(Plain, Other)")]
    public void AnythingBesideTheNameLeavesNoSubstitutionTarget(string target)
    {
        Assert.Null(TypeAliasConstruction.SubstitutionTarget(Declare(target).DeclarationNode.Type));
    }

    [Theory]
    [InlineData("Plain", "modifiers constraints bind:Plain resolve:0 complete:0")]
    [InlineData("Plain > 1", "modifiers constraints bind:- resolve:0 refine:0 complete:refined0")]
    [InlineData("Plain | Other | Last", "modifiers constraints bind:- resolve:0 resolve:1 resolve:2 unite:0,1,2 complete:union")]
    [InlineData("Plain > 1 | Other | Last > 2",
        "modifiers constraints bind:- resolve:0 refine:0 resolve:1 resolve:2 refine:2 unite:refined0,1,refined2 complete:union")]
    public void ModifiersAndConstraintsPrecedeTheTargetAndConstituentsKeepTheirOrder(string target, string expected)
    {
        new TypeAliasConstruction(entities).Build(Declare(target));

        Assert.Equal(expected, string.Join(" ", entities.Log));
    }

    [Theory]
    [InlineData("Plain > 1", 0, "resolve:0 failed refine:0")]
    [InlineData("Plain | Other | Last", 0, "resolve:0 failed resolve:1 resolve:2")]
    [InlineData("Plain | Other | Last", 2, "resolve:0 resolve:1 resolve:2 failed")]
    public void AFailedConstituentFailsTheAliasAndTheRestStillResolves(string target, int failing, string expected)
    {
        entities.Failing = failing;
        var alias = Declare(target);

        new TypeAliasConstruction(entities).Build(alias);

        Assert.Contains(expected, string.Join(" ", entities.Log));
        Assert.True(alias.IsFailed);
        Assert.NotNull(alias.AliasedType);
    }

    [Fact]
    public void ACompletedAliasBeginsNoWork()
    {
        var alias = Declare("Plain");
        alias.AliasedType = HandBuiltModel.Class("Done");

        Assert.False(new TypeAliasConstruction(entities).Begin(alias));
        Assert.Empty(entities.Log);
    }

    [Fact]
    public void OnlyTheAliasBeingBuiltIsACycle()
    {
        var construction = new TypeAliasConstruction(entities);
        var alias = Declare("Plain");
        var other = Declare("Other");

        Assert.True(construction.Begin(alias));
        Assert.True(construction.Begin(other));
        Assert.Empty(entities.Log);
        Assert.False(construction.Begin(alias));
        Assert.False(construction.Begin(alias));

        Assert.Equal(["cycle", "complete:error", "failed"], entities.Log);
        Assert.Null(other.AliasedType);
        Assert.False(other.IsFailed);
    }

    [Fact]
    public void AnEndedAliasWithoutATargetCanBeginAgain()
    {
        var construction = new TypeAliasConstruction(entities);
        var alias = Declare("Plain");
        var outer = Declare("Other");
        Assert.True(construction.Begin(outer));
        Assert.True(construction.Begin(alias));

        construction.End(alias);

        Assert.True(construction.Begin(alias));
        Assert.Empty(entities.Log);
        Assert.False(construction.Begin(outer));
    }

    [Fact]
    public void ACycleMetWhileResolvingKeepsItsErrorWhenTheOuterCallResumes()
    {
        var construction = new TypeAliasConstruction(entities);
        var alias = Declare("Plain");
        entities.Resolving = () => Assert.False(construction.Begin(alias));
        Assert.True(construction.Begin(alias));

        construction.Build(alias);

        Assert.Equal("modifiers constraints bind:Plain resolve:0 cycle complete:error failed", string.Join(" ", entities.Log));
        Assert.Same(ErrorType.Instance, alias.AliasedType);
    }

    [Fact]
    public void OnlyTheSelectedAssemblyDecidesHowAnAliasIsBuiltAndExpanded()
    {
        var target = GetType().Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(TypeAliasBuilder).Assembly;
        Type[] decisions = [typeof(TypeAliasConstruction), typeof(ITypeAliasEntities), typeof(AliasExpansion), typeof(IAliasExpansionClosing)];

        Assert.All(decisions, type => Assert.Equal(target, type.Assembly.GetName().Name));
        Assert.All(decisions, type => Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null));
    }

    private static TypeAlias Declare(string target)
    {
        var declaration = ParsedSyntax.Parse($"type Probe = {target};", MistParser.WithPositions.ParseTypeAliasDeclaration);
        return new TypeAlias("Probe", "Tests", null, null, declaration);
    }

    private sealed class Entities : ITypeAliasEntities
    {
        private int resolved;

        public List<string> Log { get; } = [];

        public int? Failing { get; set; }

        public Action? Resolving { get; set; }

        public TypeAliasDeclarationNode Declaration(ITypeAlias alias)
        {
            return ((TypeAlias)alias).DeclarationNode;
        }

        public IMistType FailureType()
        {
            return ErrorType.Instance;
        }

        public void ReportCycle(ITypeAlias alias)
        {
            Log.Add("cycle");
        }

        public void Complete(ITypeAlias alias, IMistType target)
        {
            Log.Add(target is ErrorType ? "complete:error" : $"complete:{target.Name}");
            ((TypeAlias)alias).AliasedType = target;
        }

        public void MarkFailed(ITypeAlias alias)
        {
            Log.Add("failed");
            ((TypeAlias)alias).IsFailed = true;
        }

        public void ResolveModifiers(ITypeAlias alias)
        {
            Log.Add("modifiers");
        }

        public void ResolveConstraints(ITypeAlias alias)
        {
            Log.Add("constraints");
        }

        public IMistType BindTarget(ITypeAlias alias, SingleTypeRefNode? target, Func<IMistType> resolve)
        {
            Log.Add(target is null ? "bind:-" : "bind:Plain");
            return resolve();
        }

        public TypeResolution Resolve(ITypeAlias alias, SingleTypeRefNode written)
        {
            var type = HandBuiltModel.Class($"{resolved}");
            Log.Add($"resolve:{resolved}");
            Resolving?.Invoke();
            return new TypeResolution(type, resolved++ == Failing);
        }

        public IMistType Refine(ITypeAlias alias, IMistType baseType, RefinementPredicateNode refinement)
        {
            Log.Add($"refine:{baseType.Name}");
            return HandBuiltModel.Class($"refined{baseType.Name}");
        }

        public IMistType Unite(ITypeAlias alias, IReadOnlyList<IMistType> constituents, RefinableTypeExpressionNode written)
        {
            Assert.Same(((TypeAlias)alias).DeclarationNode.Type, written);
            Log.Add($"unite:{string.Join(",", constituents.Select(type => type.Name))}");
            return HandBuiltModel.Class("union");
        }
    }
}