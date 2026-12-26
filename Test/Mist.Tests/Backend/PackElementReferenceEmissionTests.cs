using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

// Tier 2: C# gives no reference to a property, and an element of a pack is one under its own name.
[Trait("Tier", "2")]
public sealed class PackElementReferenceEmissionTests
{
    private readonly StructType number = HandBuiltModel.Struct("Number");
    private readonly StructType bag = HandBuiltModel.Struct("Bag");
    private readonly Dictionary<string, LocalReferenceExpression> locals = new(StringComparer.Ordinal);
    private readonly Field pack;

    public PackElementReferenceEmissionTests()
    {
        pack = new Field("Item", new TupleType([number, number]), default, default) { DeclaringType = bag };
        bag.FieldsList.Add(pack);
    }

    [Theory]
    [InlineData("swap")]
    [InlineData("replace")]
    [InlineData("take")]
    public void AnExchangeRefersToTheTupleThatStoresTheElement(string operation)
    {
        var other = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("other", number));

        Assert.Contains("ref a.Item.Item2", Emit(Exchange(operation, Through("a", 1), other)), StringComparison.Ordinal);
        Assert.Contains("ref this.Item.Item1", Emit(Exchange(operation, Named(0), other)), StringComparison.Ordinal);
    }

    [Fact]
    public void AnElementIsOneLocationHoweverItIsNamed()
    {
        var whole = Access(Local("a"), pack);
        var positional = Access(whole, ((TupleType)pack.Type).PositionalFields[0]);

        Assert.True(ExchangeDecision.SameLocation(Through("a", 0), positional));
        Assert.True(ExchangeDecision.SameLocation(Through("a", 0), Through("a", 0)));
        Assert.True(ExchangeDecision.SameLocation(Named(1), Named(1)));
        Assert.False(ExchangeDecision.SameLocation(Through("a", 1), positional));
        Assert.False(ExchangeDecision.SameLocation(Through("b", 0), Through("a", 0)));
        Assert.False(ExchangeDecision.SameLocation(Named(0), Named(1)));
    }

    [Theory]
    [InlineData("any", "same", false)]
    [InlineData("other", "same", true)]
    [InlineData("any, wrong second", "same", true)]
    [InlineData("any", "another", true)]
    public void AShiftedArgumentNeedsAnOverloadThatAnswersTheWholeCall(string rival, string result, bool refused)
    {
        var (packParameter, access) = CountedRead();
        var second = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("second", number));
        List<Parameter> taken = [new Parameter("x", number), new Parameter("y", number)];
        List<Parameter> rivals = [new Parameter("x", rival == "other" ? bag : Anything()), new Parameter("y", rival == "any, wrong second" ? bag : number)];
        var owner = HandBuiltModel.Class("C");
        var method = new Method("F", number, taken, default) { DeclaringType = owner };
        owner.MethodsList.AddRange([method, new Method("F", result == "same" ? number : bag, rivals, default) { DeclaringType = owner }]);
        var constructor = new Constructor("C", owner, taken, default) { DeclaringType = owner };
        owner.ConstructorsList.AddRange([constructor, new Constructor("C", owner, rivals, default) { DeclaringType = owner }]);

        Assert.Equal(refused, Refuses(packParameter, new InvocationExpression(HandBuiltModel.Node(),
            new MethodReferenceExpression(HandBuiltModel.Node(), method), [access, second], number, method, [number, number])));
        Assert.Equal(refused && result == "same", Refuses(packParameter, new NewExpression(HandBuiltModel.Node(), owner, [access, second], constructor, [], [number, number])));
    }

    [Fact]
    public void ACallThatStatesItsTypeArgumentsKeepsTheTypesItWasBoundWith()
    {
        var (packParameter, access) = CountedRead();
        var owner = HandBuiltModel.Class("C");
        var element = new TypeParameter("T", 0, owner.Scope, null);
        var method = new Method("F", number, [new Parameter("x", element)], default) { DeclaringType = owner };
        method.TypeParametersList.Add(element);
        owner.MethodsList.AddRange([method, new Method("F", number, [new Parameter("x", bag)], default) { DeclaringType = owner }]);

        Assert.True(Refuses(packParameter, new InvocationExpression(HandBuiltModel.Node(),
            new MethodReferenceExpression(HandBuiltModel.Node(), method, [number]), [access], number, method, [number])));
    }

    [Theory]
    [InlineData("open", false)]
    [InlineData("private", true)]
    [InlineData("static", true)]
    public void AShiftedArgumentNeedsAnOverloadTheCallCanReach(string rival, bool refused)
    {
        var (packParameter, access) = CountedRead();
        var modifiers = new MemberModifiers { Accessibility = rival == "private" ? Accessibility.Private : Accessibility.Public, IsStatic = rival == "static" };
        var owner = HandBuiltModel.Class("C");
        var method = new Method("F", number, [new Parameter("x", number)], default) { DeclaringType = owner };
        owner.MethodsList.AddRange([method, new Method("F", number, [new Parameter("x", Anything())], modifiers) { DeclaringType = owner }]);
        var constructor = new Constructor("C", owner, [new Parameter("x", number)], default) { DeclaringType = owner };
        owner.ConstructorsList.AddRange([constructor, new Constructor("C", owner, [new Parameter("x", Anything())], modifiers with { IsStatic = false }) { DeclaringType = owner }]);

        Assert.Equal(refused, Refuses(packParameter, new InvocationExpression(HandBuiltModel.Node(),
            new MethodReferenceExpression(HandBuiltModel.Node(), method), [access], number, method, [number])));
        Assert.Equal(rival == "private", Refuses(packParameter, new NewExpression(HandBuiltModel.Node(), owner, [access], constructor, [], [number])));
    }

    [Theory]
    [InlineData("catch-all", false)]
    [InlineData("guarded catch-all", true)]
    [InlineData("type test", true)]
    public void ASwitchOverAShiftedElementNeedsAnArmThatTakesEveryValue(string last, bool refused)
    {
        var (packParameter, access) = CountedRead();
        var answer = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("n", number));
        Pattern pattern = last == "type test" ? new TypeTestPattern(HandBuiltModel.Node(), number, null) : new CatchAllPattern(HandBuiltModel.Node(), number, null);
        var arm = new SwitchArm(HandBuiltModel.Node(), pattern, last == "guarded catch-all" ? answer : null, answer);

        Assert.Equal(refused, Refuses(packParameter, new SwitchExpression(HandBuiltModel.Node(), access, [arm], number)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AShiftedElementInAnArmOrAnInitializerNeedsTheTypeItEnters(bool takesAny)
    {
        var (packParameter, access) = CountedRead();
        var target = takesAny ? Anything() : (MistType)number;
        var scrutinee = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("n", number));
        var arm = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), number, null), null, access);

        Assert.Equal(!takesAny, Refuses(packParameter, new SwitchExpression(HandBuiltModel.Node(), scrutinee, [arm], target)));
        Assert.Equal(!takesAny, Refuses(packParameter, new NewExpression(HandBuiltModel.Node(), bag, [], null,
            [new ObjectInitializerAssignment(HandBuiltModel.Node(), "X", access, target)], null)));
    }

    [Fact]
    public void AGuardNeedsTheWrittenTypeOfAShiftedElement()
    {
        var (packParameter, access) = CountedRead();
        var answer = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("n", number));
        SwitchArm arm(Expression? guard)
        {
            return new(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), number, null), guard, answer);
        }

        Assert.True(Refuses(packParameter, new SwitchExpression(HandBuiltModel.Node(), answer, [arm(access), arm(null)], number)));
        Assert.False(Refuses(packParameter, new SwitchExpression(HandBuiltModel.Node(), answer, [arm(answer), arm(null)], number)));
    }

    [Theory]
    [InlineData("is")]
    [InlineData("arm")]
    [InlineData("tuple element")]
    [InlineData("tuple property")]
    [InlineData("property")]
    [InlineData("beside its use")]
    [InlineData("second name")]
    public void ANameBoundToAShiftedElementIsRefusedOnlyWhereItsTypeMatters(string binding)
    {
        var (packParameter, access) = CountedRead();
        var other = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("n", number));
        var bound = new LocalVariable("q", number) { IsPatternBound = true };
        var read = new LocalReferenceExpression(HandBuiltModel.Node(), bound);
        var capture = new CatchAllPattern(HandBuiltModel.Node(), number, bound);
        var whole = (TupleType)access.Receiver.Type;
        var pair = new TupleType([number, number]);
        Expression test(Expression scrutinee, Pattern pattern)
        {
            return new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, number);
        }

        Expression compared()
        {
            return new BinaryExpression(HandBuiltModel.Node(), read, BinaryOperatorKind.Equal, other, number);
        }

        var first = new LocalVariable("p", number) { IsPatternBound = true };
        object made = binding switch
        {
            "is" or "beside its use" => test(access, capture),
            "arm" => new SwitchExpression(HandBuiltModel.Node(), access, [new SwitchArm(HandBuiltModel.Node(), capture, null, other)], number),
            "tuple element" => test(new TupleLiteralExpression(HandBuiltModel.Node(), [access, other], [null, null], pair),
                new TuplePattern(HandBuiltModel.Node(), [capture, new CatchAllPattern(HandBuiltModel.Node(), number, null)], pair, null, null)),
            "tuple property" => test(new TupleLiteralExpression(HandBuiltModel.Node(), [access, other], [null, null], pair),
                new PropertyPattern(HandBuiltModel.Node(), pair,
                    [new PropertySubpattern(HandBuiltModel.Node(), "Item1", capture, number, new FieldResult(pair.PositionalFields[0], pair, []))])),
            "property" => test(access.Receiver, new PropertyPattern(HandBuiltModel.Node(), whole,
                [new PropertySubpattern(HandBuiltModel.Node(), "Item2", capture, number, access.Member!)])),
            _ => new BinaryExpression(HandBuiltModel.Node(), test(access, new CatchAllPattern(HandBuiltModel.Node(), number, first)), BinaryOperatorKind.Equal,
                test(new LocalReferenceExpression(HandBuiltModel.Node(), first), capture), number),
        };

        if(binding == "beside its use")
        {
            Assert.True(Refuses(packParameter, new BinaryExpression(HandBuiltModel.Node(), (Expression)made, BinaryOperatorKind.Equal, read, number)));
            return;
        }

        Assert.False(Refuses(packParameter, made));
        Assert.True(Refuses(packParameter, compared()));
        Assert.True(Refuses(packParameter, new SwitchExpression(HandBuiltModel.Node(), read, [new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), number, null), null, other)], number)));
        Assert.False(Refuses(packParameter, new ExpressionStatement(read)));
    }

    [Theory]
    [InlineData("tuple")]
    [InlineData("anonymous")]
    [InlineData("bound anonymous")]
    public void OnlyTheProjectedShiftedFieldNeedsATypeIndependentUse(string projection)
    {
        var (packParameter, access) = CountedRead();
        var other = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("n", number));
        var pair = new TupleType([number, number]);
        var shape = new AnonymousType(["Flag", "Other"], [number, number]);
        Expression receiver = new TupleLiteralExpression(HandBuiltModel.Node(), [access, other], [null, null], pair);
        var anonymous = projection != "tuple";
        if(anonymous)
        {
            var initializer = new AnonymousObjectExpression(HandBuiltModel.Node(), [access, other], shape);
            var local = new LocalVariable("obj", shape) { FailureSource = initializer };
            receiver = new LocalReferenceExpression(HandBuiltModel.Node(), local);
        }

        if(projection == "bound anonymous")
        {
            var binding = new LocalVariable("copy", shape) { IsPatternBound = true };
            var capture = new CatchAllPattern(HandBuiltModel.Node(), shape, binding);
            Assert.False(Refuses(packParameter, new IsPatternExpression(HandBuiltModel.Node(), receiver, capture, number)));
            receiver = new LocalReferenceExpression(HandBuiltModel.Node(), binding);
        }

        var fields = anonymous ? shape.Fields : pair.PositionalFields;
        var shifted = Access(receiver, fields[0]);
        var unaffected = Access(receiver, fields[1]);
        var arm = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), number, null), null, other);
        Assert.True(Refuses(packParameter, new SwitchExpression(HandBuiltModel.Node(), shifted, [arm], number)));
        Assert.True(Refuses(packParameter, new BinaryExpression(HandBuiltModel.Node(), shifted, BinaryOperatorKind.Equal, other, number)));
        Assert.False(Refuses(packParameter, new SwitchExpression(HandBuiltModel.Node(), unaffected, [arm], number)));
        Assert.False(Refuses(packParameter, new ExpressionStatement(shifted)));
    }

    [Fact]
    public void ANameForATupleThatHoldsAShiftedElementIsRefused()
    {
        var (packParameter, access) = CountedRead();
        var other = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("n", number));
        var pair = new TupleType([number, number]);
        var literal = new TupleLiteralExpression(HandBuiltModel.Node(), [access, other], [null, null], pair);
        Pattern whole(bool named)
        {
            return new CatchAllPattern(HandBuiltModel.Node(), pair, named ? new LocalVariable("t", pair) { IsPatternBound = true } : null);
        }

        Assert.True(Refuses(packParameter, new IsPatternExpression(HandBuiltModel.Node(), literal, whole(true), number)));
        Assert.False(Refuses(packParameter, new IsPatternExpression(HandBuiltModel.Node(), literal, whole(false), number)));
        Assert.True(Refuses(packParameter, new SwitchExpression(HandBuiltModel.Node(), literal, [new SwitchArm(HandBuiltModel.Node(), whole(true), null, other)], number)));
        Assert.False(Refuses(packParameter, new SwitchExpression(HandBuiltModel.Node(), literal, [new SwitchArm(HandBuiltModel.Node(), whole(false), null, other)], number)));
    }

    private static ClassType Anything()
    {
        return new ClassType("Object", "System", new Scope(null), null, null);
    }

    private (TypeParameter Pack, MemberAccessExpression Access) CountedRead()
    {
        var (open, _) = OpenPack();
        var tuple = new TupleType([new SpreadType(open.TypeParametersList[0]), number]);
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("whole", tuple));
        var field = new FieldResult(tuple.PositionalFields[1], tuple, []) { TuplePosition = (tuple, 1) };
        return (open.TypeParametersList[0], new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Item2", number, member: field));
    }

    private static bool Refuses(TypeParameter packParameter, object consumer)
    {
        var diagnostics = new DiagnosticBag();
        using var closing = Monomorph.For([packParameter], [2])!.Enter();
        ShiftedPackElements.Refuse(consumer, diagnostics);
        return diagnostics.ToImmutableArray().Any(reported => reported.Number == ProgramModelDiagnostics.PackElementOfUnknownType.Number);
    }

    [Theory]
    [InlineData(0, true, false)]
    [InlineData(1, false, false)]
    [InlineData(2, false, true)]
    public void APositionalReadKeepsItsIndexAndChecksTheTypeAtThatIndex(int width, bool missing, bool shifted)
    {
        var (open, _) = OpenPack();
        var tuple = new TupleType([new SpreadType(open.TypeParametersList[0]), number]);
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("whole", tuple));
        var field = new FieldResult(tuple.PositionalFields[1], tuple, []) { TuplePosition = (tuple, 1) };
        var access = new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Item2", number, member: field);
        var diagnostics = new DiagnosticBag();

        using var closing = Monomorph.For(open.TypeParametersList, [width])!.Enter();
        var emitted = BodyEmitter.Render(access, diagnostics);
        ShiftedPackElements.Refuse(new ReturnStatement(access, number), diagnostics);

        Assert.Equal("whole.Item2", emitted);
        Assert.Equal(missing, diagnostics.ToImmutableArray().Any(reported => reported.Number == ProgramModelDiagnostics.UnprovenPackIndex.Number));
        Assert.Equal(shifted, diagnostics.ToImmutableArray().Any(reported => reported.Number == ProgramModelDiagnostics.PackElementOfUnknownType.Number));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void AnElementIsRefusedInAClosingTooShortToHoldIt(int width, bool refused)
    {
        var (open, element) = OpenPack();
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("a", open));
        var other = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("other", element.Type));
        var diagnostics = new DiagnosticBag();

        using(Monomorph.For(open.TypeParametersList, [width])!.Enter())
        {
            _ = BodyEmitter.Render(Exchange("swap", Access(receiver, element), other), diagnostics);
            _ = BodyEmitter.Render(Access(receiver, element), diagnostics);
        }

        Assert.Equal(refused, diagnostics.ToImmutableArray().Any(reported => reported.Number == ProgramModelDiagnostics.UnprovenPackIndex.Number));
    }

    [Theory]
    [InlineData(0, null, true)]
    [InlineData(1, null, true)]
    [InlineData(0, 2, false)]
    [InlineData(1, 2, false)]
    public void AnElementAtOrPastAPackOfUnknownLengthIsNoOperandWhereMoreFollows(int position, int? length, bool refused)
    {
        var (open, element) = OpenPack();
        var spread = new SpreadType(new TypeParameter("Us", 0, open.Scope, open) { PackKind = TypePackKind.Unbracketed, PackLength = length });
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("a",
            new ConstructedType(open, [new LiftedType(number, new TypePackValue([spread, number]))])));
        var projected = new Field($"Item{position + 1}", number, default, default) { StorageSource = element.StorageSource, StorageElementIndex = position };

        Assert.Equal(refused, ExchangeDecision.NotAnOperand(Access(receiver, projected)) is not null);
    }

    [Theory]
    [InlineData("swap", false, 0, 0, true)]
    [InlineData("assign", false, 0, 0, true)]
    [InlineData("swap", true, 0, 0, false)]
    [InlineData("assign", true, 1, 0, false)]
    [InlineData("swap", true, 1, 0, false)]
    [InlineData("swap", true, 1, 2, false)]
    public void OnlyTheSpreadItselfCanBeMissing(string operation, bool trailing, int index, int width, bool refused)
    {
        var (open, _) = OpenPack();
        var spread = new SpreadType(open.TypeParametersList[0]);
        var tuple = new TupleType(trailing ? [spread, number] : [spread]);
        var whole = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("whole", tuple));
        var other = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("other", number));
        var diagnostics = new DiagnosticBag();

        using var closing = Monomorph.For(open.TypeParametersList, [width])!.Enter();
        var position = Access(whole, tuple.PositionalFields[index]);
        var emitted = BodyEmitter.Render(
            operation == "swap" ? Exchange("swap", position, other) : new AssignmentExpression(HandBuiltModel.Node(), position, other, number), diagnostics);

        Assert.Equal(refused, diagnostics.ToImmutableArray().Any(reported => reported.Number == ProgramModelDiagnostics.UnprovenPackIndex.Number));
        if(index == 1)
        {
            Assert.Contains($"whole.Item{width + 1}", emitted, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    public void AReplacementNeedsTheDeclaredElementAtTheProjectedPosition(int width, bool refused)
    {
        var (packParameter, access) = TrailingProjection();
        var target = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("other", number));
        var diagnostics = new DiagnosticBag();

        using var closing = Monomorph.For([packParameter], [width])!.Enter();
        _ = BodyEmitter.Render(Exchange("replace", target, access), diagnostics);

        Assert.Equal(refused, diagnostics.ToImmutableArray().Any(reported => reported.Number == ProgramAnalysisDiagnostics.ExchangeOperandNotALocation.Number));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void AReadInsideALargerValueIsNotASideOfTheReplacement(int width)
    {
        var (packParameter, access) = TrailingProjection();
        var text = HandBuiltModel.Class("Text");
        var value = new InterpolatedStringExpression(HandBuiltModel.Node(), [new InterpolatedStringHole(access)], text);
        var target = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("other", text));
        var diagnostics = new DiagnosticBag();

        using var closing = Monomorph.For([packParameter], [width])!.Enter();
        MissingPackElements.Refuse(Exchange("replace", target, value), diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("declaration", 0, false)]
    [InlineData("declaration", 1, false)]
    [InlineData("declaration", 2, true)]
    [InlineData("declaration of any value", 2, false)]
    [InlineData("tuple", 1, false)]
    [InlineData("tuple", 2, true)]
    [InlineData("tuple of any value", 2, false)]
    [InlineData("tuple as any value", 2, false)]
    [InlineData("hole of a tuple", 2, false)]
    [InlineData("as any value", 2, false)]
    [InlineData("return", 2, true)]
    [InlineData("comparison", 2, true)]
    [InlineData("comparison of a constrained element", 2, false)]
    [InlineData("text", 2, false)]
    [InlineData("condition", 2, true)]
    [InlineData("default", 2, true)]
    [InlineData("hole", 2, false)]
    [InlineData("discard", 2, false)]
    [InlineData("copy", 2, false)]
    public void AnElementThePackMovesIsRefusedOnlyWhereItsTypeMatters(string use, int width, bool refused)
    {
        var (packParameter, access) = TrailingProjection();
        var anything = new ClassType("Object", "System", new Scope(null), null, null);
        var tuple = new TupleLiteralExpression(HandBuiltModel.Node(), [access, access], [null, null], new TupleType([number, number]));
        object consumer = use switch
        {
            "tuple" => new LocalDeclarationStatement(new LocalVariable("z", tuple.Type), tuple),
            "tuple of any value" => new LocalDeclarationStatement(new LocalVariable("z", new TupleType([anything, anything])), tuple),
            "tuple as any value" => new LocalDeclarationStatement(new LocalVariable("z", anything), tuple),
            "hole of a tuple" => new InterpolatedStringHole(tuple),
            "as any value" => new AsExpression(HandBuiltModel.Node(), access, anything, AsConversionKind.Widening, null, anything),
            "declaration" => new LocalDeclarationStatement(new LocalVariable("z", number), access),
            "declaration of any value" => new LocalDeclarationStatement(new LocalVariable("z", anything), access),
            "return" => new ReturnStatement(access, number),
            "text" => new BinaryExpression(HandBuiltModel.Node(), access, BinaryOperatorKind.Add, access, new ClassType("String", "System", new Scope(null), null, null)),
            "condition" => new WhileStatement(access, HandBuiltModel.Block()),
            "default" => new AssignmentExpression(HandBuiltModel.Node(), access, new DefaultExpression(HandBuiltModel.Node(), number), number),
            "comparison" or "comparison of a constrained element" => new BinaryExpression(HandBuiltModel.Node(), access, BinaryOperatorKind.Equal, access, number),
            "hole" => new InterpolatedStringHole(access),
            "discard" => new ExpressionStatement(access) { IsExplicitDiscard = true },
            _ => new AssignmentExpression(HandBuiltModel.Node(), access, access, number),
        };
        if(use == "comparison of a constrained element")
        {
            packParameter.ConstraintsList.Add(new TypeConstraint(new AbstractType("ISame", "Probe", new Scope(null), null, null)));
        }

        var diagnostics = new DiagnosticBag();

        using var closing = Monomorph.For([packParameter], [width])!.Enter();
        ShiftedPackElements.Refuse(consumer, diagnostics);

        Assert.Equal(refused, diagnostics.ToImmutableArray().Any(reported => reported.Number == ProgramModelDiagnostics.PackElementOfUnknownType.Number));
    }

    private (TypeParameter Pack, MemberAccessExpression Access) TrailingProjection()
    {
        var (open, element) = OpenPack();
        var packParameter = new TypeParameter("Us", 0, bag.Scope, bag) { PackKind = TypePackKind.Unbracketed };
        var arguments = new TypePackValue([new SpreadType(packParameter), number]);
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("a", new ConstructedType(open, [new LiftedType(number, arguments)])));
        var projected = new Field("Item2", number, default, default) { StorageSource = element.StorageSource, StorageElementIndex = 1 };
        return (packParameter, Access(receiver, projected));
    }

    [Theory]
    [InlineData("swap", false)]
    [InlineData("replace", true)]
    [InlineData("take", true)]
    public void OnlyASwapReachesAnElementWhoseTypeIsASpread(string operation, bool refused)
    {
        var (open, _) = OpenPack();
        var tuple = new TupleType([new SpreadType(open.TypeParametersList[0]), number]);
        var first = Access(new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("whole", tuple)), tuple.PositionalFields[0]);
        var exchange = Exchange(operation, first, first);

        Assert.Equal(refused, ExchangeDecision.NotAnOperand(first, ExchangeDecision.IsByReference(exchange)) is not null);
    }

    private static (StructType Open, Field Element) OpenPack()
    {
        var open = HandBuiltModel.Struct("Open");
        var parameter = new TypeParameter("Ts", 0, open.Scope, open) { PackKind = TypePackKind.Unbracketed };
        open.TypeParametersList.Add(parameter);
        var aggregate = new Field("Item", new TupleType([new SpreadType(parameter)]), default, default) { DeclaringType = open };
        open.FieldsList.Add(aggregate);
        return (open, new Field("Item1", parameter.ElementAt(0), default, default) { StorageSource = aggregate, StorageElementIndex = 0 });
    }

    private static Expression Exchange(string operation, Expression target, Expression other)
    {
        return operation == "swap" ? new SwapExpression(HandBuiltModel.Node(), target, other, target.Type)
            : new ReplaceExpression(HandBuiltModel.Node(), target, other, target.Type, isTake: operation == "take");
    }

    private LocalReferenceExpression Local(string name)
    {
        var local = new LocalVariable(name, bag);
        return locals.TryGetValue(name, out var known) ? known : locals[name] = new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }

    private MemberAccessExpression Through(string local, int index)
    {
        return Access(Local(local), Element(index));
    }

    private FieldReferenceExpression Named(int index)
    {
        return new FieldReferenceExpression(HandBuiltModel.Node(), Element(index));
    }

    private Field Element(int index)
    {
        return new Field($"Item{index + 1}", number, default, default) { StorageSource = pack, StorageElementIndex = index };
    }

    private static MemberAccessExpression Access(Expression receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, receiver.Type, []));
    }

    private static string Emit(Expression expression)
    {
        BodyEmitter.ResetTemporaries();
        return BodyEmitter.Render(expression, new DiagnosticBag());
    }
}