using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Whether a pending clone is made is answered by the inference of the body that holds it, so a consumer asked first,
/// before any analyzer has run over the body, answers as one asked last does. Each body is only registered with the
/// compile's graphs, as the analysis runner registers every body before any rule runs.
/// </summary>
[Trait("Tier", "2")]
public sealed class PendingCloneConsumerTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly Method clone;
    private readonly Method look;

    public PendingCloneConsumerTests()
    {
        clone = new Method("Clone", f.Engine, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = f.Engine };
        f.Engine.MethodsList.Add(clone);
        look = Static("Look", f.Void, Tiered("e", OwnershipKind.Frozen));
    }

    [Fact]
    public void OriginsReadsALeftOutCloneAsItsSource()
    {
        var (body, copy) = LeaseCopy();

        var origins = new Origins(body, null, ScopeKind.Readonly);

        Assert.Equal(origins.Of(copy.Source), origins.Of(copy));
        Assert.NotEqual(Origin.Own, origins.Of(copy));
    }

    [Fact]
    public void FreshReturnsReadsALeftOutCloneAsItsFreshSource()
    {
        var (body, _) = MoveCopy();
        var make = new Method("Make", f.Engine, [], DeclarationFragments.Public with { IsStatic = true }) { Body = body };

        Assert.True(new FreshReturns(f.Model.Model.Clones).EveryReturnFresh(make));
    }

    [Fact]
    public void ReadonlyInferenceDoesNotCountALeftOutCloneAsACallOfClone()
    {
        var (body, _) = LeaseCopy(used: false);
        var member = new Method("Inspect", f.Void, [], DeclarationFragments.Public with { IsStatic = true }) { Body = body };

        Assert.True(new ReadonlyInference().IsReadonly(member));
    }

    [Fact]
    public void ReadonlyAnalysisDoesNotReportALeftOutCloneAsAMutableCall()
    {
        var (body, _) = LeaseCopy(used: false);
        var member = new Method("Inspect", f.Void, [], DeclarationFragments.Public with { IsStatic = true, IsReadonly = true }) { Body = body };

        Assert.Empty(f.Model.Analyze(new ReadonlyAnalyzer(), body, member: member));
    }

    [Fact]
    public void PurityDoesNotJudgeALeftOutCloneAsACallOfClone()
    {
        var (body, _) = LeaseCopy(used: false);
        var member = new Method("Inspect", f.Void, [], DeclarationFragments.Public with { IsStatic = true, IsPure = true }) { Body = body };

        Assert.Empty(f.Model.Analyze(new PurityAnalyzer(), body, member: member));
    }

    [Fact]
    public void PurityAsksTheMembersInferenceForACloneInsideALocalFunction()
    {
        var take = new Method("Take", f.Void, [Tiered("e", OwnershipKind.Owned)], new MemberModifiers { IsStatic = true, IsPure = true, Accessibility = Accessibility.Public });
        var x = Local("x", f.Engine, infers: true);
        var copy = new CloneExpression(HandBuiltModel.Node(), This(f.Engine)) { PendingInto = x };
        var inner = new LocalFunctionStatement(
            new Method("Inner", f.Void, [], new MemberModifiers { IsPure = true }) { Body = HandBuiltModel.Block(Declare(x, copy), Run(Pass(take, Ref(x)))) }, []);
        var body = HandBuiltModel.Block(inner);
        var member = new Method("Hand", f.Void, [], DeclarationFragments.Public) { DeclaringType = f.Engine, DeclaredThisTier = ThisTier.Frozen, Body = body };
        f.Engine.MethodsList.Add(member);
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.Add(f.Engine);
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        using var entered = FlowGraphs.Enter(f.Model.Model);

        var found = Assert.Single(f.Model.Analyze(new PurityAnalyzer(), body, member: member));

        Assert.Equal("MIST0139", found.Number.Value);
        Assert.Contains("'Clone'", found.Message, StringComparison.Ordinal);
        Assert.False(LocalOwnership.For(inner.Body).Applies(copy));
        Assert.True(LocalOwnership.For(body).Applies(copy));
    }

    [Fact]
    public void OwnedDestinationsDoNotRefuseALeftOutCopyOfAStructTheyCannotCopy()
    {
        var (gauge, clones) = StructCopyDecisionTests.Unclonable();
        f.Model.Model.Clones = clones;
        var p = Bound(Tiered("p", OwnershipKind.Borrowed, gauge));
        var x = Local("x", gauge, infers: true);
        var copy = new CloneExpression(HandBuiltModel.Node(), Ref(p), copiesOwnedFields: true) { PendingInto = x };
        var body = HandBuiltModel.Block(Declare(x, copy), Run(Pass(Static("Peek", f.Void, Tiered("g", OwnershipKind.Frozen, gauge)), Ref(x))));
        FlowGraphs.Shared.Register(body);
        var diagnostics = new DiagnosticBag();
        var context = f.Model.Context(new OwnershipAnalyzer(), diagnostics, root: body);

        OwnedDestinations.Judge(context, context.Bodies[0]);

        Assert.DoesNotContain(diagnostics.ToImmutableArray(), diagnostic => diagnostic.Number.Value == "MIST0506");
    }

    [Fact]
    public void ALeftOutCloneLentToAFrozenParameterIsNoTemporaryTheCallerHolds()
    {
        var lifetimes = new LifetimeFragments();
        var y = Local("y", lifetimes.Token, infers: true);
        var copy = new CloneExpression(HandBuiltModel.Node(), Ref(y)) { PendingFrom = y };
        var peek = Pass(lifetimes.Peek, copy);
        var body = HandBuiltModel.Block(Declare(y, lifetimes.New(1)), Run(peek));
        FlowGraphs.Shared.Register(body);

        Assert.Empty(LentValues.Of(peek));
    }

    private (Block Body, CloneExpression Copy) LeaseCopy(bool used = true)
    {
        var p = Bound(Tiered("p", OwnershipKind.Borrowed));
        var x = Local("x", f.Engine, infers: true);
        var copy = new CloneExpression(HandBuiltModel.Node(), Ref(p)) { PendingInto = x };
        Statement[] uses = used ? [Run(Pass(look, Ref(x)))] : [];
        var body = HandBuiltModel.Block([Declare(x, copy), .. uses]);
        FlowGraphs.Shared.Register(body);
        return (body, copy);
    }

    private (Block Body, CloneExpression Copy) MoveCopy()
    {
        var y = Local("y", f.Engine, infers: true);
        var x = Local("x", f.Engine, infers: true);
        var copy = new CloneExpression(HandBuiltModel.Node(), Ref(y)) { PendingInto = x, PendingFrom = y };
        var body = HandBuiltModel.Block(Declare(y, New(f.Engine)), Declare(x, copy), new ReturnStatement(Ref(x), f.Engine));
        FlowGraphs.Shared.Register(body);
        return (body, copy);
    }

    private Parameter Tiered(string name, OwnershipKind ownership, ProgramModel.Contracts.Types.IMistType? type = null)
    {
        return new Parameter(name, type ?? f.Engine, new ParameterModifier(false, false, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(37) };
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}