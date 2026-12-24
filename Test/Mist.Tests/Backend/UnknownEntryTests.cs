using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnknownEntryTests
{
    private readonly QualifiedFixture shape = new();
    private readonly ClassType box;
    private readonly TypeParameter element;

    public UnknownEntryTests()
    {
        box = shape.Fragment.Class("Box");
        element = new TypeParameter("T", 0, box.Scope, box);
        box.TypeParametersList.Add(element);
    }

    [Fact]
    public void AValueHeldAsUnknownInsideATupleEntersTheClosingOneElementAtATime()
    {
        var call = Call(Take(new TupleType([element, shape.Integer])), Tuple(Held(), Number()));
        using var relays = UnknownLocationRelays.Enter([call]);

        var name = UnknownLocationRelays.Of(call)?.Name;

        Assert.NotNull(name);
        Assert.StartsWith($"view.{name}((({Viewed})((held, ", Render(call), StringComparison.Ordinal);
        Assert.Contains($"{name}(object item) => this.Take(MistUnknown.Enter<{Viewed}, ({element.Name}, {Integer})>(item, __part0 => (({element.Name})__part0.Item1, __part0.Item2)));", Emit(), StringComparison.Ordinal);
    }

    [Fact]
    public void ATupleInsideATupleIsEnteredThroughBoth()
    {
        var inner = new TupleType([element, shape.Integer]);
        var call = Call(Take(new TupleType([inner, element])), Tuple(Tuple(Held(), Number()), Held()));
        using var relays = UnknownLocationRelays.Enter([call]);

        Assert.Contains(
            $"__part0 => (MistUnknown.Enter<{Viewed}, ({element.Name}, {Integer})>(__part0.Item1, __part1 => (({element.Name})__part1.Item1, __part1.Item2)), ({element.Name})__part0.Item2)",
            Emit(), StringComparison.Ordinal);
    }

    [Fact]
    public void ValuesHeldAsUnknownThatAParamsArrayCollectsArePackedAndEnteredInsideTheRelay()
    {
        var call = Call(Collect(SizedSequenceTypes.ArrayOf(element, null)), Held(), Held());
        using var relays = UnknownLocationRelays.Enter([call]);

        Assert.EndsWith("((object[])[held, held])", Render(call), StringComparison.Ordinal);
        Assert.Contains($"(object item) => this.Take(System.Array.ConvertAll((object[])item, __part0 => ({element.Name})__part0));", Emit(), StringComparison.Ordinal);
    }

    [Fact]
    public void ACollectionTheRuntimeBinderCannotGatherIsBuiltInsideTheRelay()
    {
        var call = Call(Collect(SizedSequenceTypes.ReadOnlySpanOf(element, null)), Number());
        using var relays = UnknownLocationRelays.Enter([call]);

        Assert.Contains("((object[])[", Render(call), StringComparison.Ordinal);
        Assert.Contains($"this.Take([.. (System.Array.ConvertAll((object[])item, __part0 => ({element.Name})__part0))]);", Emit(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnArrayHandedWholeIsEnteredOnlyWhereCSharpReadsItsElementsAsObjects(bool isEntered)
    {
        var whole = Local("whole", SizedSequenceTypes.ArrayOf(isEntered ? shape.Fragment.Class("Item") : HandBuiltModel.Struct("Point"), null));
        var call = Call(Collect(SizedSequenceTypes.ArrayOf(element, null)), whole);
        using var relays = UnknownLocationRelays.Enter([call]);

        Assert.Equal(isEntered, UnknownLocationRelays.Of(call) is not null);
        Assert.Equal(isEntered, Emit().Contains($"this.Take(item is not {element.Name}[] and {element.Name} __whole ? [__whole] : MistUnknown.Enter<object[], {element.Name}[]>(item, ", StringComparison.Ordinal));
    }

    [Fact]
    public void ValuesOfOneStaticTypeThatAParamsArrayCollectsAreLeftToTheRuntimeBinder()
    {
        using var relays = UnknownLocationRelays.Enter([Call(Collect(SizedSequenceTypes.ArrayOf(element, null)), Number(), Number())]);

        Assert.Empty(Emit());
    }

    [Fact]
    public void ATupleThatDoesNotMentionTheClosingIsLeftToTheRuntimeBinder()
    {
        var pair = new TupleType([shape.Integer, shape.Integer]);
        using var relays = UnknownLocationRelays.Enter([Call(Take(pair), Tuple(Number(), Number()))]);

        Assert.Empty(Emit());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATupleAnsweredByTheRuntimeBinderIsRebuiltAsTheOneItsCallerSpells(bool mentionsClosing)
    {
        var made = new TupleType([mentionsClosing ? UnknownType.Instance : shape.Integer, shape.Integer]);
        var make = DeclarationFragments.Method(box, "Make", made);
        var written = Entering(Answered(make, made), made);

        Assert.Equal(mentionsClosing ? $"MistUnknown.Enter<dynamic, {Viewed}>((object)view.Make(), __part0 => ((object)__part0.Item1, ({Integer})__part0.Item2))" : "view.Make()", written);
    }

    [Fact]
    public void ATupleInsideAnAnsweredTupleIsRebuiltToo()
    {
        var made = new TupleType([new TupleType([UnknownType.Instance, shape.Integer]), shape.Integer]);

        Assert.Contains(
            $"__part0 => (MistUnknown.Enter<dynamic, {Viewed}>((object)__part0.Item1, __part1 => ((object)__part1.Item1, ({Integer})__part1.Item2)), ({Integer})__part0.Item2)",
            Entering(Answered(DeclarationFragments.Method(box, "Make", made), made), made), StringComparison.Ordinal);
    }

    [Fact]
    public void AnAnsweredTupleStoredAsUnknownKeepsTheTypeItWasMadeWith()
    {
        var made = new TupleType([UnknownType.Instance, shape.Integer]);

        Assert.Equal("view.Make()", Entering(Answered(DeclarationFragments.Method(box, "Make", made), made), UnknownType.Instance));
    }

    [Fact]
    public void AnAnsweredTupleHandedToAMemberOfTheObjectsOwnClosingIsPassedAsItIs()
    {
        var made = new TupleType([UnknownType.Instance, shape.Integer]);
        var answered = Answered(DeclarationFragments.Method(box, "Make", made), made);

        Assert.Equal("view.Take(view.Make())", Handed(Call(Take(new TupleType([element, shape.Integer])), answered)));
        Assert.Contains("MistUnknown.Enter<dynamic, ", Handed(Call(Take(made), answered)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a switch", "view.Make()")]
    [InlineData("a coalescing", "view.Make() ?? view.Make()")]
    public void AnAnsweredTupleChosenAmongOthersIsHandedToTheObjectsOwnClosingAsItIs(string chosen, string written)
    {
        var made = new TupleType([UnknownType.Instance, shape.Integer]);
        var answered = Answered(DeclarationFragments.Method(box, "Make", made), made);
        Expression value = chosen == "a switch"
            ? new SwitchExpression(HandBuiltModel.Node(), Number(), [new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), shape.Integer, null), null, answered)], made)
            : new CoalesceExpression(HandBuiltModel.Node(), answered, answered, made);

        var call = Handed(Call(Take(new TupleType([element, shape.Integer])), value));

        Assert.Contains(written, call, StringComparison.Ordinal);
        Assert.DoesNotContain("MistUnknown.Enter", call, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAnsweredTupleHandedToAFunctionIsPassedAsItIsWhereTheObjectAnswersTheFunction(bool isAnswered)
    {
        var made = new TupleType([UnknownType.Instance, shape.Integer]);
        var function = new FunctionType([made], shape.Integer);
        var member = new Property("Read", new FunctionType([new TupleType([element, shape.Integer])], shape.Integer), default) { DeclaringType = box };
        Expression callee = isAnswered
            ? new MemberAccessExpression(HandBuiltModel.Node(), Local("view", new ConstructedType(box, [UnknownType.Instance])), "Read", function, member: new PropertyResult(member, box, []))
            : Local("read", function);
        var call = new InvocationExpression(HandBuiltModel.Node(), callee, [Answered(DeclarationFragments.Method(box, "Make", made), made)], shape.Integer, method: null, [made]);

        Assert.Equal(!isAnswered, Handed(call).Contains("MistUnknown.Enter", StringComparison.Ordinal));
    }

    [Fact]
    public void AnAnsweredTupleHandedToAReceiverCSharpTypesIsRebuilt()
    {
        var made = new TupleType([UnknownType.Instance, shape.Integer]);
        var take = Take(new TupleType([element, shape.Integer]));
        var derived = Local("derived", HandBuiltModel.Class("Derived", new ConstructedType(box, [UnknownType.Instance])));
        var call = new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), derived, "Take", shape.Integer),
            [Answered(DeclarationFragments.Method(box, "Make", made), made)], shape.Integer, take, [made]);

        Assert.StartsWith("derived.Take(MistUnknown.Enter<dynamic, ", Handed(call), StringComparison.Ordinal);
    }

    [Fact]
    public void AnAnsweredTupleStoredInAMemberOfTheObjectsOwnClosingIsPassedAsItIs()
    {
        var made = new TupleType([UnknownType.Instance, shape.Integer]);
        var stored = new Property("Pair", new TupleType([element, shape.Integer]), default) { DeclaringType = box };
        var target = new MemberAccessExpression(HandBuiltModel.Node(), Local("view", new ConstructedType(box, [UnknownType.Instance])), "Pair", made, member: new PropertyResult(stored, box, []));
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), target, Answered(DeclarationFragments.Method(box, "Make", made), made), made);

        Assert.Equal("view.Pair = view.Make()", Handed(assignment));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALoopOverTuplesTheRuntimeBinderAnswersRebuildsEachOne(bool isAnswered)
    {
        var pair = new TupleType([UnknownType.Instance, shape.Integer]);
        var items = HandBuiltModel.Class("Items");
        Expression collection = isAnswered ? Answered(DeclarationFragments.Method(box, "Items", items), items) : Local("items", items);
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitStatement(new ForEachStatement(new LocalVariable("p", pair), collection, HandBuiltModel.Block()), writer, new DiagnosticBag());

        Assert.Contains(isAnswered ? "foreach (dynamic __e1 in view.Items())" : $"foreach ({Viewed} p in items)", writer.ToString(), StringComparison.Ordinal);
        Assert.Equal(isAnswered, writer.ToString().Contains(
            $"{Viewed} p = MistUnknown.Enter<dynamic, {Viewed}>((object)__e1, __part0 => ((object)__part0.Item1, ({Integer})__part0.Item2));", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(1, true, "view.Make().Item2")]
    [InlineData(7, true, "view.Make().Rest.Item1")]
    [InlineData(1, false, "pair.e1")]
    [InlineData(7, false, "pair.e7")]
    public void ANamedElementTheRuntimeBinderReadsIsReadByItsPosition(int index, bool isAnswered, string expected)
    {
        var made = Named(8);
        var tuple = isAnswered ? Answered(DeclarationFragments.Method(box, "Make", made), made) : (Expression)Local("pair", made);

        Assert.Equal(expected, Render(new MemberAccessExpression(HandBuiltModel.Node(), tuple, $"e{index}", shape.Integer, member: new FieldResult(made.Fields[index], made, []))));
    }

    [Fact]
    public void APatternThatNamesAnElementOfAnAnsweredTupleReadsTheTupleItsCallerSpells()
    {
        var made = Named(2);
        var pattern = PatternFragments.Members(made, null, PatternFragments.On(made.Fields[1], made, PatternFragments.Test(shape.Integer)));
        var test = new IsPatternExpression(HandBuiltModel.Node(), Answered(DeclarationFragments.Method(box, "Make", made), made), pattern, shape.Integer);

        Assert.StartsWith("(MistUnknown.Enter<dynamic, (object e0, ", Render(test), StringComparison.Ordinal);
        Assert.EndsWith($" is {{ Item2: {Integer} }}", Render(test), StringComparison.Ordinal);
    }

    private NamedTupleType Named(int count)
    {
        var elements = Enumerable.Range(0, count).ToList();
        return new NamedTupleType(new TupleType([.. elements.Select(i => i == 0 ? UnknownType.Instance : (IMistType)shape.Integer)]), [.. elements.Select(i => $"e{i}")]);
    }

    private InvocationExpression Answered(Method make, IMistType made)
    {
        var view = Local("view", new ConstructedType(box, [UnknownType.Instance]));
        return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), view, make.Name, made), [], made, make, []);
    }

    private static string Entering(Expression value, IMistType slot)
    {
        var writer = new CSharpWriter();
        BodyEmitter.EmitEntering(value, slot, writer, new DiagnosticBag());
        return writer.ToString();
    }

    private string Integer => TypeNameEmitter.Emit(shape.Integer);

    private string Viewed => $"(object, {Integer})";

    private Method Collect(IMistType type)
    {
        var method = Take(type);
        method.ParametersList[0].IsFlattened = true;
        return method;
    }

    private Method Take(IMistType type)
    {
        var method = DeclarationFragments.Method(box, "Take", shape.Integer);
        method.ParametersList.Add(new Parameter("item", type));
        return method;
    }

    private static LocalReferenceExpression Held()
    {
        return Local("held", UnknownType.Instance);
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }

    private LiteralExpression Number()
    {
        return HandBuiltModel.Literal(shape.Integer);
    }

    private static TupleLiteralExpression Tuple(params Expression[] elements)
    {
        return new TupleLiteralExpression(HandBuiltModel.Node(), elements, [.. elements.Select(_ => (string?)null)], new TupleType([.. elements.Select(each => each.Type)]));
    }

    private InvocationExpression Call(Method method, params Expression[] arguments)
    {
        var closing = TypeSubstitution.Empty.With(element, UnknownType.Instance);
        var view = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("view", new ConstructedType(box, [UnknownType.Instance])));
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), view, method.Name, shape.Integer);
        return new InvocationExpression(HandBuiltModel.Node(), callee, arguments, shape.Integer, method, method.ParametersList.ConvertAll(parameter => closing.Apply(parameter.Type, shape.Interner)));
    }

    private static string Handed(Expression value)
    {
        using var handed = HandedTuples.Enter([value]);
        return Render(value);
    }

    private static string Render(Expression value)
    {
        return BodyEmitter.Render(value, new DiagnosticBag());
    }

    private string Emit()
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var emitted = false;
        UnknownLocationRelays.Emit(box, writer, diagnostics, ref emitted);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().Trim();
    }
}