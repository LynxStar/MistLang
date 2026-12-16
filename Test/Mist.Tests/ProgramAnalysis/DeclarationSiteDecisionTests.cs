using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationTierFragments;

namespace Mist.Tests.ProgramAnalysis;

public sealed class DeclarationSiteDecisionTests
{
    private static readonly MemberModifiers Static = DeclarationFragments.Public with { IsStatic = true };

    private readonly DeclarationTierFragments f = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("method", "Parameter", "Inspect")]
    [InlineData("operator", "OperatorParameter", "operator +")]
    [InlineData("implicit cast", "OperatorParameter", "implicit operator Engine")]
    [InlineData("explicit cast", "OperatorParameter", "explicit operator Engine")]
    public void AParameterIsSitedByTheKindOfMemberThatDeclaresItAndNamesItAsWritten(string owner, string kind, string member)
    {
        var parameter = Parameter("a", f.Engine, false, false, OwnershipKind.Borrowed);
        var declaring = owner switch
        {
            "method" => new Method("Inspect", f.Void, [parameter], Static),
            "operator" => new Operator(OperatorKind.Plus, f.Engine, [parameter, Parameter("b", f.Engine, false, false, OwnershipKind.Borrowed)], Static),
            _ => new CastOperator(f.Engine, parameter, isImplicit: owner == "implicit cast", Static),
        };

        var site = DeclarationSites.Site(parameter, declaring);

        Assert.Equal(
            new DeclarationSite(Enum.Parse<SiteKind>(kind), "a", f.Engine, new WrittenTier(Tier.Borrowed, WritesKeyword: true), parameter.DeclarationNode, Member: member),
            site);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnIndexerIsSitedUnderTheNameThisWithItsElementType()
    {
        var at = HandBuiltModel.Node(37);
        var indexer = new Indexer(f.Engine, [Parameter("k", f.Int32, false, false, OwnershipKind.Unrestricted)], DeclarationFragments.Public) { DeclarationNode = at };

        Assert.Equal(new DeclarationSite(SiteKind.Indexer, "this[]", f.Engine, WrittenTier.None, at), DeclarationSites.Site(indexer));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, "Field")]
    [InlineData(true, "StaticField")]
    public void AFieldIsSitedAsStaticOnlyWhenItIsDeclaredStatic(bool isStatic, string kind)
    {
        var at = HandBuiltModel.Node(37);
        var field = new Field("Main", f.Engine, OwnershipKind.Borrowed, DeclarationFragments.Public with { IsStatic = isStatic }) { DeclarationNode = at };

        Assert.Equal(
            new DeclarationSite(Enum.Parse<SiteKind>(kind), "Main", f.Engine, new WrittenTier(Tier.Borrowed, WritesKeyword: true), at),
            DeclarationSites.Site(field));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyAnAsyncMethodsResultIsSitedAsTheValueItsTaskCompletesWith(bool isAsync)
    {
        var at = HandBuiltModel.Node(37);
        var task = f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Task<>"), [f.Engine]);
        var method = new Method("Make", task, [], Static with { IsAsync = isAsync }) { DeclarationNode = at };

        Assert.Equal(
            new DeclarationSite(SiteKind.Return, "Make", isAsync ? f.Engine : task, WrittenTier.None, at, IsAsync: isAsync),
            DeclarationSites.Result(method));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("moving type", true)]
    [InlineData("moving tuple", true)]
    [InlineData("lending type", false)]
    [InlineData("unnamed moving type", false)]
    public void OnlyAMovingPatternThatNamesItsVariableDeclaresAnOwnedLocal(string shape, bool declares)
    {
        var at = HandBuiltModel.Node(37);
        var tuple = new TupleType([f.Int32, f.Token]);
        Pattern pattern = shape switch
        {
            "moving type" => new TypeTestPattern(at, f.Counter, new LocalVariable("l", f.Counter)) { MovesScrutinee = true },
            "moving tuple" => new TuplePattern(at, [], tuple, null, new LocalVariable("l", tuple)) { MovesScrutinee = true },
            "lending type" => new TypeTestPattern(at, f.Counter, new LocalVariable("l", f.Counter)),
            _ => new TypeTestPattern(at, f.Counter, null) { MovesScrutinee = true },
        };

        var site = DeclarationSites.MovingPattern(pattern);

        Assert.Equal(declares ? new DeclarationSite(SiteKind.Local, "l", pattern.NarrowedType, new WrittenTier(Tier.Owned, WritesKeyword: true), at) : null, site);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void OnlyMembersWrittenInMistSourceAreEnumeratedAsSites()
    {
        var host = Declared("Host", default);
        var inspect = Member(host, "Inspect");
        host.MethodsList.Add(inspect);
        host.MethodsList.Add(new Method("Inspect", f.Void, [Parameter("e", f.Engine, false, false, OwnershipKind.Unrestricted)], Static)
        {
            DeclaringType = host,
            DeclarationNode = HandBuiltModel.Node(37),
            SourceDeclaration = inspect,
        });
        host.MethodsList.Add(Member(host, "Clone", isDerivedClone: true));
        host.MethodsList.Add(Member(host, "Synthesized", at: false));
        host.MethodsList.Add(Member(host, "Imported", modifiers: Static with { IsClrProjected = true }));
        var projected = Declared("Projected", new MemberModifiers { IsClrProjected = true });
        projected.MethodsList.Add(Member(projected, "Run"));
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = f.Counter };
        block.MethodsList.Add(Member(null, "Bump"));
        block.MethodsList.Add(Member(null, "Clone", isDerivedClone: true));
        var context = f.Model.Context(new DeclarationTierAnalyzer(), new DiagnosticBag(), types: [host, projected], extensions: [block]);

        var sites = DeclarationSites.Of(context).Select(site => (site.Kind, site.Name, site.Member));

        Assert.Equal(
            [(SiteKind.Parameter, "e", "Inspect"), (SiteKind.Return, "Inspect", null), (SiteKind.Parameter, "e", "Bump"), (SiteKind.Return, "Bump", null)],
            sites);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void EachParameterOfALocalFunctionIsSitedUnderTheFunctionBeforeItsResult()
    {
        var a = Parameter("a", f.Engine, false, false, OwnershipKind.Borrowed);
        var b = Parameter("b", f.Int32, false, false, OwnershipKind.Unrestricted);
        var make = new Method("Make", f.Engine, [a, b], DeclarationFragments.Public) { DeclarationNode = HandBuiltModel.Node(37) };
        var context = f.Model.Context(new DeclarationTierAnalyzer(), new DiagnosticBag(), root: HandBuiltModel.Block(new LocalFunctionStatement(make, [])));

        var sites = DeclarationSites.Of(context).ToList();

        Assert.Equal(
            [(SiteKind.Parameter, "a", "Make"), (SiteKind.Parameter, "b", "Make"), (SiteKind.LocalFunctionResult, "Make", null)],
            sites.Select(site => (site.Kind, site.Name, site.Member)));
        Assert.Equal(
            new DeclarationSite(SiteKind.Parameter, "a", f.Engine, new WrittenTier(Tier.Borrowed, WritesKeyword: true), a.DeclarationNode, Member: "Make"),
            sites[0]);
    }

    private Method Member(MemberType? owner, string name, bool isDerivedClone = false, bool at = true, MemberModifiers? modifiers = null)
    {
        return new Method(name, f.Void, [Parameter("e", f.Engine, false, false, OwnershipKind.Unrestricted)], modifiers ?? Static)
        {
            DeclaringType = owner,
            DeclarationNode = at ? HandBuiltModel.Node(37) : null,
            IsDerivedClone = isDerivedClone,
        };
    }
}