using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// One mistake, one report, for a context binding the ownership rules see: writing a <c>with</c> binding or lending its slot
/// is the context rule's (MIST0132), and handing a <c>linear</c> context binding to an owned destination is the ownership
/// flow's (MIST0479), which names the scope that owns the binding.
/// </summary>
[Trait("Tier", "2")]
public sealed class ContextBindingReportTests
{
    private static readonly IMistType Void = HandBuiltModel.Struct("Void");

    [Theory]
    [InlineData(true, new[] { "MIST0479" })]
    [InlineData(false, new[] { "MIST0479" })]
    public void AnExchangeWritingAWithBindingIsLeftToTheContextRule(bool bound, string[] expected)
    {
        var seal = Seal();
        var holder = Holder();
        var t = new LocalVariable("t", seal) { IsContextBound = bound };
        var replaced = Run(new ReplaceExpression(HandBuiltModel.Node(), Ref(t), New(seal), seal));
        var body = bound
            ? HandBuiltModel.Block(new WithBlockStatement(New(seal), HandBuiltModel.Block(replaced), t))
            : HandBuiltModel.Block(Declare(t, New(seal)), new WithBlockStatement(Ref(t), HandBuiltModel.Block(replaced)));
        var main = new Method("Main", Void, [], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = holder, Body = body };
        holder.MethodsList.Add(main);

        Assert.Equal(expected, Numbers(new HandBuiltModel().Analyze(new OwnershipAnalyzer(), body, types: [holder, seal], member: main)));
    }

    [Theory]
    [InlineData(true, new[] { "MIST0479" })]
    [InlineData(false, new[] { "MIST0479" })]
    public void ALendOfAWithBindingsSlotIsLeftToTheContextRule(bool bound, string[] expected)
    {
        var seal = Seal();
        var holder = Holder();
        var swap = new Method("Swap", Void, [Parameter("q", seal, OwnershipKind.Borrowed, isRef: true)], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = holder };
        var t = new LocalVariable("t", seal) { IsContextBound = bound };
        var lent = Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), swap), [Ref(t)], Void, swap, [seal]) { WrittenRef = [true] });
        var body = bound
            ? HandBuiltModel.Block(new WithBlockStatement(New(seal), HandBuiltModel.Block(lent), t))
            : HandBuiltModel.Block(Declare(t, New(seal)), new WithBlockStatement(Ref(t), HandBuiltModel.Block(lent)));
        var main = new Method("Main", Void, [], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = holder, Body = body };
        holder.MethodsList.AddRange([swap, main]);

        Assert.Equal(expected, Numbers(new HandBuiltModel().Analyze(new OwnershipAnalyzer(), body, types: [holder, seal], member: main)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AContextBindingHandedToAnOwnedParameterIsReportedAsInstalledAndAsUnowned(bool linear)
    {
        var held = linear ? Seal() : Class("Engine", new MemberModifiers { IsOwned = true });
        var holder = Holder();
        var burn = new Method("Burn", Void, [Parameter("t", held, OwnershipKind.Owned)], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = holder };
        var t = new LocalVariable("t", held) { IsContextBound = true, IsClauseBound = true };
        var passed = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), burn), [Ref(t)], Void, burn, [held]);
        var body = HandBuiltModel.Block(Run(passed));
        var use = new Method("Use", Void, [], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = holder, Body = body };
        use.ContextBindingsList.Add(new ContextBinding(held, "t"));
        holder.MethodsList.AddRange([burn, use]);

        Assert.Equal(["MIST0479", "MIST0264"], Numbers(new HandBuiltModel().Analyze(new OwnershipAnalyzer(), body, types: [holder, held], member: use)));
    }

    [Theory]
    [InlineData(true, false, "MIST0264", "context binding 't' is lent by the caller's with scope, which still owns its value", "MIST0479 MIST0264")]
    [InlineData(false, false, "MIST0479", "Cannot pass 't' once a with scope has taken it", "MIST0479")]
    [InlineData(true, true, "MIST0264", "context binding 't' is lent by the caller's with scope, which still owns its value", "MIST0479 MIST0227 MIST0264")]
    public void AConsumedContextBindingSaysWhichScopeOwnsIt(bool clause, bool laterScope, string number, string said, string reported)
    {
        var seal = Seal();
        var holder = Holder();
        var burn = new Method("Burn", Void, [Parameter("t", seal, OwnershipKind.Owned)], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = holder };
        var t = new LocalVariable("t", seal) { IsContextBound = true, IsClauseBound = clause };
        var passed = Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), burn), [Ref(t)], Void, burn, [seal]));
        var body = !clause ? HandBuiltModel.Block(new WithBlockStatement(New(seal), HandBuiltModel.Block(passed), t))
            : laterScope ? HandBuiltModel.Block(passed, new WithBlockStatement(Ref(t), HandBuiltModel.Block()))
            : HandBuiltModel.Block(passed);
        var use = new Method("Use", Void, [], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = holder, Body = body };
        if(clause)
        {
            use.ContextBindingsList.Add(new ContextBinding(seal, "t"));
        }

        holder.MethodsList.AddRange([burn, use]);

        var all = new HandBuiltModel().Analyze(new OwnershipAnalyzer(), body, types: [holder, seal], member: use);
        Assert.Equal(reported.Split(' '), Numbers(all));
        Assert.Contains(said, all.Single(diagnostic => diagnostic.Number.Value == number).Message, StringComparison.Ordinal);
    }

    private static ClassType Seal()
    {
        var seal = Class("Seal", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        seal.MethodsList.Add(new Method("Drop", Void, [], DeclarationFragments.Public) { DeclaringType = seal });
        return seal;
    }

    private static ClassType Holder()
    {
        return Class("Program", new MemberModifiers { Accessibility = Accessibility.Public });
    }

    private static string[] Numbers(IReadOnlyList<Mist.Common.Diagnostics.Diagnostic> found)
    {
        return [.. found.Select(diagnostic => diagnostic.Number.Value)];
    }
}