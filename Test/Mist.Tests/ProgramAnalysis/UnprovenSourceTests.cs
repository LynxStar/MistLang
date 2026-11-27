using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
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
        var parameter = new Parameter("p", f.Engine, default) { DeclarationNode = DeclarationFragments.At<ParameterNode>(0) };
        var p = Bound(parameter);
        var x = Local("x", f.Engine, infers: true);
        var body = HandBuiltModel.Block(Declare(x, Ref(p)), Run(CallOn(Ref(x), f.Rev)));
        var host = Class("Host", default);
        var use = new Method("Use", f.Void, [parameter], DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = host,
            Body = body,
            DeclarationNode = DeclarationFragments.At<MethodDeclarationNode>(0),
        };
        host.MethodsList.Add(use);

        var found = Assert.Single([.. f.Model.Analyze(new DeclarationTierAnalyzer(), types: [host]), .. Diagnose(body, use)]);
        Assert.Equal("MIST0555", found.Number.Value);
        Assert.Null(LocalOwnership.For(body).Unproven(x));
    }

    [Fact]
    public void APropertyOfAnOwnedTypeIsRefusedAtItsDeclarationSoItsReadIsSilent()
    {
        var spare = new Property("Spare", f.Engine, DeclarationFragments.Public) { DeclaringType = f.Rig, DeclarationNode = HandBuiltModel.Node(37) };
        f.Rig.PropertiesList.Add(spare);
        var rig = Local("rig", f.Rig, infers: true);
        var x = Local("x", f.Engine, infers: true);
        var read = new MemberAccessExpression(HandBuiltModel.Node(), Ref(rig), "Spare", f.Engine, member: new PropertyResult(spare, f.Rig, []));
        var body = HandBuiltModel.Block(Declare(rig, New(f.Rig)), Declare(x, read));

        Assert.Null(LocalOwnership.For(body).Unproven(x));
        var found = Assert.Single([.. f.Model.Analyze(new DeclarationTierAnalyzer(), types: [f.Rig]), .. Diagnose(body)]);
        Assert.Equal("MIST0557", found.Number.Value);
    }

    [Theory]
    [InlineData("an indexer")]
    [InlineData("a static field")]
    [InlineData("a field of an ordinary type")]
    [InlineData("a failed call")]
    public void ASourceRefusedByItsOwnRuleLeavesItsLocalSilent(string source)
    {
        var x = Local("x", f.Engine, infers: true);
        var holder = Local("holder", f.Counter, infers: true);
        var value = source switch
        {
            "an indexer" => new IndexExpression(HandBuiltModel.Node(), Ref(holder), HandBuiltModel.Literal(f.Int32, 0), f.Engine),
            "a static field" => Read(new Field("Spare", f.Engine, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = f.Rig }),
            "a field of an ordinary type" => Access(Ref(holder), Hold(Class("Garage", default), "Spare", f.Engine)),
            _ => (Expression)new InvocationExpression(HandBuiltModel.Node(), Ref(holder), [], f.Engine, method: null, []),
        };
        var body = HandBuiltModel.Block(Declare(holder, New(f.Counter)), Declare(x, value), Run(CallOn(Ref(x), f.Rev)));

        Assert.Null(LocalOwnership.For(body).Unproven(x));
        Assert.Empty(Diagnose(body));
    }

    [Fact]
    public void ANarrowingThatIsRefusedLeavesItsPatternVariablesCopySilent()
    {
        var o = Local("o", f.Model.Type("Object"));
        var e = Local("e", f.Engine);
        var x = Local("x", f.Engine, infers: true);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(o), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, e), f.Model.Type("Boolean"));
        var body = HandBuiltModel.Block(Declare(o, null), new IfStatement(test, HandBuiltModel.Block(Declare(x, Ref(e)), Run(CallOn(Ref(x), f.Rev))), null));

        var found = Assert.Single([.. f.Model.Analyze(new HandOutAnalyzer(), body), .. Diagnose(body)]);
        Assert.Equal("MIST0566", found.Number.Value);
    }

    [Fact]
    public void APatternVariableOfAProvenNarrowingIsNamedAsTheSource()
    {
        var o = Local("o", new UnionType([f.Engine, f.Model.Type("String")]), OwnershipKind.Owned);
        var e = Local("e", f.Engine);
        var x = Local("x", f.Engine, infers: true);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(o), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, e, f.Engine), f.Model.Type("Boolean"));
        var body = HandBuiltModel.Block(Declare(o, null), new IfStatement(test, HandBuiltModel.Block(Declare(x, Ref(e)), Run(CallOn(Ref(x), f.Rev))), null));

        var found = Assert.Single(Diagnose(body));
        Assert.Equal("MIST0569", found.Number.Value);
        Assert.Contains("the pattern variable 'e'", found.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AConstructionWhoseConstructorCapturesThisInAClosureIsJudgedAtTheCaptureNotAtItsLocal()
    {
        var leaky = Class("Leaky", new MemberModifiers { IsOwned = true });
        var hook = Hold(leaky, "Hook", f.Model.Interner.GetOrCreateFunctionType([], f.Void));
        var capture = new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(Run(CallOn(This(leaky), f.Rev))), false, hook.Type);
        var constructor = new Constructor("Leaky", leaky, [], DeclarationFragments.Public)
        {
            DeclaringType = leaky,
            Body = HandBuiltModel.Block(Run(Assign(Access(This(leaky), hook), capture))),
        };
        leaky.ConstructorsList.Add(constructor);
        var x = Local("x", leaky, infers: true);
        var made = new NewExpression(HandBuiltModel.Node(), leaky, [], constructor, [], []);
        var body = HandBuiltModel.Block(Declare(x, made));

        Assert.False(LocalOwnership.Retains(made));
        Assert.Equal(ThisTier.Owned, LocalOwnership.For(body).Of(x));
        Assert.DoesNotContain(Diagnose(body), diagnostic => diagnostic.Number.Value == "MIST0569");
    }

    [Fact]
    public void AnAwaitedTaskGivesItsResultNoOwnerSinceTheTaskMayBeAwaitedAgain()
    {
        var task = TaskOf("Task<>", SubstructuralDiscipline.Relevant, f.Engine);
        var t = Local("t", task);
        var e = Local("e", f.Engine, infers: true);
        var awaited = Awaiting(t, task);
        var body = HandBuiltModel.Block(Declare(t, null), Declare(e, awaited), Run(CallOn(Ref(e), f.Rev)));

        var found = Assert.Single(Diagnose(body));
        Assert.Equal("MIST0569", found.Number.Value);
        Assert.Contains("the result of awaiting a task, which another holder may await again", found.Message, StringComparison.Ordinal);
        Assert.Same(awaited, LocalOwnership.For(body).Unproven(e));
    }

    [Fact]
    public void ADotNetValueTaskIsFreshSoItsLocalOwnsIt()
    {
        var task = ValueTaskOf(f.Int32);
        var fetch = new Method("Fetch", task, [], new MemberModifiers { IsClrProjected = true, IsStatic = true }) { DeclaringType = Class("Api", default) };
        var call = Call(fetch);
        var x = Local("x", task, infers: true);
        var body = HandBuiltModel.Block(Declare(x, call));

        Assert.True(TaskSources.Fresh(call));
        Assert.Equal(Origin.Own, new Origins(body, null, ScopeKind.Pure).Of(call));
        Assert.Equal(ThisTier.Owned, LocalOwnership.For(body).Of(x));
        Assert.Empty(Diagnose(body));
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
        Assert.Equal(Origin.Own, new Origins(body, null, ScopeKind.Pure).Of(awaited));
        Assert.Empty(Diagnose(body));
    }

    [Fact]
    public void AConstructionThatKeepsThisPrivateIsOwned()
    {
        var x = Local("x", f.Engine, infers: true);
        var body = HandBuiltModel.Block(Declare(x, New(f.Engine)), Run(CallOn(Ref(x), f.Rev)));

        Assert.Equal(ThisTier.Owned, LocalOwnership.For(body).Of(x));
        Assert.Empty(Diagnose(body));
    }

    private static InvocationExpression Awaiting(LocalVariable task, IMistType type)
    {
        var drop = ((MemberType)((ConstructedType)type).Definition).MethodsList.Single(method => method.Name == "Drop");
        var result = ((ConstructedType)type).TypeArguments[0];
        return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), Ref(task), "Drop", result), [], result, drop, []);
    }

    private IMistType ValueTaskOf(IMistType result)
    {
        return TaskOf("ValueTask<>", SubstructuralDiscipline.Linear, result);
    }

    private IMistType TaskOf(string name, SubstructuralDiscipline discipline, IMistType result)
    {
        var definition = f.Model.Type(name);
        definition.Modifiers = new MemberModifiers { Discipline = discipline, IsIntrinsic = true };
        var parameter = new TypeParameter("TResult", 0, definition.Scope, definition);
        if(definition.TypeParametersList.Count == 0)
        {
            definition.TypeParametersList.Add(parameter);
            definition.MethodsList.Add(new Method("Drop", parameter, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = definition });
        }

        return f.Model.Interner.GetOrCreateConstructedType(definition, [result]);
    }

    private IReadOnlyList<Diagnostic> Diagnose(Block body, Method? member = null)
    {
        return [.. f.Model.Analyze(new OwnershipAnalyzer(), body, member: member), .. f.Model.Analyze(new TierAnalyzer(), body, member: member),
            .. f.Model.Analyze(new TierInferenceAnalyzer(), body, member: member)];
    }
}