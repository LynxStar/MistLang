using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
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
    [InlineData("hole")]
    [InlineData("local")]
    [InlineData("return")]
    [InlineData("assignment")]
    [InlineData("field assignment")]
    [InlineData("assignment through this")]
    [InlineData("argument")]
    [InlineData("inherited argument")]
    [InlineData("generic argument")]
    [InlineData("initializer argument")]
    [InlineData("constructor argument")]
    public void AShiftedPositionIsTakenByAHoleOrADeclaredTypeThatTakesIt(string use)
    {
        var (packParameter, access) = CountedRead();
        var taken = Handed(use, access, Anything());
        using var holding = use == "initializer argument"
            ? FieldReceiver.Holding((ConcreteType)((InvocationExpression)taken).Method!.DeclaringType!, "C", []) : null;

        Assert.False(Refuses(packParameter, taken));
        Assert.Equal(use != "hole", Refuses(packParameter, Handed(use, access, number)));
    }

    [Fact]
    public void APropertyPatternCanNameAShiftedPosition()
    {
        var (packParameter, access) = CountedRead();
        var all = new CatchAllPattern(HandBuiltModel.Node(), number, null);
        var pattern = new PropertyPattern(HandBuiltModel.Node(), access.Receiver.Type,
            [new PropertySubpattern(HandBuiltModel.Node(), "Item2", all, number, access.Member!)]);
        var test = new IsPatternExpression(HandBuiltModel.Node(), access.Receiver, pattern, number);

        Assert.False(Refuses(packParameter, test));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void APositionIsShiftedWhereTheElementMovedThereHasItsType(int width, bool shifted)
    {
        var (open, _) = OpenPack();
        var tuple = new TupleType([new SpreadType(open.TypeParametersList[0]), number, number]);
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("whole", tuple));
        var field = new FieldResult(tuple.PositionalFields[2], tuple, []) { TuplePosition = (tuple, 2) };
        var access = new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Item3", number, member: field);

        Assert.Equal(shifted, Refuses(open.TypeParametersList[0], new WhileStatement(access, HandBuiltModel.Block()), width));
        Assert.False(Refuses(open.TypeParametersList[0], new LocalDeclarationStatement(new LocalVariable("taken", number), access), width));
        Assert.False(Refuses(open.TypeParametersList[0], new InterpolatedStringHole(access), width));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ADirectInitializerChecksTheDeclaredStorageType(bool property, bool accepts)
    {
        var (packParameter, access) = CountedRead();
        MistType type = accepts ? Anything() : number;
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        using var closing = Monomorph.For([packParameter], [2])!.Enter();
        if(property)
        {
            PropertyEmitter.Emit(new Property("T", type, default) { Initializer = access, DeclaringType = bag }, false, false, writer, diagnostics);
        }
        else
        {
            FieldEmitter.Emit(new Field("T", type, default, default) { Initializer = access, DeclaringType = bag }, false, writer, diagnostics);
        }

        Assert.Contains("whole.Item2", writer.ToString());
        Assert.Equal(!accepts, diagnostics.ToImmutableArray().Any(reported => reported.Number == ProgramModelDiagnostics.PackElementOfUnknownType.Number));
    }

    [Theory]
    [InlineData("switch")]
    [InlineData("is")]
    [InlineData("guard")]
    [InlineData("overloaded call")]
    [InlineData("call with an inherited overload")]
    [InlineData("call that infers its type argument")]
    [InlineData("inferred local")]
    [InlineData("tuple")]
    [InlineData("anonymous object")]
    [InlineData("initializer")]
    [InlineData("inside a statement")]
    public void EveryOtherUseOfAShiftedPositionIsRefused(string use)
    {
        var (packParameter, access) = CountedRead();
        var any = Anything();
        var other = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("n", any));
        var all = new CatchAllPattern(HandBuiltModel.Node(), any, null);
        var call = (InvocationExpression)Handed(use == "call with an inherited overload" ? "inherited argument" : "argument", access, any);
        var declaring = call.Method!.DeclaringType!;
        if(use is "overloaded call" or "call with an inherited overload")
        {
            var overloaded = use == "overloaded call" ? declaring : (MemberType)((MemberAccessExpression)call.Receiver).Receiver.Type;
            overloaded.MethodsList.Add(new Method("F", any, [new Parameter("x", bag)], default) { DeclaringType = overloaded });
        }
        else if(use == "call that infers its type argument")
        {
            var inferred = new TypeParameter("T", 0, declaring.Scope, null);
            call.Method.TypeParametersList.Add(inferred);
            call = new InvocationExpression(HandBuiltModel.Node(), call.Receiver, [access], any, call.Method, [inferred]);
        }

        object made = use switch
        {
            "switch" => new SwitchExpression(HandBuiltModel.Node(), access, [new SwitchArm(HandBuiltModel.Node(), all, null, other)], any),
            "is" => new IsPatternExpression(HandBuiltModel.Node(), access, all, any),
            "guard" => new SwitchExpression(HandBuiltModel.Node(), other, [new SwitchArm(HandBuiltModel.Node(), all, access, other)], any),
            "tuple" => new TupleLiteralExpression(HandBuiltModel.Node(), [access, other], [null, null], new TupleType([any, any])),
            "anonymous object" => new AnonymousObjectExpression(HandBuiltModel.Node(), [access], new AnonymousType(["Flag"], [any])),
            "initializer" => new NewExpression(HandBuiltModel.Node(), bag, [], null, [new ObjectInitializerAssignment(HandBuiltModel.Node(), "X", access, any)], null),
            "inferred local" => new LocalDeclarationStatement(
                new LocalVariable("taken", any) { DeclarationNode = new InferredVariableDeclarationVariableDeclarationStatementNode() }, access),
            "inside a statement" => new ExpressionStatement(new TupleLiteralExpression(HandBuiltModel.Node(), [access, other], [null, null], new TupleType([any, any]))),
            _ => call,
        };

        Assert.True(Refuses(packParameter, made));
    }

    private static object Handed(string use, MemberAccessExpression access, MistType target)
    {
        var owner = HandBuiltModel.Class("C");
        var method = new Method("F", target, [new Parameter("x", target)], default) { DeclaringType = owner };
        owner.MethodsList.Add(method);
        var constructor = new Constructor("C", owner, [new Parameter("x", target)], default) { DeclaringType = owner };
        owner.ConstructorsList.Add(constructor);
        var local = new LocalVariable("taken", target);
        var field = new Field("held", target, default, default) { DeclaringType = owner };
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("c", use == "inherited argument" ? HandBuiltModel.Class("E", owner) : owner));
        if(use == "generic argument")
        {
            method.TypeParametersList.Add(new TypeParameter("T", 0, owner.Scope, null));
        }

        return use switch
        {
            "hole" => new InterpolatedStringHole(access),
            "local" => new LocalDeclarationStatement(local, access),
            "return" => new ReturnStatement(access, target),
            "assignment" => new AssignmentExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), local), access, target),
            "field assignment" => new AssignmentExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), field), access, target),
            "assignment through this" => new AssignmentExpression(HandBuiltModel.Node(), Access(new ThisExpression(HandBuiltModel.Node(), owner), field), access, target),
            "argument" or "inherited argument" or "generic argument" => new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), receiver, "F", target), [access], target, method, [target]),
            "initializer argument" => new InvocationExpression(HandBuiltModel.Node(), new FunctionReferenceExpression(HandBuiltModel.Node(), null, method, target), [access], target, method, [target]),
            _ => new NewExpression(HandBuiltModel.Node(), owner, [access], constructor, [], [target]),
        };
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

    private static bool Refuses(TypeParameter packParameter, object consumer, int width = 2)
    {
        var diagnostics = new DiagnosticBag();
        using var closing = Monomorph.For([packParameter], [width])!.Enter();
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