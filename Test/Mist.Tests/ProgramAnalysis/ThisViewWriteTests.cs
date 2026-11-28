using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A pattern variable or a <c>with</c> binding that names <c>this</c>, a field of it or a copy of it is a view of the receiver,
/// so a write through one asks <c>this</c> for borrowed: an undeclared member infers it, and one declared lower is refused once
/// (MIST0232).
/// </summary>
[Trait("Tier", "2")]
public sealed class ThisViewWriteTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("type-test pattern")]
    [InlineData("var pattern")]
    [InlineData("with view")]
    [InlineData("with view of a field")]
    [InlineData("pattern of a copy")]
    public void AWriteThroughAViewOfThisMakesTheMemberNeedBorrowed(string view)
    {
        Assert.Equal(ThisTier.Borrowed, new ThisTiers().Inferred(Member(view, declared: null)));
    }

    [Fact]
    public void AWriteThroughAViewOfAnExtensionReceiverMakesTheMemberNeedBorrowed()
    {
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = f.Rig, Receiver = new LocalVariable("self", f.Rig) { IsReceiver = true } };
        var k = Local("k", f.Rig);
        var write = Run(Assign(Access(Access(Ref(k), f.First), f.Rpm, 37), HandBuiltModel.Literal(f.Int32, 8L)));
        var member = new Method("Re", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringBlock = block,
            Body = HandBuiltModel.Block(new WithBlockStatement(Ref(block.Receiver!), HandBuiltModel.Block(write), k)),
            DeclarationNode = HandBuiltModel.Node(),
        };
        block.MethodsList.Add(member);

        Assert.Equal(ThisTier.Borrowed, new ThisTiers().Inferred(member));
    }

    [Fact]
    public void AReadThroughAViewOfThisAsksNothing()
    {
        var k = Local("k", f.Rig);
        var n = Local("n", f.Int32);
        var test = new IsPatternExpression(HandBuiltModel.Node(), This(f.Rig), new TypeTestPattern(HandBuiltModel.Node(), f.Rig, k), f.Model.Type("Boolean"));
        var peek = f.Body(f.Rig, "Peek", null, Run(test), Declare(n, Access(Access(Ref(k), f.First), f.Rpm)));

        Assert.Equal(ThisTier.None, new ThisTiers().Inferred(peek));
    }

    [Theory]
    [InlineData("type-test pattern", null)]
    [InlineData("type-test pattern", ThisTier.Frozen)]
    [InlineData("type-test pattern", ThisTier.ReadonlyRef)]
    [InlineData("with view", null)]
    [InlineData("with view", ThisTier.Frozen)]
    [InlineData("with view", ThisTier.ReadonlyRef)]
    public void AWriteThroughAViewOfThisIsRefusedOnceInAMemberDeclaredTooLow(string view, ThisTier? declared)
    {
        var member = Member(view, declared);
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.Add(f.Rig);
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        using var entered = FlowGraphs.Enter(f.Model.Model);

        var found = new[] { new TierInferenceAnalyzer(), new LeaseWriteAnalyzer(), (IProgramAnalyzer)new TierAnalyzer() }
            .SelectMany(analyzer => f.Model.Analyze(analyzer, member.Body!, owner: f.Rig, member: member)).Select(diagnostic => diagnostic.Number.Value);

        Assert.Equal(declared is null ? [] : ["MIST0232"], found);
    }

    private Method Member(string view, ThisTier? declared)
    {
        var k = Local("k", f.Rig);
        var m = Local("m", f.Engine, infers: true);
        var t = Local("t", f.Rig, infers: true);
        var deep = Run(Assign(Access(Access(Ref(k), f.First), f.Rpm, 37), HandBuiltModel.Literal(f.Int32, 8L)));
        var shallow = Run(Assign(Access(Ref(m), f.Rpm, 37), HandBuiltModel.Literal(f.Int32, 8L)));
        Statement[] body = view switch
        {
            "type-test pattern" => [Run(Test(This(f.Rig), new TypeTestPattern(HandBuiltModel.Node(), f.Rig, k))), deep],
            "var pattern" => [Run(Test(This(f.Rig), new CatchAllPattern(HandBuiltModel.Node(), f.Rig, k))), deep],
            "with view" => [new WithBlockStatement(This(f.Rig), HandBuiltModel.Block(deep), k)],
            "with view of a field" => [new WithBlockStatement(Access(This(f.Rig), f.First), HandBuiltModel.Block(shallow), m)],
            _ => [Declare(t, new CloneExpression(HandBuiltModel.Node(), This(f.Rig)) { PendingInto = t, PendingSelf = true }), Run(Test(Ref(t), new TypeTestPattern(HandBuiltModel.Node(), f.Rig, k))), deep],
        };

        var member = new Method("Shift", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringType = f.Rig,
            DeclaredThisTier = declared,
            DeclarationNode = DeclarationFragments.At<MethodDeclarationNode>(41),
            Body = HandBuiltModel.Block(body),
        };
        f.Rig.MethodsList.Add(member);
        return member;
    }

    private IsPatternExpression Test(Expression scrutinee, Pattern pattern)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, f.Model.Type("Boolean"));
    }
}