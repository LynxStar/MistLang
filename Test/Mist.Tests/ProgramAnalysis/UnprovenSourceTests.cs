using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 13.1 over hand-built bodies, one row per kind of source: an untiered local of an owned
/// value type never reads as a shared reference in a body with no diagnostic. A source that proves no owner and is
/// refused nowhere else is one MIST0569 at the local's initializer; a source that is itself refused leaves the local
/// silent; and the sources that do prove an owner, tasks included, give the local a tier.
/// </summary>
[Trait("Tier", "2")]
public sealed class UnprovenSourceTests
{
    private readonly OwnedSlotFragments f = new();

    [Fact]
    public void AnUntieredContextBindingProvesNoOwnerAndIsRefusedOnceAtTheInitializer()
    {
        var bound = new LocalVariable("e", f.Engine) { IsContextBound = true };
        var x = Local("x", f.Engine, infers: true);
        var initializer = Ref(bound, 37);
        var body = HandBuiltModel.Block(Declare(x, initializer), Run(CallOn(Ref(x), f.Rev)));

        var found = Assert.Single(Diagnose(body));
        Assert.Equal("MIST0569", found.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found.Location).Offset);
        Assert.Same(initializer, LocalOwnership.For(body).Unproven(x));
    }

    [Fact]
    public void AConstructionWhoseConstructorRunsABodilessMemberOnThisIsRefusedOnce()
    {
        var leaky = Class("Leaky", new MemberModifiers { IsOwned = true });
        var hook = new Method("Hook", f.Void, [], DeclarationFragments.Public) { DeclaringType = leaky };
        leaky.MethodsList.Add(hook);
        var constructor = new Constructor("Leaky", leaky, [], DeclarationFragments.Public)
        {
            DeclaringType = leaky,
            Body = HandBuiltModel.Block(Run(CallOn(This(leaky), hook))),
        };
        leaky.ConstructorsList.Add(constructor);
        var x = Local("x", leaky, infers: true);
        var body = HandBuiltModel.Block(Declare(x, new NewExpression(HandBuiltModel.Node(), leaky, [], constructor, [], [])));

        Assert.True(LocalOwnership.Retains((NewExpression)((LocalDeclarationStatement)body.Statements[0]).Initializer!));
        Assert.Equal("MIST0569", Assert.Single(Diagnose(body)).Number.Value);
    }

    [Fact]
    public void AnUntieredParameterIsRefusedAtItsDeclarationSoItsCopyIsSilent()
    {
        var p = Bound(new Parameter("p", f.Engine, default) { DeclarationNode = DeclarationFragments.At<ParameterNode>(0) });
        var x = Local("x", f.Engine, infers: true);
        var body = HandBuiltModel.Block(Declare(x, Ref(p)));

        Assert.Null(LocalOwnership.For(body).Unproven(x));
        Assert.DoesNotContain(Diagnose(body), diagnostic => diagnostic.Number.Value == "MIST0569");
    }

    [Fact]
    public void APropertyOfAnOwnedTypeIsRefusedAtItsDeclarationSoItsReadIsSilent()
    {
        var spare = new Property("Spare", f.Engine, DeclarationFragments.Public) { DeclaringType = f.Rig };
        var rig = Local("rig", f.Rig, infers: true);
        var x = Local("x", f.Engine, infers: true);
        var read = new MemberAccessExpression(HandBuiltModel.Node(), Ref(rig), "Spare", f.Engine, member: new PropertyResult(spare, f.Rig, []));
        var body = HandBuiltModel.Block(Declare(rig, New(f.Rig)), Declare(x, read));

        Assert.Null(LocalOwnership.For(body).Unproven(x));
    }

    [Fact]
    public void AnAsyncBlockOfALinearTaskIsFreshSoItsLocalOwnsIt()
    {
        var task = ValueTaskOf(f.Int32);
        var x = Local("x", task, infers: true);
        var block = new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(), task, isValueTask: true);
        var body = HandBuiltModel.Block(Declare(x, block));

        Assert.True(TaskSources.Fresh(block));
        Assert.Equal(ThisTier.Owned, LocalOwnership.For(body).Of(x));
        Assert.Empty(Diagnose(body));
    }

    [Fact]
    public void ConsumingALinearTaskGivesItsOwnedResultAnOwner()
    {
        var task = ValueTaskOf(f.Engine);
        var t = Local("t", task, infers: true);
        var e = Local("e", f.Engine, infers: true);
        var drop = ((MemberType)((ConstructedType)task).Definition).MethodsList.Single(method => method.Name == "Drop");
        var awaited = new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), Ref(t), "Drop", f.Engine), [], f.Engine, drop, []);
        var block = new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(), task, isValueTask: true);
        var body = HandBuiltModel.Block(Declare(t, block), Declare(e, awaited), Run(CallOn(Ref(e), f.Rev)));

        Assert.Equal(ThisTier.Owned, LocalOwnership.For(body).Of(e));
        Assert.Null(LocalOwnership.For(body).Unproven(e));
    }

    [Fact]
    public void AConstructionThatKeepsThisPrivateIsOwned()
    {
        var x = Local("x", f.Engine, infers: true);
        var body = HandBuiltModel.Block(Declare(x, New(f.Engine)), Run(CallOn(Ref(x), f.Rev)));

        Assert.Equal(ThisTier.Owned, LocalOwnership.For(body).Of(x));
        Assert.Empty(Diagnose(body));
    }

    private IMistType ValueTaskOf(IMistType result)
    {
        var definition = f.Model.Type("ValueTask<>");
        definition.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear, IsIntrinsic = true };
        var parameter = new TypeParameter("TResult", 0, definition.Scope, definition);
        if(definition.TypeParametersList.Count == 0)
        {
            definition.TypeParametersList.Add(parameter);
            definition.MethodsList.Add(new Method("Drop", parameter, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = definition });
        }

        return f.Model.Interner.GetOrCreateConstructedType(definition, [result]);
    }

    private IReadOnlyList<Diagnostic> Diagnose(Block body)
    {
        return [.. f.Model.Analyze(new OwnershipAnalyzer(), body), .. f.Model.Analyze(new TierAnalyzer(), body), .. f.Model.Analyze(new TierInferenceAnalyzer(), body)];
    }
}