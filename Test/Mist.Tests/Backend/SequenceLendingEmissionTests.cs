using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class SequenceLendingEmissionTests
{
    private readonly LifetimeFragments f = new();
    private readonly AbstractType sequence = Sequence("System.Collections.Generic", "IEnumerable");
    private readonly AbstractType query = Sequence("System.Linq", "IQueryable");

    [Theory]
    [InlineData(false, "source.ǀAny(MistConstruction.Remember<")]
    [InlineData(true, "MistConstruction.ǀAny(source, MistConstruction.Remember<")]
    public void AnyLendsItsPredicateTheElementsOfASequence(bool isStatic, string call)
    {
        var emitted = Emit(Call(Any(f.Shared, isStatic: isStatic), sequence, Lambda(f.Shared)));

        Assert.StartsWith(call, emitted, StringComparison.Ordinal);
        Assert.Matches(@"var (?<state>\S+) = \S+\.HasArgument\(0, item\);[\s\S]*if \(\k<state>\) \{ item\.Drop\(\);", emitted);
    }

    [Theory]
    [InlineData(false, "source.ǀAny")]
    [InlineData(true, "MistConstruction.ǀAny")]
    public void AGroupOfAnyLendsWhatItsCallWould(bool isStatic, string group)
    {
        var any = Any(f.Shared, isStatic: isStatic);
        var predicate = any.ParametersList[^1].Type;
        Expression receiver = isStatic ? new TypeReferenceExpression(HandBuiltModel.Node(), any.DeclaringType!) : Source(sequence);
        var type = new FunctionType(isStatic ? [sequence, predicate] : [predicate], f.Boolean);

        Assert.Equal(group, Emit(new FunctionReferenceExpression(HandBuiltModel.Node(), receiver, any, type)));
    }

    [Theory]
    [InlineData("All", "Enumerable")]
    [InlineData("Any", "Sequences")]
    public void OnlyTheAnyOfEnumerableLends(string name, string carrier)
    {
        Assert.StartsWith($"source.{name}(", Emit(Call(Any(f.Shared, name, carrier), sequence, Lambda(f.Shared))), StringComparison.Ordinal);
    }

    [Fact]
    public void ACopyOfARelevantStructIsReleasedByThePredicate()
    {
        var packed = f.RelevantStruct("Packed");

        Assert.StartsWith("source.Any(", Emit(Call(Any(packed), sequence, Lambda(packed))), StringComparison.Ordinal);
    }

    [Fact]
    public void AnElementOfAUnionIsLentByItsPayload()
    {
        var union = f.Model.Interner.GetOrCreateUnionType([f.Shared, f.RelevantStruct("Packed")]);

        var emitted = Emit(Call(Any(union), sequence, Lambda(union)));

        Assert.StartsWith("source.ǀAny(", emitted, StringComparison.Ordinal);
        Assert.Contains(".HasArgument(0, item.Payload)", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "source.Any(")]
    [InlineData(true, "source.ǀAny(")]
    public void AnOpenElementIsLentWhereAPredicateTakesARelevantReference(bool relevant, string call)
    {
        var open = new TypeParameter("T", 0, new Scope(f.Sink.Scope), null);
        var predicate = Lambda(relevant ? f.Shared : f.Plain);

        Assert.StartsWith(call, Emit(Call(Any(open), sequence, Ref(f.Local("test", new FunctionType([open], f.Boolean)))), predicate), StringComparison.Ordinal);
    }

    [Fact]
    public void AQueryKeepsItsLambdaATreeBesideACallThatLends()
    {
        var take = Matches();
        var item = f.Local("item", f.Shared);
        var inner = Call(Any(f.Shared), sequence, Lambda(f.Shared));
        var lambda = Lambda(item, new BinaryExpression(HandBuiltModel.Node(), f.Call(take, Ref(item)), BinaryOperatorKind.LogicalAnd, inner, f.Boolean));

        var emitted = Emit(Call(Any(f.Shared), query, lambda), Call(Any(f.Shared), sequence, Lambda(f.Shared)));

        Assert.DoesNotContain("MistConstruction", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("ǀAny", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, true, @"new \S+\(\)\.ǀAnyHeld\(\(Probe\.Shared held\) => test\(held\)\)")]
    [InlineData(true, true, @"MistConstruction\.ǀAnyHeld\(new \S+\(\), \(Probe\.Shared held\) => test\(held\)\)")]
    [InlineData(false, false, @"new \S+\(\)\.ǀAnyHeld\(\(Probe\.Shared held\) => MistConstruction\.Within\((?<call>\w+) => \S*Matches\(\k<call>, \k<call>\.Argument\(0, MistConstruction\.ReadFromClr<Probe\.Shared>\(held\)\)\)\)\)")]
    public void AnAnyWithinAQueryMarksTheElementItsLambdaPassesOn(bool isStatic, bool isDelegate, string nested)
    {
        var held = f.Local("held", f.Shared);
        var inner = Call(Any(f.Shared, isStatic: isStatic), sequence, Lambda(held, Passing(isDelegate, Ref(held))), Made(sequence));

        Assert.Matches($@"^source\.Any\(\(Probe\.Shared item\) => {nested}\)$", Emit(Call(Any(f.Shared), query, Lambda(f.Local("item", f.Shared), inner))));
    }

    [Theory]
    [InlineData("List", false, true)]
    [InlineData("List", true, false)]
    [InlineData("ICollection", false, true)]
    [InlineData("IReadOnlyCollection", true, false)]
    public void ACollectionInAQueryLendsOnlyTheElementAGatedCallReceives(string name, bool isStatic, bool isDelegate)
    {
        var any = isStatic ? "System.Linq.Enumerable.Any(source, " : "source.Any(";
        var passed = isDelegate ? @"test\(MistConstruction\.ǀHeld\(held\)\)"
            : @"MistConstruction\.Within\((?<call>\w+) => \S*Matches\(\k<call>, \k<call>\.Argument\(0, MistConstruction\.ReadFromClr<Probe\.Shared>\(MistConstruction\.ǀHeld\(held\)\)\)\)\)";

        Assert.Matches($@"^source\.Any\(\(Plain item\) => {Regex.Escape(any)}\(Probe\.Shared held\) => skip \|\| {passed}\)\)$",
            Gated(Collection(name, f.Shared), isStatic, isDelegate));
    }

    [Theory]
    [InlineData(true, @"source\.Any\(\(Probe\.Shared held\) => skip \|\| test\(MistConstruction\.ǀHeld\(held, source\)\)\)")]
    [InlineData(false, @"new \S+\(\)\.ǀAnyHeld\(\(Probe\.Shared held\) => skip \|\| test\(held\)\)")]
    public void AnUnknownSequenceInAQueryIsAskedAgainOnlyWhereReadingItRunsNoCode(bool isRepeatable, string nested)
    {
        Assert.Matches($@"^source\.Any\(\(Plain item\) => {nested}\)$", Gated(sequence, isStatic: false, isDelegate: true, isRepeatable ? null : Made(sequence)));
    }

    [Theory]
    [InlineData(true, "source.Any((Probe.Shared held) => skip || test(MistConstruction.ǀHeld(held, source)))")]
    [InlineData(false, "source.ǀAnyHeld((Probe.Shared held) => skip || test(held))")]
    public void AnUnknownSequenceInAQueryIsAskedAgainOnlyWhereEveryWriteStoresACollection(bool isCollection, string nested)
    {
        var source = Source(sequence);
        var write = new AssignmentExpression(HandBuiltModel.Node(), source, Source(isCollection ? Collection("List", f.Shared) : sequence), sequence);

        Assert.Equal($"source.Any((Plain item) => {nested})", Gated(sequence, isStatic: false, isDelegate: true, source, write));
    }

    [Theory]
    [InlineData(false, "source.Any((Probe.Shared held) => source.Contains(held) && test(MistConstruction.ǀHeld(held)))")]
    [InlineData(true, "source.ǀAnyHeld((Probe.Shared held) => source.Contains(held) && test(held))")]
    public void AClrCallBesideTheGatedCallKeepsThePlainElementUnlessItMayHandItBack(bool isCompared, string nested)
    {
        if(isCompared)
        {
            var comparable = new AbstractType("IEquatable", "System", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
            comparable.MethodsList.Add(new Method("Equals", f.Boolean, [new Parameter("other", f.Shared)], default));
            f.Shared.BaseAbstractTypes.Add(comparable);
            f.Shared.MethodsList.Add(new Method("Equals", f.Boolean, [new Parameter("other", f.Shared)], default) { DeclaringType = f.Shared });
        }

        var held = f.Local("held", f.Shared);
        var found = new BinaryExpression(HandBuiltModel.Node(), Call(Any(f.Shared, "Contains"), sequence, Ref(held)), BinaryOperatorKind.LogicalAnd,
            Passing(isDelegate: true, Ref(held)), f.Boolean);

        var emitted = Emit(Call(Any(f.Plain), query, Lambda(f.Local("item", f.Plain), Call(Any(f.Shared), Collection("List", f.Shared), Lambda(held, found)))));

        Assert.Equal($"source.Any((Plain item) => {nested})", emitted);
    }

    [Fact]
    public void AnAnyWithinAQueryMarksAUnionElementByItsPayload()
    {
        var union = f.Model.Interner.GetOrCreateUnionType([f.Shared, f.Text]);
        var held = f.Local("held", union);
        var test = new InvocationExpression(HandBuiltModel.Node(), Ref(f.Local("test", new FunctionType([union], f.Boolean))), [Ref(held)], f.Boolean, null, null);

        var emitted = Emit(Call(Any(f.Plain), query, Lambda(f.Local("item", f.Plain), Call(Any(union), sequence, Lambda(held, test)))));

        Assert.EndsWith("test(held), static union => union.Payload))", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAnyWithinAQueryStaysOnEnumerableWhereNoMistCodeReceivesTheElement(bool passesOther)
    {
        var item = f.Local("item", f.Shared);
        var held = f.Local("held", f.Shared);
        var received = passesOther ? Passing(isDelegate: true, Ref(item)) : Call(Any(f.Shared, "Contains"), sequence, Ref(held));

        var emitted = Emit(Call(Any(f.Shared), query, Lambda(item, Call(Any(f.Shared), sequence, Lambda(held, received)))));

        Assert.StartsWith("source.Any((Probe.Shared item) => source.Any((Probe.Shared held) => ", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("MistConstruction", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, @"^source\.Any\(\(Plain item\) => MistConstruction\.Within\((?<call>\w+) => \S*Sink\.Matches\(\k<call>, \k<call>\.Argument\(0, MistConstruction\.Read<Probe\.Shared>\(\S*Held, false\)\)\)\)\)$")]
    [InlineData(true, @"^source\.Any\(\(Plain item\) => MistConstruction\.Within\((?<call>\w+) => MistConstruction\.Invoke<.+>\(\k<call>, test, \k<call>\.Argument\(0, .*Read<Probe\.Shared>\(\S*Held, false\)\)+, static \(target, args\) => target\(args\)\)\)\)$")]
    public void AQueryStatesTheFieldItPassesAndStaysATree(bool isDelegate, string tree)
    {
        Assert.Matches(tree, Emit(Call(Any(f.Shared), query, Lambda(f.Local("item", f.Plain), Passing(isDelegate, Held())))));
    }

    [Fact]
    public void AQueryTakingATypeTheProgramPassesAliasesOfStaysADelegate()
    {
        var emitted = Emit(Call(Any(f.Shared), query, Lambda(f.Local("item", f.Shared), Passing(isDelegate: false, Held()))));

        Assert.StartsWith("source.Any(MistConstruction.Remember<", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("Within", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAliasPassedAsAnIndexOrToAnOpenParameterLeavesAQueryATree(bool open)
    {
        var opened = Opened();
        var element = open ? opened.ParametersList[0].Type : f.Shared;
        var item = f.Local("item", element);
        var lambda = Lambda(item, f.Call(open ? opened : Matches(), Ref(item)));

        var emitted = Emit(Call(Any(element), query, lambda), open ? f.Call(opened, Held()) : Indexed(Held()));

        Assert.StartsWith("source.Any((", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("MistConstruction", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AQueryReleasingAFreshValueStaysADelegateWhereTheProgramPassesAliases()
    {
        var lambda = Lambda(f.Local("item", f.Shared), Passing(isDelegate: false, Made(f.Shared)));

        Assert.StartsWith("source.Any(MistConstruction.Remember<", Emit(Call(Any(f.Shared), query, lambda), Passing(isDelegate: false, Held())), StringComparison.Ordinal);
    }

    [Fact]
    public void AQueryPassingAChosenFieldStatesItAsAnyOtherLambda()
    {
        var chosen = new CoalesceExpression(HandBuiltModel.Node(), Held(), Held(), f.Shared);

        var emitted = Emit(Call(Any(f.Shared), query, Lambda(f.Local("item", f.Plain), Passing(isDelegate: true, chosen))));

        Assert.Contains("MistConstruction.Begin(out var ", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("Within", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false, "test(MistConstruction.ǀHeld(held, box.Items))")]
    [InlineData(false, true, null)]
    [InlineData(true, false, "test(MistConstruction.ǀHeld(held, box.Items))")]
    [InlineData(true, true, null)]
    public void AWriteThroughAnAbstractPropertyReachesThePropertyThatAnswersIt(bool isGeneric, bool isLazy, string? passed)
    {
        var slots = new AbstractType(isGeneric ? "Slots<>" : "Slots", "Probe", new Scope(null), null, null) { Assembly = f.Sink.Assembly };
        IMistType stored = sequence;
        MistType conformed = slots;
        if(isGeneric)
        {
            slots.TypeParametersList.Add(new TypeParameter("T", 0, slots.Scope, slots));
            (stored, conformed) = (slots.TypeParametersList[0], new ConstructedType(slots, [sequence]));
        }

        var slot = Items(slots, stored);
        slots.PropertiesList.Add(slot);
        f.Box.BaseAbstractTypes.Add(conformed);
        var items = Items(f.Box, sequence);

        AssertAsked(passed, Gated(sequence, isStatic: false, isDelegate: true, Read(f.Local("box", f.Box), items), Write(Read(f.Local("slots", conformed), slot), isLazy)));
    }

    [Theory]
    [InlineData(true, false, "test(MistConstruction.ǀHeld(held, box.Items))")]
    [InlineData(false, false, null)]
    [InlineData(true, true, null)]
    public void AConstructorsWriteCountsUnlessItInitializesItsOwnObject(bool isOwn, bool isDeferred, string? passed)
    {
        var items = Items(f.Box, sequence);
        Expression target = isOwn ? new PropertyReferenceExpression(HandBuiltModel.Node(), items) : Read(f.Local("other", f.Box), items);
        var write = Run(Write(target, isLazy: true));
        f.Box.ConstructorsList.Add(new Constructor("Box", f.Box, [], default)
        {
            DeclaringType = f.Box,
            Body = isDeferred ? HandBuiltModel.Block(Run(f.Lambda(HandBuiltModel.Block(write)))) : HandBuiltModel.Block(write),
        });

        AssertAsked(passed, Gated(sequence, isStatic: false, isDelegate: true, Read(f.Local("box", f.Box), items)));
    }

    [Theory]
    [InlineData("type", true)]
    [InlineData("not type", true)]
    [InlineData("cast", true)]
    [InlineData("comparison", true)]
    [InlineData("operator", false)]
    [InlineData("conversion", false)]
    public void ATestOrBuiltInCastBesideTheGatedCallLeavesTheElementUnmarked(string use, bool staysPlain)
    {
        var node = HandBuiltModel.Node();
        var held = f.Local("held", f.Shared);
        var type = new TypeTestPattern(node, f.Shared, binding: null);
        var conversion = HandBuiltModel.Conversion(f.Shared, f.Shared, f.Plain);
        var cast = new CastExpression(node, Ref(held), f.Plain, use == "conversion" ? [new ConversionFunction(conversion, f.Shared, f.Plain)] : [], f.Plain);
        Expression used = use switch
        {
            "type" => new IsPatternExpression(node, Ref(held), type, f.Boolean),
            "not type" => new IsPatternExpression(node, Ref(held), new NegatedPattern(node, f.Shared, type), f.Boolean),
            "cast" or "conversion" => new MemberAccessExpression(node, cast, "Ready", f.Boolean),
            _ => new BinaryExpression(node, cast, BinaryOperatorKind.Equal, Ref(f.Local("known", f.Plain)), f.Boolean)
            {
                Operator = use == "operator" ? new Operator(OperatorKind.EqualEqual, f.Boolean, [new Parameter("a", f.Plain), new Parameter("b", f.Plain)], default) { DeclaringType = f.Plain } : null,
            },
        };

        var emitted = Emit(Nested(Collection("List", f.Shared), held, new BinaryExpression(node, used, BinaryOperatorKind.LogicalAnd, Passing(isDelegate: true, Ref(held)), f.Boolean)));

        AssertAsked(staysPlain ? "test(MistConstruction.ǀHeld(held))" : null, emitted);
    }

    [Theory]
    [InlineData("Where", true)]
    [InlineData("OrderBy", true)]
    [InlineData("OfType", true)]
    [InlineData("Cast", false)]
    public void AnAnyOverAnOperatorThatIsAlwaysLazyStaysOnEnumerable(string name, bool isLazy)
    {
        var made = new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), Source(sequence), name, sequence),
            [], sequence, Any(f.Shared, name), []);

        var emitted = Gated(sequence, isStatic: false, isDelegate: true, made);

        Assert.DoesNotContain("ǀHeld", emitted, StringComparison.Ordinal);
        AssertAsked(isLazy ? "test(held)" : null, emitted);
    }

    [Fact]
    public void AHeldElementIsMarkedBeforeAnotherElementIsRead()
    {
        var other = f.Local("other", f.Shared);
        var held = f.Local("held", f.Shared);
        var both = new InvocationExpression(HandBuiltModel.Node(), Ref(f.Local("both", new FunctionType([f.Shared, f.Shared], f.Boolean))), [Ref(other), Ref(held)], f.Boolean, null, null);

        var emitted = Emit(Call(Any(f.Shared), query, Lambda(other, Call(Any(f.Shared), Collection("List", f.Shared), Lambda(held, both)))));

        Assert.Contains("both(MistConstruction.ǀAfter(other, MistConstruction.ǀHeld(held)), MistConstruction.ǀHeld(held))", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACapturedLazySequenceBesideTheGatedCallMarksTheElementFirst(bool isLazy)
    {
        var held = f.Local("held", f.Shared);
        var known = Call(Any(f.Shared), isLazy ? new ConstructedType(Enumerable(), [f.Shared]) : Collection("List", f.Shared), Lambda(f.Local("item", f.Shared), f.Condition()));
        var found = new BinaryExpression(HandBuiltModel.Node(), known, BinaryOperatorKind.LogicalAnd, Passing(isDelegate: true, Ref(held)), f.Boolean);

        AssertAsked(isLazy ? null : "test(MistConstruction.ǀHeld(held))", Emit(Nested(Collection("List", f.Shared), held, found)));
    }

    [Theory]
    [InlineData("delegate", true, "MistConstruction.ǀAfter(check, MistConstruction.ǀHeld(held))() && test(MistConstruction.ǀHeld(held))")]
    [InlineData("delegate", false, "check() && test(MistConstruction.ǀHeld(held))")]
    [InlineData("held delegate", true, null)]
    [InlineData("quiet method", true, "test(MistConstruction.ǀHeld(held))")]
    [InlineData("calling method", true, null)]
    [InlineData("calling method", false, "test(MistConstruction.ǀHeld(held))")]
    [InlineData("abstract method", true, null)]
    [InlineData("lazy numbers", true, null)]
    [InlineData("stored numbers", true, "test(MistConstruction.ǀHeld(held))")]
    public void ACallThatMayReleaseTheElementFindsItMarked(string use, bool programReleases, string? passed)
    {
        var node = HandBuiltModel.Node();
        var held = f.Local("held", f.Shared);
        var hidden = new FunctionType([], f.Boolean);
        var check = new InvocationExpression(node, Ref(f.Local("check", hidden)), [], f.Boolean, null, null);
        var slots = new AbstractType("Slots", "Probe", new Scope(null), null, null) { Assembly = f.Sink.Assembly };
        Expression before = use switch
        {
            "delegate" => check,
            "held delegate" => new InvocationExpression(node, Ref(new Field("Check", hidden, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink }), [], f.Boolean, null, null),
            "quiet method" => f.Call(Asked(f.Sink, new LiteralExpression(node, true, f.Boolean))),
            "calling method" => f.Call(Asked(f.Sink, check)),
            "abstract method" => f.Call(Asked(slots, new LiteralExpression(node, true, f.Boolean))),
            _ => Call(Any(f.Int32, "Contains"), use == "lazy numbers" ? new ConstructedType(Enumerable(), [f.Int32]) : Collection("List", f.Int32), Ref(f.Local("number", f.Int32))),
        };
        var found = new BinaryExpression(node, before, BinaryOperatorKind.LogicalAnd, Passing(isDelegate: true, Ref(held)), f.Boolean);
        Expression[] others = programReleases ? [Call(Any(f.Shared, "Where"), sequence, Lambda(f.Shared))] : [];

        AssertAsked(passed, Emit(Nested(Collection("List", f.Shared), held, found), others));
    }

    [Fact]
    public void ACallReadingAnotherHeldElementMarksTheOuterOneThroughIt()
    {
        var held = f.Local("held", f.Shared);
        var inner = f.Local("inner", f.Shared);
        var nested = Call(Any(f.Shared), Collection("List", f.Shared), Lambda(inner, Passing(isDelegate: true, Ref(inner))));
        var found = new BinaryExpression(HandBuiltModel.Node(), nested, BinaryOperatorKind.LogicalAnd, Passing(isDelegate: true, Ref(held)), f.Boolean);

        var emitted = Emit(Nested(Collection("List", f.Shared), held, found), Call(Any(f.Shared, "Where"), sequence, Lambda(f.Shared)));

        AssertAsked("test(MistConstruction.ǀHeld(MistConstruction.ǀAfter(inner, MistConstruction.ǀHeld(held))))", emitted);
    }

    private Method Asked(MemberType owner, Expression answer)
    {
        var asked = new Method("Asked", f.Boolean, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(Return(answer)),
            DeclarationNode = HandBuiltModel.Node(),
        };
        owner.MethodsList.Add(asked);
        return asked;
    }

    private static void AssertAsked(string? passed, string emitted)
    {
        Assert.Equal(passed is null, emitted.Contains("ǀAnyHeld", StringComparison.Ordinal));
        Assert.Contains(passed ?? "test(held)", emitted, StringComparison.Ordinal);
    }

    private InvocationExpression Nested(IMistType source, LocalVariable held, Expression predicate)
    {
        return Call(Any(f.Plain), query, Lambda(f.Local("item", f.Plain), Call(Any(f.Shared), source, Lambda(held, predicate))));
    }

    private AssignmentExpression Write(Expression target, bool isLazy)
    {
        return new AssignmentExpression(HandBuiltModel.Node(), target, Source(isLazy ? sequence : Collection("List", f.Shared)), sequence);
    }

    private static MemberAccessExpression Read(LocalVariable owner, Property property)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), Ref(owner), property.Name, property.Type, member: new PropertyResult(property, property.DeclaringType!, []));
    }

    private Property Items(MemberType owner, IMistType type)
    {
        var items = new Property("Items", type, new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { Accessibility = Accessibility.Public, IsAuto = true },
            Setter = new PropertyAccessor { Accessibility = Accessibility.Public, IsAuto = true },
        };
        if(ReferenceEquals(owner, f.Box))
        {
            f.Box.PropertiesList.Add(items);
            f.AddSourceTypes(f.Box);
        }

        return items;
    }

    private string Gated(IMistType source, bool isStatic, bool isDelegate, Expression? made = null, params Expression[] others)
    {
        var held = f.Local("held", f.Shared);
        var gate = new BinaryExpression(HandBuiltModel.Node(), Ref(f.Local("skip", f.Boolean)), BinaryOperatorKind.LogicalOr, Passing(isDelegate, Ref(held)), f.Boolean);
        return Emit(Call(Any(f.Plain), query, Lambda(f.Local("item", f.Plain), Call(Any(f.Shared, isStatic: isStatic), source, Lambda(held, gate), made))), others);
    }

    private static ConstructedType Collection(string name, IMistType element)
    {
        var isInterface = name != "List";
        var declared = new AbstractType($"{(isInterface ? name : "ICollection")}<>", "System.Collections.Generic", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        declared.TypeParametersList.Add(new TypeParameter("T", 0, declared.Scope, declared));
        declared.BaseAbstractTypes.Add(new ConstructedType(Enumerable(), [declared.TypeParametersList[0]]));
        if(isInterface)
        {
            return new ConstructedType(declared, [element]);
        }

        var list = new ClassType("List<>", "System.Collections.Generic", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        list.TypeParametersList.Add(new TypeParameter("T", 0, list.Scope, list));
        list.BaseAbstractTypes.Add(new ConstructedType(declared, [list.TypeParametersList[0]]));
        return new ConstructedType(list, [element]);
    }

    private FieldReferenceExpression Held()
    {
        return Ref(new Field("Held", f.Shared, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink });
    }

    private InvocationExpression Passing(bool isDelegate, Expression argument)
    {
        return isDelegate
            ? new InvocationExpression(HandBuiltModel.Node(), Ref(f.Local("test", new FunctionType([f.Shared], f.Boolean))), [argument], f.Boolean, null, null)
            : f.Call(Matches(), argument);
    }

    private Method Opened()
    {
        var type = new TypeParameter("T", 0, new Scope(f.Sink.Scope), null);
        type.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Relevant));
        var opened = new Method("Opened", f.Boolean, [new Parameter("value", type)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
            Body = HandBuiltModel.Block(),
            DeclarationNode = HandBuiltModel.Node(),
        };
        opened.TypeParametersList.Add(type);
        f.Sink.MethodsList.Add(opened);
        return opened;
    }

    private IndexExpression Indexed(Expression index)
    {
        var indexer = new Indexer(f.Boolean, [new Parameter("key", f.Shared)], default) { DeclaringType = f.Sink };
        return new IndexExpression(HandBuiltModel.Node(), Ref(f.Local("sink", f.Sink)), index, f.Boolean) { Indexer = indexer, ParameterType = f.Shared };
    }

    private Method Matches()
    {
        var matches = new Method("Matches", f.Boolean, [new Parameter("value", f.Shared)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
            Body = HandBuiltModel.Block(),
            DeclarationNode = HandBuiltModel.Node(),
        };
        f.Sink.MethodsList.Add(matches);
        return matches;
    }

    private string Emit(Expression emitted, params Expression[] others)
    {
        var caller = f.Function("Caller", HandBuiltModel.Block([.. others.Prepend(emitted).Select(Run)]));
        f.Sink.MethodsList.Add(caller);
        f.AddSourceTypes(f.Shared, f.Sink);
        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        using var lifetimes = LifetimeLowering.Enter(caller.Body!, caller);
        return BodyEmitter.Render(emitted, new DiagnosticBag());
    }

    private Method Any(IMistType element, string name = "Any", string carrier = "Enumerable", bool isStatic = false)
    {
        var predicate = new Parameter("predicate", new FunctionType([element], f.Boolean));
        return isStatic
            ? new Method(name, f.Boolean, [new Parameter("source", sequence), predicate], new MemberModifiers { IsStatic = true })
            {
                DeclaringType = new ClassType(carrier, "System.Linq", new Scope(null), null, null) { Assembly = MistAssembly.Ambient },
            }
            : new Method(name, f.Boolean, [predicate], default)
            {
                DeclaringBlock = new ExtensionBlock("source", "System.Linq", new Scope(null), null) { ResolvedReceiverType = sequence, CarrierName = carrier },
            };
    }

    private InvocationExpression Call(Method any, IMistType source, Expression predicate, Expression? made = null)
    {
        var sourced = made ?? Source(source);
        var receiver = any.DeclaringType is { } carrier ? new TypeReferenceExpression(HandBuiltModel.Node(), carrier) : sourced;
        Expression[] arguments = any.DeclaringType is null ? [predicate] : [sourced, predicate];
        return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), receiver, any.Name, f.Boolean),
            arguments, f.Boolean, any, [.. any.ParametersList.Select(parameter => parameter.Type)]);
    }

    private LambdaExpression Lambda(IMistType element)
    {
        return Lambda(f.Local("item", element), f.Condition());
    }

    private LambdaExpression Lambda(LocalVariable item, Expression result)
    {
        return new LambdaExpression(HandBuiltModel.Node(), [item], result, null, false, new FunctionType([item.Type], f.Boolean));
    }

    private static LocalReferenceExpression Source(IMistType type)
    {
        return Ref(new LocalVariable("source", type));
    }

    private static AbstractType Enumerable()
    {
        var enumerable = Sequence("Standard", "IEnumerable<>");
        enumerable.TypeParametersList.Add(new TypeParameter("T", 0, enumerable.Scope, enumerable));
        return enumerable;
    }

    private static AbstractType Sequence(string space, string name)
    {
        return new AbstractType(name, space, new Scope(null), null, null);
    }
}