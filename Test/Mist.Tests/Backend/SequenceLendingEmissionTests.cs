using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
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
    [InlineData(false, true, @"source\.Any\(", @"test\(held\)")]
    [InlineData(true, true, @"System\.Linq\.Enumerable\.Any\(source, ", @"test\(held\)")]
    [InlineData(false, false, @"source\.Any\(",
        @"MistConstruction\.Within\((?<call>\w+) => \S*Matches\(\k<call>, \k<call>\.Argument\(0, MistConstruction\.ReadFromClr<Probe\.Shared>\(held\)\)\)\)")]
    public void AnAnyWithinAQueryMarksTheElementItsLambdaPassesOnUnlessEfCoreReadsTheTree(bool isStatic, bool isDelegate, string call, string passed)
    {
        var held = f.Local("held", f.Shared);
        var inner = Call(Any(f.Shared, isStatic: isStatic), sequence, Lambda(held, Passing(isDelegate, Ref(held))));

        AssertPerExecutor($@"{call}\(Probe\.Shared held\) => {Marked("source", "held", passed)}\)", $@"{call}\(Probe\.Shared held\) => {passed}\)", Emit(Queried(inner)));
    }

    [Fact]
    public void OnlyAnEfCoreQueryWithItsOwnProviderCanOmitMarking()
    {
        var runtime = new CSharpWriter();
        ConstructionLowering.Emit(runtime);

        Assert.Contains("return assembly.GetName().Name == \"Microsoft.EntityFrameworkCore\"", runtime.ToString(), StringComparison.Ordinal);
        Assert.Contains("&& owner == assembly;", runtime.ToString(), StringComparison.Ordinal);
        Assert.Contains("&& query.Provider.GetType() is { Assembly: var owner, FullName: \"Microsoft.EntityFrameworkCore.Query.Internal.EntityQueryProvider\" }", runtime.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AnElementAPredicateMaySkipIsMarkedBeforeItIsTested()
    {
        var held = f.Local("held", f.Shared);
        var gated = new BinaryExpression(HandBuiltModel.Node(), Ref(f.Local("skip", f.Boolean)), BinaryOperatorKind.LogicalOr, Passing(isDelegate: true, Ref(held)), f.Boolean);

        AssertPerExecutor($@"source\.Any\(\(Probe\.Shared held\) => {Marked("source", "held", @"skip \|\| test\(held\)")}\)", @"source\.Any\(\(Probe\.Shared held\) => skip \|\| test\(held\)\)",
            Emit(Queried(Call(Any(f.Shared), sequence, Lambda(held, gated)))));
    }

    [Fact]
    public void AnAnyWithinAQueryMarksAUnionElementByItsPayload()
    {
        var union = f.Model.Interner.GetOrCreateUnionType([f.Shared, f.Text]);
        var held = f.Local("held", union);
        var test = new InvocationExpression(HandBuiltModel.Node(), Ref(f.Local("test", new FunctionType([union], f.Boolean))), [Ref(held)], f.Boolean, null, null);

        AssertPerExecutor($@"source\.Any\(.* => {Marked("source", @"held, static union => union\.Payload", @"test\(held\)")}\)", @"source\.Any\([^,]* => test\(held\)\)",
            Emit(Queried(Call(Any(union), sequence, Lambda(held, test)))));
    }

    [Fact]
    public void AQueryWithinAQueryIsWrittenForTheExecutorOfTheOuterOne()
    {
        var held = f.Local("held", f.Shared);
        var inner = Call(Any(f.Plain), query, Lambda(f.Local("other", f.Plain), Call(Any(f.Shared), sequence, Lambda(held, Passing(isDelegate: true, Ref(held))))));

        AssertPerExecutor(@"source\.Any\(\(Plain other\) => source\.Any\(\(Probe\.Shared held\) => \(MistConstruction\.ǀMark.*\)\)", @"source\.Any\(\(Plain other\) => source\.Any\(.*\)\)", Emit(Queried(inner)));
    }

    [Fact]
    public void AQueryWrittenPerExecutorIsDiscardedAsAStatement()
    {
        var held = f.Local("held", f.Shared);
        var discarded = Run(Queried(Call(Any(f.Shared), sequence, Lambda(held, Passing(isDelegate: true, Ref(held))))));

        Assert.StartsWith("_ = (MistConstruction.ǀUsesEfCore(", Emit([discarded], (writer, diagnostics) => BodyEmitter.EmitStatement(discarded, writer, diagnostics)), StringComparison.Ordinal);
    }

    private static void AssertPerExecutor(string inMemory, string provider, string emitted)
    {
        Assert.Matches($@"^\(MistConstruction\.ǀUsesEfCore\(source, out var (?<read>\w+)\) \? \k<read>\.Any\(\(Plain item\) => {provider}\) : \k<read>\.Any\(\(Plain item\) => {inMemory}\)\)$", emitted);
        Assert.Equal(2, emitted.Split("ǀMark").Length);
        Assert.DoesNotContain("ǀAnyHeld", emitted, StringComparison.Ordinal);
    }

    private static string Marked(string source, string element, string predicate)
    {
        return $@"\(MistConstruction\.ǀMark<[^>]+>\({source}, {element}\) \|\| true\) && \({predicate}\)";
    }

    [Fact]
    public void AnElementOfACollectionIsMarkedWithoutReadingItsSource()
    {
        var held = f.Local("held", f.Shared);
        var inner = Call(Any(f.Shared), Sequence("System.Collections", "ICollection"), Lambda(held, Passing(isDelegate: true, Ref(held))));

        AssertPerExecutor($@"source\.Any\(\(Probe\.Shared held\) => {Marked("null", "held", @"test\(held\)")}\)", @"source\.Any\(\(Probe\.Shared held\) => test\(held\)\)", Emit(Queried(inner)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnyMarksWhereReadingTheSourceAgainCouldBeSeenOrNamesTheElement(bool isHidden)
    {
        var held = f.Local(isHidden ? "source" : "held", f.Shared);
        var made = new Method("Made", sequence, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink, Body = HandBuiltModel.Block(), DeclarationNode = HandBuiltModel.Node() };
        var any = Any(f.Shared);
        var inner = new InvocationExpression(HandBuiltModel.Node(),
            new MemberAccessExpression(HandBuiltModel.Node(), isHidden ? Source(sequence) : f.Call(made), any.Name, f.Boolean),
            [Lambda(held, Passing(isDelegate: true, Ref(held)))], f.Boolean, any, [.. any.ParametersList.Select(parameter => parameter.Type)]);

        var emitted = Emit(Queried(inner));

        Assert.Contains(".ǀAnyHeld(", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("ǀMark", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAnyReachedAgainThroughACapturedLengthIsMarkedOnce()
    {
        var held = f.Local("held", f.Shared);
        var queried = Queried(Call(Any(f.Shared), sequence, Lambda(held, Passing(isDelegate: true, Ref(held)))));
        var size = new Method("Size", f.Int32, [new Parameter("data", f.Boolean)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink, Body = HandBuiltModel.Block(), DeclarationNode = HandBuiltModel.Node() };
        var length = new MemberAccessExpression(HandBuiltModel.Node(), queried, "Length", f.Int32);
        var sized = new InvocationExpression(HandBuiltModel.Node(), f.Call(size).Receiver, [queried], f.Int32, size, [f.Boolean])
        {
            Captures = [new SlotCapture("data.Length", f.Int32, f.Int32, length, 0)],
        };

        var emitted = Emit([Run(sized)], (writer, diagnostics) => writer.Append(BodyEmitter.Render(queried, diagnostics)));

        AssertPerExecutor($@"source\.Any\(\(Probe\.Shared held\) => {Marked("source", "held", @"test\(held\)")}\)", @"source\.Any\(\(Probe\.Shared held\) => test\(held\)\)", emitted);
    }

    [Theory]
    [InlineData("Concat")]
    [InlineData("Union")]
    [InlineData("Intersect")]
    [InlineData("Except")]
    public void AnElementOfTwoCombinedSequencesIsMarkedByItsPredicate(string combining)
    {
        var held = f.Local("held", f.Shared);
        var combine = new Method(combining, sequence, [new Parameter("second", sequence)], default)
        {
            DeclaringBlock = new ExtensionBlock("source", "System.Linq", new Scope(null), null) { ResolvedReceiverType = sequence, CarrierName = "Enumerable" },
        };
        var combined = new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), Source(sequence), combining, sequence),
            [Source(sequence)], sequence, combine, [sequence]);
        var any = Any(f.Shared);
        var inner = new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), combined, any.Name, f.Boolean),
            [Lambda(held, Passing(isDelegate: true, Ref(held)))], f.Boolean, any, [.. any.ParametersList.Select(parameter => parameter.Type)]);
        var source = $@"source\.{combining}\(source\)";

        AssertPerExecutor($@"{source}\.Any\(\(Probe\.Shared held\) => {Marked(source, "held", @"test\(held\)")}\)", $@"{source}\.Any\(\(Probe\.Shared held\) => test\(held\)\)", Emit(Queried(inner)));
    }

    private InvocationExpression Queried(Expression result)
    {
        return Call(Any(f.Plain), query, Lambda(f.Local("item", f.Plain), result));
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
        return Emit([.. others.Prepend(emitted).Select(Run)], (writer, diagnostics) => writer.Append(BodyEmitter.Render(emitted, diagnostics)));
    }

    private string Emit(Statement[] body, Action<CSharpWriter, DiagnosticBag> emit)
    {
        var caller = f.Function("Caller", HandBuiltModel.Block(body));
        f.Sink.MethodsList.Add(caller);
        f.AddSourceTypes(f.Shared, f.Sink);
        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        using var lifetimes = LifetimeLowering.Enter(caller.Body!, caller);
        var writer = new CSharpWriter();
        emit(writer, new DiagnosticBag());
        return writer.ToString();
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

    private InvocationExpression Call(Method any, IMistType source, Expression predicate)
    {
        var receiver = any.DeclaringType is { } carrier ? new TypeReferenceExpression(HandBuiltModel.Node(), carrier) : (Expression)Source(source);
        Expression[] arguments = any.DeclaringType is null ? [predicate] : [Source(source), predicate];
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

    private static AbstractType Sequence(string space, string name)
    {
        return new AbstractType(name, space, new Scope(null), null, null);
    }
}