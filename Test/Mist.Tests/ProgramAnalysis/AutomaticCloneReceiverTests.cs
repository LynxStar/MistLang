using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Over hand-built bodies: a clone the binder inserts calls the type's <c>Clone()</c> as a written one would, so a lease
/// that cannot give the access that <c>Clone()</c> needs is refused there, and a member cloning <c>this</c> needs it.
/// </summary>
[Trait("Tier", "2")]
public sealed class AutomaticCloneReceiverTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData(ThisTier.Borrowed, new[] { "MIST0231" })]
    [InlineData(null, new string[0])]
    public void AnAutomaticCloneOfAFrozenLeaseIsRefusedWhereItsCloneNeedsMoreThanTheLeaseGives(ThisTier? cloneTier, string[] expected)
    {
        Clone(cloneTier);
        var x = Bound(Parameter("x", f.Engine, OwnershipKind.Frozen));
        var keep = Static("Keep", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var pass = new Method("Pass", f.Void, [x.Parameter!], DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = f.Counter,
            Body = HandBuiltModel.Block(Run(Call(keep, new CloneExpression(HandBuiltModel.Node(), Ref(x))))),
        };

        var found = f.Model.Analyze(new TierAnalyzer(), pass.Body!, owner: f.Counter, member: pass).Select(diagnostic => diagnostic.Number.Value);

        Assert.Equal(expected, found);
    }

    [Theory]
    [InlineData(ThisTier.Borrowed, ThisTier.Borrowed)]
    [InlineData(null, ThisTier.None)]
    public void AMemberThatClonesThisNeedsWhatItsCloneNeeds(ThisTier? cloneTier, ThisTier needed)
    {
        Clone(cloneTier);
        var keep = Static("Keep", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var give = f.Body(f.Engine, "Give", null, Run(Call(keep, new CloneExpression(HandBuiltModel.Node(), This(f.Engine)) { PendingSelf = true })));

        Assert.Equal(needed, new ThisTiers().Inferred(give));
    }

    [Theory]
    [InlineData("frozen parameter", ThisTier.Borrowed, "MIST0231")]
    [InlineData("readonly ref parameter", ThisTier.Borrowed, "MIST0231")]
    [InlineData("field of a frozen holder", ThisTier.Borrowed, "MIST0231")]
    [InlineData("cast of a frozen parameter", ThisTier.Borrowed, "MIST0231")]
    [InlineData("element of a frozen tuple", ThisTier.Borrowed, "MIST0231")]
    [InlineData("selection of frozen values", ThisTier.Borrowed, "MIST0231")]
    [InlineData("bang of a frozen parameter", ThisTier.Borrowed, "MIST0231")]
    [InlineData("bang of a readonly ref parameter", ThisTier.Borrowed, "MIST0231")]
    [InlineData("owned local", ThisTier.Borrowed, null)]
    [InlineData("borrowed parameter", ThisTier.Borrowed, null)]
    [InlineData("field of a borrowed holder", ThisTier.Borrowed, null)]
    [InlineData("element of a borrowed tuple", ThisTier.Borrowed, null)]
    [InlineData("bang of a borrowed parameter", ThisTier.Borrowed, null)]
    [InlineData("frozen parameter", null, null)]
    [InlineData("readonly ref parameter", ThisTier.Frozen, "MIST0231")]
    [InlineData("frozen parameter", ThisTier.Frozen, null)]
    public void ACopyALendMakesNeedsWhatItsSlotsClonesNeedOfItsSource(string source, ThisTier? cloneTier, string? expected)
    {
        Clone(cloneTier);
        var holder = Class("Holder", new MemberModifiers { IsOwned = true });
        var slot = Hold(holder, "S", f.Margin);
        var tune = Static("Tune", f.Void, Parameter("s", f.Margin, OwnershipKind.Borrowed));
        var frozen = Bound(Parameter("p", f.Margin, OwnershipKind.Frozen));
        var owned = Local("o", f.Margin, OwnershipKind.Owned);
        var (lent, given) = source switch
        {
            "readonly ref parameter" => ReadonlyRef("p", f.Margin),
            "field of a frozen holder" => Holding(holder, slot, OwnershipKind.Frozen),
            "field of a borrowed holder" => Holding(holder, slot, OwnershipKind.Borrowed),
            "cast of a frozen parameter" => (new CastExpression(HandBuiltModel.Node(), Ref(frozen), f.Margin, [], f.Margin), frozen.Parameter),
            "element of a frozen tuple" => Element(OwnershipKind.Frozen),
            "element of a borrowed tuple" => Element(OwnershipKind.Borrowed),
            "selection of frozen values" => (Selection(Ref(frozen), Ref(frozen)), frozen.Parameter),
            "bang of a frozen parameter" => (new ResultIdentityExpression(HandBuiltModel.Node(), Ref(frozen)), frozen.Parameter),
            "bang of a readonly ref parameter" => Banged(ReadonlyRef("p", f.Margin)),
            "bang of a borrowed parameter" => Banged(Holding(null, null, OwnershipKind.Borrowed)),
            "owned local" => (Ref(owned), null),
            "borrowed parameter" => Holding(null, null, OwnershipKind.Borrowed),
            _ => (Ref(frozen), frozen.Parameter),
        };
        Statement[] statements = given is null ? [Declare(owned, New(f.Margin)), Run(Call(tune, Copy(lent)))] : [Run(Call(tune, Copy(lent)))];
        var pass = new Method("Pass", f.Void, given is null ? [] : [given], DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = f.Counter,
            Body = HandBuiltModel.Block(statements),
        };

        var found = f.Model.Analyze(new TierAnalyzer(), pass.Body!, owner: f.Counter, member: pass);

        Assert.Equal(expected, found.SingleOrDefault()?.Number.Value);
    }

    [Theory]
    [InlineData(null, false, ThisTier.Borrowed, new string[0])]
    [InlineData(ThisTier.Frozen, false, ThisTier.Borrowed, new[] { "MIST0231", "MIST0232" })]
    [InlineData(null, true, ThisTier.Borrowed, new string[0])]
    [InlineData(ThisTier.Frozen, true, ThisTier.Borrowed, new[] { "MIST0231", "MIST0232" })]
    public void AMemberThatLendsACopyOfThisNeedsWhatTheCopyNeeds(ThisTier? declared, bool banged, ThisTier inferred, string[] expected)
    {
        Clone(ThisTier.Borrowed);
        var tune = Static("Tune", f.Void, Parameter("s", f.Margin, OwnershipKind.Borrowed));
        var self = banged ? new ResultIdentityExpression(HandBuiltModel.Node(), This(f.Margin)) : (Expression)This(f.Margin);
        var give = new Method("Give", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringType = f.Margin,
            DeclaredThisTier = declared,
            DeclarationNode = HandBuiltModel.Node(),
            Body = HandBuiltModel.Block(Run(Call(tune, Copy(self)))),
        };
        f.Margin.MethodsList.Add(give);

        var found = f.Model.Analyze(new TierAnalyzer(), give.Body!, owner: f.Margin, member: give).Select(diagnostic => diagnostic.Number.Value).Order();

        Assert.Equal(inferred, new ThisTiers().Inferred(give));
        Assert.Equal(expected, found);
    }

    [Theory]
    [InlineData("owned local", new string[0])]
    [InlineData("frozen parameter", new[] { "MIST0231" })]
    public void AnInferredLocalLentAsACopyIsInferredAtTheTierTheCopyNeeds(string source, string[] expected)
    {
        Clone(ThisTier.Borrowed);
        var tune = Static("Tune", f.Void, Parameter("s", f.Margin, OwnershipKind.Borrowed));
        var s = Local("s", f.Margin, OwnershipKind.Owned);
        var p = Bound(Parameter("p", f.Margin, OwnershipKind.Frozen));
        var copy = Local("s2", f.Margin, infers: true);
        Statement[] statements = source == "owned local"
            ? [Declare(s, New(f.Margin)), Declare(copy, Ref(s)), Run(Call(tune, Copy(Ref(copy))))]
            : [Declare(copy, new CloneExpression(HandBuiltModel.Node(), Ref(p)) { PendingInto = copy }), Run(Call(tune, Copy(Ref(copy))))];
        var pass = Passing(source == "owned local" ? [] : [p.Parameter!], statements);
        using var entered = Entered();

        Assert.Equal(expected, Diagnose(pass).Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData(OwnershipKind.Frozen, new[] { "MIST0569" })]
    [InlineData(OwnershipKind.Borrowed, new string[0])]
    public void APatternVariableLentAsACopyNeedsTheTierTheCopyNeedsOfWhatItTests(OwnershipKind tested, string[] expected)
    {
        Clone(ThisTier.Borrowed);
        var tune = Static("Tune", f.Void, Parameter("s", f.Margin, OwnershipKind.Borrowed));
        var p = Bound(Parameter("p", f.Margin, tested));
        var q = Local("q", f.Margin, infers: true);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(p), new TypeTestPattern(HandBuiltModel.Node(), f.Margin, q), f.Model.Type("Boolean"));
        var pass = Passing([p.Parameter!], [new IfStatement(test, HandBuiltModel.Block(Run(Call(tune, Copy(Ref(q, 37))))), null)]);
        using var entered = Entered();

        Assert.Equal(expected, Diagnose(pass).Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData(OwnershipKind.Frozen, new[] { "MIST0231" })]
    [InlineData(OwnershipKind.Borrowed, new string[0])]
    public void AnOwnedCopyOfATupleOfOwnedStructsNeedsWhatItsSlotsClonesNeedOfItsSource(OwnershipKind tier, string[] expected)
    {
        Clone(ThisTier.Borrowed);
        var pair = Tuple(f.Margin, f.Int32);
        var p = Bound(Parameter("p", pair, tier));
        var q = Local("q", pair, OwnershipKind.Owned);
        var pass = Passing([p.Parameter!], [Declare(q, new CloneExpression(HandBuiltModel.Node(), Ref(p), copiesOwnedFields: true) { PendingInto = q })]);
        using var entered = Entered();

        Assert.Equal(expected, Diagnose(pass).Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData(OwnershipKind.Frozen, "MIST0231")]
    [InlineData(OwnershipKind.Borrowed, null)]
    public void ACopyALendMakesAtAConstructionNeedsWhatItsSlotsClonesNeedOfItsSource(OwnershipKind tier, string? expected)
    {
        Clone(ThisTier.Borrowed);
        var p = Bound(Parameter("p", f.Margin, tier));
        var pass = Passing([p.Parameter!], [Run(new NewExpression(HandBuiltModel.Node(), f.Counter, [Copy(Ref(p))], null, [], [f.Margin]))]);

        var found = f.Model.Analyze(new TierAnalyzer(), pass.Body!, owner: f.Counter, member: pass);

        Assert.Equal(expected, found.SingleOrDefault()?.Number.Value);
    }

    private Method Passing(List<Parameter> parameters, Statement[] statements)
    {
        var pass = new Method("Pass", f.Void, parameters, DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = f.Counter,
            Body = HandBuiltModel.Block(statements),
        };
        f.Counter.MethodsList.Add(pass);
        return pass;
    }

    private List<Diagnostic> Diagnose(Method member)
    {
        return [.. new IProgramAnalyzer[] { new TierAnalyzer(), new TierInferenceAnalyzer() }.SelectMany(analyzer => f.Model.Analyze(analyzer, member.Body!, owner: f.Counter, member: member))];
    }

    private IDisposable Entered()
    {
        f.Margin.DerivedClone = new Method("Clone", f.Margin, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = f.Margin, IsDerivedClone = true };
        f.Model.Model.Clones = f.Clones();
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.AddRange(f.Types.OfType<DeclaredType>());
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        return FlowGraphs.Enter(f.Model.Model);
    }

    private (Expression Lent, Parameter Given) Element(OwnershipKind tier)
    {
        var pair = Tuple(f.Margin, f.Int32);
        var bound = Bound(Parameter("p", pair, tier));
        return (Access(Ref(bound), pair.PositionalFields[0]), bound.Parameter!);
    }

    private SwitchExpression Selection(Expression first, Expression second)
    {
        return new SwitchExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(f.Int32, 0L),
            [new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), null, first),
                new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), null, second)], first.Type);
    }

    private static (Expression Lent, Parameter Given) Banged((Expression Lent, Parameter Given) source)
    {
        return (new ResultIdentityExpression(HandBuiltModel.Node(), source.Lent), source.Given);
    }

    private static CloneExpression Copy(Expression source)
    {
        return new CloneExpression(HandBuiltModel.Node(), source, copiesOwnedFields: true);
    }

    private static (Expression Lent, Parameter Given) ReadonlyRef(string name, IMistType type)
    {
        var given = new Parameter(name, type, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted));
        return (Ref(new LocalVariable(name, type) { Parameter = given, IsRef = true }), given);
    }

    private (Expression Lent, Parameter Given) Holding(ClassType? holder, Field? slot, OwnershipKind tier)
    {
        var bound = Bound(Parameter(holder is null ? "p" : "h", (IMistType?)holder ?? f.Margin, tier));
        return (slot is null ? Ref(bound) : Access(Ref(bound), slot), bound.Parameter!);
    }

    private void Clone(ThisTier? tier)
    {
        f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], DeclarationFragments.Public with { IsOwned = true })
        {
            DeclaringType = f.Engine,
            DeclaredThisTier = tier,
            Body = HandBuiltModel.Block(new ReturnStatement(New(f.Engine), f.Engine)),
        });
    }
}