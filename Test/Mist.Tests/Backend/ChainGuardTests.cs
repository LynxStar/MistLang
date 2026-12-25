using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ChainGuardTests
{
    private const string Ends = "ǀends";
    private const string Entered = "ǀentered";
    private const string Present = @"MistOwnership\.Present(?:<Token>)?";
    private static readonly ParameterModifier Frozen = new(IsReadonly: false, IsRef: false, OwnershipKind.Frozen);

    private readonly LifetimeFragments f = new();
    private readonly ClassType parent = HandBuiltModel.Class("Parent");
    private readonly Parameter owned;

    public ChainGuardTests()
    {
        owned = LifetimeFragments.Owned("a", f.Token);
    }

    [Theory]
    [InlineData("switch")]
    [InlineData("coalesce")]
    public void AFreshLeafOfALentSelectionEndsAsTheBodyBegins(string selection)
    {
        var emitted = Emit(Chaining(parent, [], Lending(), f.Selected(selection, f.New(1), f.New(2))));

        var held = Assert.Single(Regex.Matches(emitted, $@" : base\({Present}\(.*new Token\(2\).*, out var (?<held>__e\d+)\)\)\s*\{{\s*(?<first>[^\n]*)"));
        Assert.Equal($"{held.Groups["held"].Value}.Drop();", held.Groups["first"].Value.Trim());
    }

    [Fact]
    public void ASelectionBetweenAParameterAndAFreshLeafEndsTheLeafOnlyWhereItWasMade()
    {
        var emitted = Emit(Chaining(parent, [owned], Lending(), f.Selected("switch", LifetimeFragments.Ref(owned), f.New(2))));

        var clause = Assert.Single(Regex.Matches(emitted, @" : base\(__ChainArgument\d+\((?:\w+, )+out var (?<temp>__e\d+), out var (?<made>__e\d+)\)\)\s*\{\s*if \(\k<made>\)\s*\{\s*\k<temp>\.Drop\(\);"));
        Assert.Contains($"MistOwnership.Taken({clause.Groups["temp"].Value} = new Token(2), ref {clause.Groups["made"].Value})", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AConstructorThatIsLentAChainedTemporaryEndsItWhereItsOwnBodyThrows()
    {
        var chained = Declared(parent, Lending());
        var source = Chaining(chained, [], f.New(1));
        using var guards = Guarding(source);

        var target = Emit(chained);

        Assert.Matches(@"\bParent\(Token t\) : this\(t, default\(MistOwnership\.LentEnds\)\)", target);
        Assert.Matches($@"\bParent\(Token t, MistOwnership\.LentEnds {Ends}\)\s*\{{\s*try\s*\{{\s*\}}\s*catch\s*\{{\s*{Ends}\.End\(\);\s*throw;", target);
        Assert.Matches($@" : base\({Present}\(new Token\(1\), out var (?<held>__e\d+)\), new MistOwnership\.LentEnds\(\(\) => \{{ \k<held>\.Drop\(\); \}}\)\)\s*\{{\s*\k<held>\.Drop\(\);", Emit(source));
    }

    [Fact]
    public void AParameterTheClauseStillHoldsEndsWhereTheChainedConstructorThrows()
    {
        var chained = Declared(parent, new Parameter("n", f.Int32));
        var source = Chaining(chained, [owned], HandBuiltModel.Literal(f.Int32, 3));
        using var guards = Guarding(source);

        Assert.Contains(" : base(3, new MistOwnership.LentEnds(() => { a.Drop(); }))", Emit(source), StringComparison.Ordinal);
    }

    [Fact]
    public void AGuardedConstructorHandsWhatItWasPassedOnToTheOneItChainsTo()
    {
        var middle = HandBuiltModel.Class("Middle", parent);
        var deepest = Declared(parent, new Parameter("n", f.Int32));
        var between = new Constructor("Middle", middle, [Lending()], new MemberModifiers())
        {
            DeclaringType = middle,
            ChainKind = ConstructorChainKind.Base,
            ChainedConstructor = deepest,
            ChainParameterTypes = [f.Int32],
            Body = HandBuiltModel.Block(),
        };
        between.ChainArgumentsList.Add(f.Call(f.Risky));
        middle.ConstructorsList.Add(between);
        var source = Chaining(between, [], f.New(1));
        using var guards = Guarding(source);

        var emitted = Emit(between);

        var host = Assert.Single(Regex.Matches(emitted, $@" : base\((?<host>__ChainArgument\d+)\({Ends}\), {Ends}\)")).Groups["host"].Value;
        Assert.Matches($@"static int {host}\(MistOwnership\.LentEnds {Ends}\)\s*\{{\s*try\s*\{{\s*return Sink\.Risky\(\);\s*\}}\s*catch\s*\{{\s*{Ends}\.End\(\);\s*throw;", emitted);
        Assert.True(ChainGuards.Guards(deepest));
    }

    [Theory]
    [InlineData("lent", true)]
    [InlineData("taken", false)]
    [InlineData("lent to a constructor from outside the program", false)]
    [InlineData("lent to a constructor that packs its arguments", true)]
    public void OnlyAConstructorOfTheProgramReachedWhileSomethingIsOwedIsGuarded(string shape, bool guarded)
    {
        var parameter = shape == "taken" ? LifetimeFragments.Owned("t", f.Token) : Lending();
        parameter.IsFlattened = shape.EndsWith("arguments", StringComparison.Ordinal);
        var chained = Declared(parent, parameter);
        var source = Chaining(chained, [], f.New(1));
        if(shape.EndsWith("program", StringComparison.Ordinal))
        {
            using var _ = ChainGuards.Enter([(ConcreteType)source.DeclaringType!]);
            Assert.Equal(guarded, ChainGuards.Guards(chained));
            return;
        }

        using var guards = Guarding(source);
        Assert.Equal(guarded, ChainGuards.Guards(chained));
    }

    [Fact]
    public void OwnedParametersEndInReverseWhereABaseNoClauseNamesThrows()
    {
        var middle = HandBuiltModel.Class("Middle", parent);
        var derived = HandBuiltModel.Class("Derived", middle);
        _ = Declared(parent);
        var between = Declared(middle);
        var source = Declared(derived, owned, LifetimeFragments.Owned("b", f.Token));
        using var guards = Guarding(parent, middle, derived);

        Assert.Contains("Derived(Token a, Token b) : base(new MistOwnership.LentEnds(() => { b.Drop(); a.Drop(); }))", Emit(source), StringComparison.Ordinal);
        Assert.Contains($"Middle(MistOwnership.LentEnds {Ends}) : base({Ends})", Emit(between), StringComparison.Ordinal);
    }

    [Fact]
    public void ARelevantStructEndsWhereTheChainedConstructorThrowsOnlyIfItWasConstructed()
    {
        var counted = f.RelevantStruct("Counted");
        var chained = Declared(parent);
        var derived = HandBuiltModel.Class("Derived", parent);
        var source = Declared(derived, new Parameter("n", f.Int32), new Parameter("s", counted));
        using var guards = Guarding(parent, derived);

        var emitted = Emit(source);

        Assert.True(ChainGuards.Guards(chained));
        Assert.Matches(@" : base\(new MistOwnership\.LentEnds\(\(\) => \{ if \(ǀconstructionCall\.HasArgument\(1\)\) \{ s\.\w*Drop\(.*\); \} \}\)\)", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALaterArgumentThatThrowsEndsARelevantStructItDoesNotRead(bool reads)
    {
        var counted = f.RelevantStruct("Counted");
        var held = new Parameter("s", counted);
        var measure = new Method("Measure", f.Int32, [new Parameter("c", counted)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var chained = Declared(parent, new Parameter("n", f.Int32));
        var source = Chaining(chained, [held], reads ? f.Call(measure, LifetimeFragments.Ref(held)) : f.Call(f.Risky));

        var emitted = Emit(source);

        Assert.Equal(!reads, Regex.IsMatch(emitted, @"__ChainArgument\d+\(MistConstruction\.Call ǀconstructionCall, Counted s\)[\s\S]*catch\s*\{\s*if \(ǀconstructionCall\.HasArgument\(0\)\) \{ s\.\w*Drop\("));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARefStructEndsWhereTheChainedConstructorThrows(bool lent)
    {
        var chained = Declared(parent, lent ? new Parameter("t", f.Lease, Frozen) : new Parameter("n", f.Int32));
        var source = lent
            ? Chaining(chained, [], new NewExpression(HandBuiltModel.Node(), f.Lease, [], null, [], []))
            : Chaining(chained, [LifetimeFragments.Owned("a", f.Lease)], HandBuiltModel.Literal(f.Int32, 3));
        using var guards = Guarding(source);

        var held = lent ? @"__e\d+" : "a";
        Assert.Matches($@"\(MistOwnership\.LentEnds\.Locate\(in {held}, out var (?<at>__e\d+)\) \? new MistOwnership\.LentEnds\(\(\) => \{{ "
            + @"MistOwnership\.Ended\(MistOwnership\.LentEnds\.At<Lease>\(\k<at>\), (?<value>__e\d+) => \{ \k<value>\.Drop\(\); \}\); \}\) : default\)", Emit(source));
    }

    [Fact]
    public void AHierarchyThatOwnsNothingKeepsItsImplicitChain()
    {
        var derived = HandBuiltModel.Class("Derived", parent);
        var chained = Declared(parent);
        var source = Declared(derived, new Parameter("n", f.Int32));
        using var guards = Guarding(parent, derived);

        Assert.DoesNotContain("LentEnds", Emit(chained) + Emit(source), StringComparison.Ordinal);
        Assert.DoesNotContain(": base(", Emit(source), StringComparison.Ordinal);
    }

    [Fact]
    public void AClauseLeavesItsEndsForExactlyTheInitializersThatMayThrow()
    {
        var risky = Initialized("Risky", f.Call(f.Risky));
        var literal = Initialized("Literal", HandBuiltModel.Literal(f.Int32, 1));
        var chained = Declared(parent, Lending());
        var source = Chaining(chained, [], f.New(1));
        using var guards = Guarding(source);

        Assert.Contains(".Drop(); }).Entering(1))", Emit(source), StringComparison.Ordinal);
        using(ChainGuards.Initializing(parent))
        {
            Assert.Contains("int Risky = MistOwnership.LentEnds.Initialized<int>(() => Sink.Risky());", Emit(risky), StringComparison.Ordinal);
            Assert.Contains("int Literal = 1;", Emit(literal), StringComparison.Ordinal);
        }

        Assert.Contains("int Risky = Sink.Risky();", Emit(risky), StringComparison.Ordinal);
    }

    [Fact]
    public void AClauseThatStaysInsideOneTypeLeavesInitializersToTheConstructorThatRunsThem()
    {
        _ = Initialized("Risky", f.Call(f.Risky));
        var last = Declared(parent, new Parameter("n", f.Int32));
        var first = new Constructor("Parent", parent, [Lending()], new MemberModifiers())
        {
            DeclaringType = parent,
            ChainKind = ConstructorChainKind.This,
            ChainedConstructor = last,
            ChainParameterTypes = [f.Int32],
            Body = HandBuiltModel.Block(),
        };
        first.ChainArgumentsList.Add(HandBuiltModel.Literal(f.Int32, 3));
        parent.ConstructorsList.Add(first);
        var source = Chaining(first, [], f.New(1));
        using var guards = Guarding(parent, (ConcreteType)source.DeclaringType!);

        Assert.DoesNotContain("Entering", Emit(source), StringComparison.Ordinal);
        Assert.Contains($" : this(3, {Ends}.Entering(1))", Emit(first), StringComparison.Ordinal);
    }

    [Fact]
    public void AStaticConstructorRunsBeforeTheEndsAreLeftForTheInitializers()
    {
        var chained = Declared(parent, Lending());
        parent.ConstructorsList.Add(new Constructor("Parent", parent, [], new MemberModifiers { IsStatic = true }) { DeclaringType = parent, Body = HandBuiltModel.Block() });
        var source = Chaining(chained, [], f.New(1));
        using var guards = Guarding(source);

        Assert.Matches(@"\.Entering\(0, \(\) => [\w.:]*RuntimeHelpers\.RunClassConstructor\(typeof\(Probe\.Parent\)\.TypeHandle\)\)\)", Emit(source));
    }

    [Fact]
    public void AGuardTakesAParamsCollectionWhole()
    {
        var chained = Declared(parent, Lending(), Collecting());
        var source = Chaining(chained, [], f.New(1), HandBuiltModel.Literal(f.Int32, 7), HandBuiltModel.Literal(f.Int32, 8));
        using var guards = Guarding(source);

        var target = Emit(chained);

        Assert.Contains("Parent(Token t, params int[] rest) : this(t, rest, default(MistOwnership.LentEnds))", target, StringComparison.Ordinal);
        Assert.Contains($"Parent(Token t, int[] rest, MistOwnership.LentEnds {Ends})", target, StringComparison.Ordinal);
        Assert.Contains("), (int[])[7, 8], new MistOwnership.LentEnds(", Emit(source), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ConstructorChainKind.None)]
    [InlineData(ConstructorChainKind.Base)]
    public void AGuardThatCollectsNothingIsPassedAnEmptyCollection(ConstructorChainKind written)
    {
        var chained = Declared(parent, Collecting());
        var derived = HandBuiltModel.Class("Derived", parent);
        var source = written == ConstructorChainKind.None ? Declared(derived, owned) : Chaining(chained, [owned]);
        using var guards = Guarding(parent, (ConcreteType)source.DeclaringType!);

        Assert.Contains(" : base((int[])[], new MistOwnership.LentEnds(() => { a.Drop(); }))", Emit(source), StringComparison.Ordinal);
    }

    [Fact]
    public void AGuardKeepsTheHiddenArgumentsOfItsConstructor()
    {
        var key = new TypeParameter("T", 0, new Scope(null), null);
        parent.TypeParametersList.Add(key);
        var chained = Declared(parent, Lending());
        chained.ContextBindingsList.Add(new ContextBinding(key, "value"));
        var source = Chaining(chained, [], f.New(1));
        using var guards = Guarding(source);

        var target = Emit(chained);

        Assert.Contains("Token t) : this(__context_0, t, default(MistOwnership.LentEnds))", target, StringComparison.Ordinal);
        Assert.Contains($"(System.Type __context_0, Token t, MistOwnership.LentEnds {Ends})", target, StringComparison.Ordinal);
    }

    [Fact]
    public void AStructEndsWhatItOwnsWhereTheBaseItCallsWithNothingThrows()
    {
        var ancestor = HandBuiltModel.Struct("Ancestor");
        var derived = HandBuiltModel.Struct("Derived");
        derived.BaseType = ancestor;
        ancestor.ConstructorsList.Add(new Constructor("Ancestor", ancestor, [], new MemberModifiers()) { DeclaringType = ancestor, Body = HandBuiltModel.Block() });
        var source = new Constructor("Derived", derived, [owned], new MemberModifiers()) { DeclaringType = derived, Body = HandBuiltModel.Block() };
        var writer = new CSharpWriter();

        StructInitEmitter.EmitChainCall(source, derived, new Dictionary<StructType, string> { [ancestor] = "__Ancestor_ctor" }, writer, new DiagnosticBag());

        Assert.Matches(@"^try\s*\{\s*__Ancestor_ctor\(\);\s*\}\s*catch\s*\{\s*a\.Drop\(\);\s*throw;", writer.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConstructorLeavesTheParametersItOwnsForItsOwnInitializers(bool isStruct)
    {
        ConcreteType declaring = isStruct ? HandBuiltModel.Struct("Taker") : HandBuiltModel.Class("Taker");
        _ = Initialized("Risky", f.Call(f.Risky), declaring);
        var source = Declared(declaring, owned, LifetimeFragments.Owned("b", f.Token));
        using var guards = Guarding(declaring);

        var emitted = Emit(source);

        Assert.Contains("public Taker(Token a, Token b) : this(a, b, new MistOwnership.LentEnds(() => { b.Drop(); a.Drop(); }).Entering(1))", emitted, StringComparison.Ordinal);
        Assert.Contains($"private Taker(Token a, Token b, MistOwnership.LentEnds {Entered})", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("nothing may throw")]
    [InlineData("nothing is owned")]
    [InlineData("another constructor runs the initializers")]
    public void AConstructorWithNothingToEndAheadOfItsBodyIsWrittenOnce(string shape)
    {
        _ = Initialized("Value", shape == "nothing may throw" ? HandBuiltModel.Literal(f.Int32, 1) : f.Call(f.Risky));
        var source = shape.StartsWith("another", StringComparison.Ordinal)
            ? Delegating(Declared(parent, owned, new Parameter("n", f.Int32)), LifetimeFragments.Ref(owned), HandBuiltModel.Literal(f.Int32, 1))
            : Declared(parent, shape == "nothing is owned" ? Lending() : owned);
        using var guards = Guarding(parent);

        Assert.DoesNotContain("LentEnds", Emit(source), StringComparison.Ordinal);
    }

    [Fact]
    public void AGuardedConstructorThatOwnsAParameterEndsBothForItsInitializers()
    {
        _ = Initialized("Risky", f.Call(f.Risky));
        var chained = Declared(parent, LifetimeFragments.Owned("t", f.Token));
        var kept = LifetimeFragments.Owned("b", f.Token);
        var source = Chaining(chained, [owned, kept], LifetimeFragments.Ref(owned));
        using var guards = Guarding(source);

        var target = Emit(chained);

        Assert.Contains($"Parent(Token t, MistOwnership.LentEnds {Ends}) : this(t, {Ends}, new MistOwnership.LentEnds(() => {{ t.Drop(); {Ends}.End(); }}).Entering(1))", target, StringComparison.Ordinal);
        Assert.Contains($"private Parent(Token t, MistOwnership.LentEnds {Ends}, MistOwnership.LentEnds {Entered})", target, StringComparison.Ordinal);
        Assert.Contains(" : base(a, new MistOwnership.LentEnds(() => { b.Drop(); }))", Emit(source), StringComparison.Ordinal);
    }

    [Fact]
    public void AnInitializerThatWaitsForTheBodyEndsWhatTheConstructorOwnsThere()
    {
        var witnessed = new TypeParameter("T", 0, new Scope(null), null);
        witnessed.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Default));
        parent.TypeParametersList.Add(witnessed);
        _ = Initialized("Risky", f.Call(f.Risky, new DefaultExpression(HandBuiltModel.Node(), witnessed)));
        var source = Declared(parent, owned);
        using var guards = Guarding(parent);

        var emitted = Emit(source);

        Assert.DoesNotContain("LentEnds", emitted, StringComparison.Ordinal);
        Assert.Matches(@"try\s*\{[^}]*this\.Risky = [^}]*\}\s*catch\s*\{\s*a\.Drop\(\);\s*throw;", emitted);
    }

    [Fact]
    public void AClauseWhoseBaseIsOutsideTheProgramLeavesItsEndsWithTheMethodThatCreatesTheObject()
    {
        var source = Chaining(Declared(parent, new Parameter("m", f.Int32), new Parameter("n", f.Int32)), [owned], f.Call(f.Risky), HandBuiltModel.Literal(f.Int32, 3));
        using var guards = GuardingOnly(source);

        var emitted = Emit(source);

        Assert.Matches($@" : base\(MistOwnership\.LentEnds\.Left<int>\(.*new MistOwnership\.LentEnds\(\(\) => \{{ a\.Drop\(\); {Ends}\.End\(\); \}}, {Ends}\.Creation\)\), 3\)\s*\{{\s*{Ends}\.Arrived\(\);", emitted);
        Assert.Matches(@"static Derived ǀnew_Derived\(Token a\)\s*\{\s*var (?<made>\w+) = new MistOwnership\.LentEnds\.Created\(\);\s*try\s*\{\s*return new Derived\(a, new MistOwnership\.LentEnds\(null, \k<made>\)\);\s*\}\s*catch\s*\{\s*\k<made>\.End\(\);\s*throw;", emitted);
        var creating = new CSharpWriter();
        BodyEmitter.EmitExpression(Creating(source, f.New(1)), creating, new DiagnosticBag());
        Assert.Equal("Probe.Derived.ǀnew_Derived(new Token(1))", creating.ToString().Trim());
    }

    [Fact]
    public void AClauseThatCannotThrowAheadOfAnOutsideBaseLeavesItsEndsAsItIsEntered()
    {
        var source = Chaining(Declared(parent, new Parameter("n", f.Int32)), [owned], HandBuiltModel.Literal(f.Int32, 3));
        using var guards = GuardingOnly(source);

        var emitted = Emit(source);

        Assert.Matches($@"Derived\(Token a, MistOwnership\.LentEnds {Ends}\) : this\(a, {Ends}, .*\.Leaving\(\)\)", emitted);
        Assert.Contains(" : base(3)", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARefStructIsPassedOverOnceTheFrameThatHoldsItHasGone(bool lent)
    {
        var lease = LifetimeFragments.Owned("r", f.Lease);
        var outside = Declared(parent, new Parameter("n", f.Int32));
        var source = lent
            ? Lending(Chaining(outside, [new Parameter("r", f.Lease, Frozen), owned], HandBuiltModel.Literal(f.Int32, 3)))
            : Chaining(outside, [lease, owned], f.Call(f.Risky));
        using var guards = GuardingOnly(source);

        var held = lent ? @"__e\d+" : "r";
        Assert.Matches($@"Locate\(in {held}, out var (?<at>__e\d+)\) \? new MistOwnership\.LentEnds\(\(\) => \{{ {(lent ? "" : @"a\.Drop\(\); ")}if \({Ends}\.Creation\?\.Unwound != true\) "
            + @"\{ MistOwnership\.Ended\(MistOwnership\.LentEnds\.At<Lease>\(\k<at>\), (?<value>__e\d+) => \{ \k<value>\.Drop\(\); \}\); \}", Emit(source));
    }

    [Fact]
    public void AHierarchyCreatesThroughOneMethodPerConstructorThatReachesAnOutsideBase()
    {
        var reaching = Chaining(Declared(parent, new Parameter("n", f.Int32)), [new Parameter("n", f.Int32)], f.Call(f.Risky));
        var leaf = HandBuiltModel.Class("Leaf", (ClassType)reaching.DeclaringType!);
        var source = new Constructor("Leaf", leaf, [owned], new MemberModifiers())
        {
            DeclaringType = leaf,
            ChainKind = ConstructorChainKind.Base,
            ChainedConstructor = reaching,
            ChainParameterTypes = [f.Int32],
            Body = HandBuiltModel.Block(),
        };
        source.ChainArgumentsList.Add(HandBuiltModel.Literal(f.Int32, 3));
        leaf.ConstructorsList.Add(source);
        using var guards = Guarding((ConcreteType)reaching.DeclaringType!, leaf);

        Assert.Equal("ǀnew_Leaf", ChainGuards.Factory(source));
        Assert.Null(ChainGuards.Factory(reaching));
        Assert.Contains($" : base(3, new MistOwnership.LentEnds(() => {{ a.Drop(); {Ends}.End(); }}, {Ends}.Creation))", Emit(source), StringComparison.Ordinal);
        Assert.Contains($"{Ends}.Arrived();", Emit(reaching), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("nothing is held")]
    [InlineData("the base is in the program")]
    [InlineData("the base is Object")]
    [InlineData("only a ref struct is held")]
    public void AConstructorIsCreatedDirectlyWhere(string shape)
    {
        var source = Chaining(Declared(shape == "the base is Object" ? new ClassType("Object", "System", new Scope(null), null, null) : parent),
            shape == "nothing is held" ? [new Parameter("n", f.Int32)] : [shape == "only a ref struct is held" ? LifetimeFragments.Owned("r", f.Lease) : owned]);
        using var guards = shape == "the base is in the program" ? Guarding(source) : GuardingOnly(source);

        Assert.Null(ChainGuards.Factory(source));
        Assert.DoesNotContain("ǀnew_", Emit(source), StringComparison.Ordinal);
    }

    [Fact]
    public void AHostedArgumentTakesAParamsCollectionAheadOfTheEnds()
    {
        var collected = Collecting();
        var source = Chaining(Declared(parent, new Parameter("n", f.Int32)), [owned, collected], f.Call(f.Lend, LifetimeFragments.Ref(collected)));
        using var guards = GuardingOnly(source);

        var emitted = Emit(source);

        Assert.Contains("Derived(Token a, params int[] rest)", emitted, StringComparison.Ordinal);
        Assert.Matches($@"static \w+ __ChainArgument\d+\(Token a, int\[\] rest, MistOwnership\.LentEnds {Ends}\)", emitted);
    }

    [Theory]
    [InlineData(Accessibility.Private, "private ")]
    [InlineData(Accessibility.Protected, "private protected ")]
    [InlineData(Accessibility.Public, "internal ")]
    public void AGuardIsNoMoreAccessibleThanItsConstructor(Accessibility declared, string emitted)
    {
        var constructor = new Constructor("Parent", parent, [], new MemberModifiers { Accessibility = declared });

        Assert.Equal(emitted, ChainGuards.Accessibility(constructor));
    }

    private Parameter Lending()
    {
        return new Parameter("t", f.Token, Frozen);
    }

    private Constructor Lending(Constructor chained)
    {
        var declaring = (ClassType)chained.DeclaringType!;
        var source = new Constructor(declaring.Name, declaring, [], new MemberModifiers())
        {
            DeclaringType = declaring,
            ChainKind = ConstructorChainKind.This,
            ChainedConstructor = chained,
            ChainParameterTypes = [f.Lease, f.Token],
            Body = HandBuiltModel.Block(),
        };
        source.ChainArgumentsList.AddRange([new NewExpression(HandBuiltModel.Node(), f.Lease, [], null, [], []), f.New(1)]);
        declaring.ConstructorsList.Add(source);
        return source;
    }

    private Parameter Collecting()
    {
        return new Parameter("rest", SizedSequenceTypes.ArrayOf(f.Int32, null)) { IsFlattened = true };
    }

    private Field Initialized(string name, Expression initializer, ConcreteType? declaring = null)
    {
        declaring ??= parent;
        var field = new Field(name, f.Int32, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = declaring, Initializer = initializer };
        declaring.FieldsList.Add(field);
        return field;
    }

    private IDisposable Guarding(Constructor source)
    {
        var types = new List<ConcreteType>();
        for(var constructor = source; constructor is not null; constructor = constructor.ChainedConstructor)
        {
            types.Add((ConcreteType)constructor.DeclaringType!);
        }

        return Guarding([.. types]);
    }

    private IDisposable GuardingOnly(Constructor source)
    {
        return Guarding((ConcreteType)source.DeclaringType!);
    }

    private static NewExpression Creating(Constructor constructor, params Expression[] arguments)
    {
        return new NewExpression(HandBuiltModel.Node(), (ConcreteType)constructor.DeclaringType!, [.. arguments], constructor, [], [.. constructor.ParametersList.Select(parameter => parameter.Type)]);
    }

    private IDisposable Guarding(params ConcreteType[] types)
    {
        f.AddSourceTypes([.. types]);
        return ChainGuards.Enter(types);
    }

    private static Constructor Declared(ConcreteType declaring, params Parameter[] parameters)
    {
        var constructor = new Constructor(declaring.Name, declaring, [.. parameters], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = declaring,
            Body = HandBuiltModel.Block(),
        };
        declaring.ConstructorsList.Add(constructor);
        return constructor;
    }

    private Constructor Delegating(Constructor chained, params Expression[] arguments)
    {
        var source = new Constructor("Parent", parent, [owned], new MemberModifiers())
        {
            DeclaringType = parent,
            ChainKind = ConstructorChainKind.This,
            ChainedConstructor = chained,
            ChainParameterTypes = [.. chained.ParametersList.Select(parameter => parameter.Type)],
            Body = HandBuiltModel.Block(),
        };
        source.ChainArgumentsList.AddRange(arguments);
        parent.ConstructorsList.Add(source);
        return source;
    }

    private static Constructor Chaining(ClassType target, List<Parameter> own, Parameter parameter, Expression argument)
    {
        return Chaining(Declared(target, parameter), own, argument);
    }

    private static Constructor Chaining(Constructor chained, List<Parameter> own, params Expression[] arguments)
    {
        var derived = HandBuiltModel.Class("Derived", (ClassType)chained.DeclaringType!);
        var source = new Constructor("Derived", derived, own, new MemberModifiers())
        {
            DeclaringType = derived,
            ChainKind = ConstructorChainKind.Base,
            ChainedConstructor = chained,
            ChainParameterTypes = [.. chained.ParametersList.Select(parameter => parameter.Type)],
            Body = HandBuiltModel.Block(),
        };
        source.ChainArgumentsList.AddRange(arguments);
        derived.ConstructorsList.Add(source);
        return source;
    }

    private static string Emit(Field field)
    {
        var writer = new CSharpWriter();
        FieldEmitter.Emit(field, inReadonlyType: false, writer, new DiagnosticBag());
        return writer.ToString();
    }

    private static string Emit(Constructor constructor)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        ConstructorEmitter.Emit(constructor, constructor.DeclaringType!, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}