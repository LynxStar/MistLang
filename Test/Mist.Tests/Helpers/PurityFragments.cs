using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Tests.Helpers;

internal sealed partial class PurityFragments
{
    public static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };
    public static readonly MemberModifiers Pure = Public with { IsPure = true, IsReadonly = true };
    public static readonly MemberModifiers PureStatic = Pure with { IsStatic = true };
    public static readonly MemberModifiers Local = Public with { IsLocal = true };
    private static readonly MemberModifiers LocalReadonly = Local with { IsReadonly = true };
    private static readonly MemberModifiers Static = Public with { IsStatic = true };
    public static readonly MemberModifiers ReadonlyStatic = Static with { IsReadonly = true };

    private readonly HandBuiltModel model = new();

    public ClassType Integer { get; }
    public ClassType Text { get; }
    private readonly ClassType boolean;
    private readonly ClassType unit;
    private readonly ClassType probe = HandBuiltModel.Class("Probe");
    private readonly ClassType clock = HandBuiltModel.Class("Clock");
    private readonly Field ticks;
    private readonly ClassType box = HandBuiltModel.Class("Box");
    private readonly Field n;
    private readonly ClassType bag = HandBuiltModel.Class("Bag");
    private readonly Field count;
    private readonly StructType cell = HandBuiltModel.Struct("Cell");
    private readonly Field inner;
    private readonly ClassType handle = HandBuiltModel.Class("Handle");
    private readonly Field fd;

    public PurityFragments()
    {
        Integer = Primitive("Int32");
        Text = Primitive("String");
        boolean = Primitive("Boolean");
        unit = Primitive("Void");
        ticks = Field(clock, "Ticks", Integer, isStatic: true);
        _ = Field(clock, "Limit", Integer, isStatic: true, isReadonly: true);
        n = Field(box, "N", Integer);
        _ = PureConstructor(box);
        count = Field(bag, "Count", Integer);
        _ = PureConstructor(bag);
        var item = Input("item", Integer);
        _ = Method(bag, "Add", unit, Local, HandBuiltModel.Block(new ExpressionStatement(Assign(new FieldReferenceExpression(Node(), count), Ref(item)))), item);
        _ = Method(bag, "Size", Integer, LocalReadonly, Returning(new FieldReferenceExpression(Node(), count)));
        _ = Method(bag, "Poke", unit, Public, HandBuiltModel.Block(WriteStatic(ticks)));
        inner = Field(cell, "Inner", box, ownership: OwnershipKind.Owned);
        _ = PureConstructor(cell);
        handle.Modifiers = Public with { Discipline = SubstructuralDiscipline.Linear };
        fd = Field(handle, "Fd", Integer);
        var opened = Input("fd", Integer);
        handle.ConstructorsList.Add(new Constructor("Handle", handle, [opened.Parameter!], Public)
        {
            DeclaringType = handle,
            Body = HandBuiltModel.Block(new ExpressionStatement(Assign(new FieldReferenceExpression(Node(), fd), Ref(opened)))),
        });
        _ = Method(handle, "Drop", unit, Public, HandBuiltModel.Block(WriteStatic(ticks)));
    }

    public IReadOnlyList<Diagnostic> AbstractAutoGetterAnsweredByAnImpureImplementation()
    {
        var shape = Contract("IShape");
        var area = new Property("Area", Integer, Public) { DeclaringType = shape, Getter = new PropertyAccessor() };
        shape.PropertiesList.Add(area);
        var square = Implementer("Sq", shape);
        square.PropertiesList.Add(new Property("Area", Integer, Public)
        {
            DeclaringType = square,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(WriteStatic(ticks), new ReturnStatement(StaticRead(ticks), Integer)) },
        });
        var s = Input("s", shape);
        var measure = Method(probe, "Measure", Integer, PureStatic,
            Returning(new MemberAccessExpression(Node(37), Ref(s), "Area", Integer, member: new PropertyResult(area, shape, []))), s);
        return Judge(new PurityAnalyzer(), measure, shape, square);
    }

    public IReadOnlyList<Diagnostic> AbstractDefaultBodyReplacedByAnImpureImplementation()
    {
        var shape = Contract("IShape");
        var slot = Method(shape, "Area", Integer, Public, Returning(Literal(Integer, 1L)));
        var square = Implementer("Sq", shape);
        _ = Method(square, "Area", Integer, Public, HandBuiltModel.Block(WriteStatic(ticks), new ReturnStatement(StaticRead(ticks), Integer)));
        var s = Input("s", shape);
        var measure = Method(probe, "Measure", Integer, PureStatic, Returning(Call(slot, Ref(s), 37)), s);
        return Judge(new PurityAnalyzer(), measure, shape, square);
    }

    public IReadOnlyList<Diagnostic> FrozenMethodGroupToPureFunc()
    {
        var cold = HandBuiltModel.OwnedClass("Cold");
        var held = Field(cold, "Count", Integer);
        var peek = Method(cold, "Peek", Integer, Pure, Returning(new FieldReferenceExpression(Node(), held)));
        peek.DeclaredThisTier = ThisTier.Frozen;
        var c = new LocalVariable("c", cold) { Ownership = OwnershipKind.Owned, WrittenOwnership = OwnershipKind.Owned };
        var f = new LocalVariable("f", Function(pure: true, Integer));
        var main = Method(probe, "Main", unit, Static, HandBuiltModel.Block(
            new LocalDeclarationStatement(c, new NewExpression(Node(), cold, [], PureConstructor(cold), [], [])),
            new LocalDeclarationStatement(f, new FunctionReferenceExpression(Node(37), Ref(c), peek, f.Type))));
        return Judge(new PurityAnalyzer(), main);
    }

    public IReadOnlyList<Diagnostic> ImplicitCloneOfAFrozenInputThroughAnImpureClone()
    {
        box.MethodsList.Add(new Method("Clone", box, [], Public)
        {
            DeclaringType = box,
            ReturnOwnership = OwnershipKind.Owned,
            Body = HandBuiltModel.Block(WriteStatic(ticks), new ReturnStatement(Literal(box), box)),
        });
        var b = Input("b", box, OwnershipKind.Frozen);
        var c = new LocalVariable("c", box) { Ownership = OwnershipKind.Owned };
        var take = Method(probe, "Take", Integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(c, new CloneExpression(Node(37), Ref(b))),
            new ExpressionStatement(Assign(Access(Ref(c), n), Literal(Integer, 5L))),
            new ReturnStatement(Access(Ref(c), n), Integer)), b);
        return Judge(new PurityAnalyzer(), take);
    }

    public IReadOnlyList<Diagnostic> ImpureMethodGroupToPureFunc()
    {
        var ops = HandBuiltModel.Class("Ops");
        var argument = Input("n", Integer);
        var bump = Method(ops, "Bump", Integer, Static, HandBuiltModel.Block(WriteStatic(ticks), new ReturnStatement(Ref(argument), Integer)), argument);
        var f = new LocalVariable("f", Function(pure: true, Integer, Integer));
        var main = Method(probe, "Main", unit, Static, HandBuiltModel.Block(
            new LocalDeclarationStatement(f, new FunctionReferenceExpression(Node(37), new TypeReferenceExpression(Node(), ops), bump, f.Type))));
        return Judge(new PurityAnalyzer(), main);
    }

    public IReadOnlyList<Diagnostic> LocalMethodReadsThroughAnArgument()
    {
        var other = Input("other", bag);
        var peek = Method(bag, "Peek", Integer, Local, Returning(Access(Ref(other), count, 37)), other);
        return Judge(new PurityAnalyzer(), peek);
    }

    public IReadOnlyList<Diagnostic> LocalReadonlyMethodWritesItsInstance()
    {
        var reset = Method(bag, "Reset", unit, LocalReadonly,
            HandBuiltModel.Block(new ExpressionStatement(Assign(new FieldReferenceExpression(Node(37), count), Literal(Integer, 0L)))));
        return Judge(new PurityAnalyzer(), reset);
    }

    public IReadOnlyList<Diagnostic> LocalTypeMemberReadsAnArgument()
    {
        var acc = HandBuiltModel.Class("Acc");
        acc.Modifiers = Local;
        var total = Field(acc, "Total", Integer);
        var other = Input("other", acc);
        var peek = Method(acc, "Peek", Integer, Local, Returning(Access(Ref(other), total, 37)), other);
        return Judge(new PurityAnalyzer(), peek);
    }

    public IReadOnlyList<Diagnostic> PureConstructorChainsToAnUnmarkedOne()
    {
        var holder = HandBuiltModel.Class("Box");
        var seeded = Field(holder, "N", Integer);
        var unmarked = new Constructor("Box", holder, [], Public)
        {
            DeclaringType = holder,
            Body = HandBuiltModel.Block(new ExpressionStatement(Assign(new FieldReferenceExpression(Node(), seeded), StaticRead(ticks)))),
        };
        var chaining = new Constructor("Box", holder, [new Parameter("k", Integer)], Pure)
        {
            DeclaringType = holder,
            ChainKind = ConstructorChainKind.This,
            ChainedConstructor = unmarked,
            DeclarationNode = Node(37),
            Body = HandBuiltModel.Block(),
        };
        holder.ConstructorsList.Add(unmarked);
        holder.ConstructorsList.Add(chaining);
        return Judge(new PurityAnalyzer(), chaining);
    }

    public IReadOnlyList<Diagnostic> PureLambdaWritesACapturedLocal()
    {
        var total = new LocalVariable("total", Integer);
        var argument = new LocalVariable("n", Integer);
        var promised = Function(pure: true, Integer, Integer);
        var lambda = new LambdaExpression(Node(), [argument], null, HandBuiltModel.Block(
            new ExpressionStatement(Assign(Ref(total, 37), Ref(argument))),
            new ReturnStatement(Ref(argument), Integer)), false, promised)
        { IsPure = true };
        var main = Method(probe, "Main", unit, Static, HandBuiltModel.Block(
            new LocalDeclarationStatement(total, Literal(Integer, 0L)),
            new LocalDeclarationStatement(new LocalVariable("f", promised), lambda)));
        return Judge(new PurityAnalyzer(), main);
    }

    public IReadOnlyList<Diagnostic> PureMethodAllocatesThroughAnImplicitConstructorWithAnImpureInitializer()
    {
        var pair = HandBuiltModel.Struct("Pair");
        _ = Field(pair, "A", Integer);
        pair.ConstructorsList.Add(new Constructor("Pair", pair, [new Parameter("a", Integer)], Public) { DeclaringType = pair, Body = HandBuiltModel.Block() });
        var bare = HandBuiltModel.Class("Bare");
        var seeded = Field(bare, "N", Integer);
        seeded.Initializer = StaticRead(ticks);
        _ = Field(bare, "P", pair);
        var b = new LocalVariable("b", bare);
        var direct = Method(probe, "Direct", Integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(b, new NewExpression(Node(37), bare, [], null, [], null)),
            new ReturnStatement(Access(Ref(b), seeded), Integer)));
        return Judge(new PurityAnalyzer(), direct);
    }

    public IReadOnlyList<Diagnostic> PureMethodAwaitsAnImpureCall()
    {
        var task = model.Type("Task<>");
        var drop = Method(task, "Drop", Integer, Public with { IsIntrinsic = true }, null);
        var pending = model.Interner.GetOrCreateConstructedType(task, [Integer]);
        var callee = Method(probe, "Impure", pending, Static, null);
        var wait = Method(probe, "Wait", Integer, PureStatic,
            Returning(Call(drop, Call(callee, null, 37), 37)));
        return Judge(new PurityAnalyzer(), wait);
    }

    public IReadOnlyList<Diagnostic> PureMethodCallsAnImpureConversion()
    {
        var meters = HandBuiltModel.Struct("Meters");
        var made = Field(meters, "made", Integer, isStatic: true);
        var conversion = new CastOperator(Integer, new Parameter("m", meters), false, Static)
        {
            DeclaringType = meters,
            Body = HandBuiltModel.Block(WriteStatic(made), new ReturnStatement(Literal(Integer, 1L), Integer)),
        };
        meters.CastOperatorsList.Add(conversion);
        var m = Input("m", meters);
        var read = Method(meters, "Read", Integer, PureStatic,
            Returning(new CastExpression(Node(37), Ref(m), Integer, [new ConversionFunction(conversion, meters, Integer)], Integer)), m);
        return Judge(new PurityAnalyzer(), read);
    }

    public IReadOnlyList<Diagnostic> PureMethodCallsAnImpureOperator()
    {
        var tally = HandBuiltModel.Struct("Tally");
        var made = Field(tally, "made", Integer, isStatic: true);
        var v = Field(tally, "v", Integer);
        var plus = new Operator(OperatorKind.Plus, tally, [new Parameter("a", tally), new Parameter("b", tally)], Static)
        {
            DeclaringType = tally,
            Body = HandBuiltModel.Block(WriteStatic(made), new ReturnStatement(Literal(tally), tally)),
        };
        tally.OperatorsList.Add(plus);
        var t = Input("t", tally);
        var twice = Method(tally, "Twice", Integer, PureStatic,
            Returning(Access(new BinaryExpression(Node(37), Ref(t), BinaryOperatorKind.Add, Ref(t), tally) { Operator = plus }, v)), t);
        return Judge(new PurityAnalyzer(), twice);
    }

    public IReadOnlyList<Diagnostic> PureMethodCallsAnUnmarkedMethod()
    {
        var now = Method(clock, "Now", Integer, Static, Returning(StaticRead(ticks)));
        var sample = Method(clock, "Sample", Integer, PureStatic, Returning(Call(now, null, 37)));
        return Judge(new PurityAnalyzer(), sample);
    }

    public IReadOnlyList<Diagnostic> PureMethodCallsConsole()
    {
        var console = HandBuiltModel.Class("Console");
        var writeLine = Method(console, "WriteLine", unit, Static with { IsClrProjected = true }, null, Input("value", Text));
        var say = Method(probe, "Say", Integer, PureStatic, HandBuiltModel.Block(
            new ExpressionStatement(Call(writeLine, null, 37, Literal(Text, "said"))),
            new ReturnStatement(Literal(Integer, 1L), Integer)));
        return Judge(new PurityAnalyzer(), say);
    }

    public IReadOnlyList<Diagnostic> PureMethodHoldsALinearWithAnImpureDrop()
    {
        var h = new LocalVariable("h", handle);
        var open = Method(probe, "Open", Integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(h, new NewExpression(Node(37), handle, [Literal(Integer, 1L)], handle.ConstructorsList[0], [], [Integer])),
            new ReturnStatement(Access(Ref(h), fd), Integer)));
        return Judge(new PurityAnalyzer(), open);
    }

    public IReadOnlyList<Diagnostic> PureMethodInvokesAPlainFunctionValue()
    {
        var f = Input("f", Function(pure: false, Integer, Integer));
        var apply = Method(probe, "Apply", Integer, PureStatic,
            Returning(new InvocationExpression(Node(37), Ref(f), [Literal(Integer, 1L)], Integer, null, [Integer])), f);
        return Judge(new PurityAnalyzer(), apply);
    }

    public IReadOnlyList<Diagnostic> PureMethodIteratesAnImpureCollection()
    {
        var (declared, loop) = ImpureLoop();
        var sum = Method(probe, "Sum", Integer, PureStatic, HandBuiltModel.Block(declared, loop, new ReturnStatement(Literal(Integer, 0L), Integer)));
        return Judge(new PurityAnalyzer(), sum);
    }

    public IReadOnlyList<Diagnostic> PureMethodLaundersAWriteThroughNestedLambdas()
    {
        var b = Input("b", box);
        var action = Function(pure: false, unit);
        var inner = new LocalVariable("inner", action);
        var outer = new LocalVariable("outer", action);
        var writing = new LambdaExpression(Node(), [], null,
            HandBuiltModel.Block(new ExpressionStatement(Assign(Access(Ref(b), n), Literal(Integer, 1L)))), false, action);
        var forwarding = new LambdaExpression(Node(), [], null,
            HandBuiltModel.Block(new ExpressionStatement(new InvocationExpression(Node(), Ref(inner), [], unit, null, []))), false, action);
        var launder = Method(probe, "Launder", Integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(inner, writing),
            new LocalDeclarationStatement(outer, forwarding),
            new ExpressionStatement(new InvocationExpression(Node(37), Ref(outer), [], unit, null, [])),
            new ReturnStatement(Literal(Integer, 1L), Integer)), b);
        return Judge(new PurityAnalyzer(), launder);
    }

    public IReadOnlyList<Diagnostic> PureMethodReadsAMutableField()
    {
        var peek = Method(bag, "Peek", Integer, Pure, Returning(new FieldReferenceExpression(Node(37), count)));
        return Judge(new PurityAnalyzer(), peek);
    }

    public IReadOnlyList<Diagnostic> PureMethodReadsASpanParameter()
    {
        var s = Input("s", SpanOfTwo());
        var first = Method(probe, "First", Integer, PureStatic, Returning(new IndexExpression(Node(37), Ref(s), Literal(Integer, 0L), Integer)), s);
        return Judge(new PurityAnalyzer(), first);
    }

    public IReadOnlyList<Diagnostic> PureMethodReadsAnImpureIndexer()
    {
        var log = HandBuiltModel.Class("Log");
        var reads = Field(log, "reads", Integer, isStatic: true);
        var stored = Field(log, "cell", Integer);
        var indexer = new Indexer(Integer, [new Parameter("i", Integer)], Public)
        {
            DeclaringType = log,
            Getter = new PropertyAccessor
            {
                Body = HandBuiltModel.Block(
                    new ExpressionStatement(Assign(new FieldReferenceExpression(Node(), reads), Literal(Integer, 1L))),
                    new ReturnStatement(new FieldReferenceExpression(Node(), stored), Integer)),
            },
        };
        log.IndexersList.Add(indexer);
        var peek = Method(log, "Peek", Integer, Pure,
            Returning(new IndexExpression(Node(37), new ThisExpression(Node(), log), Literal(Integer, 0L), Integer) { Indexer = indexer }));
        return Judge(new PurityAnalyzer(), peek);
    }

    public IReadOnlyList<Diagnostic> PureMethodReadsTheCountOfAnUnrestrictedList()
    {
        var (list, listOfInt) = IntrinsicList();
        var countOf = new Property("Count", Integer, LocalReadonly with { IsIntrinsic = true }) { DeclaringType = list, Getter = new PropertyAccessor() };
        list.PropertiesList.Add(countOf);
        var xs = Input("xs", listOfInt);
        var bad = Method(probe, "Bad", Integer, PureStatic,
            Returning(new MemberAccessExpression(Node(37), Ref(xs), "Count", Integer, member: new PropertyResult(countOf, listOfInt, []))), xs);
        return Judge(new PurityAnalyzer(), bad);
    }

    public IReadOnlyList<Diagnostic> PureMethodRunsAnAsyncBlock()
    {
        var taskOfInt = model.Interner.GetOrCreateConstructedType(model.Type("Task<>"), [Integer]);
        var run = Method(probe, "Run", taskOfInt, PureStatic,
            Returning(new AsyncBlockExpression(Node(37), Returning(Literal(Integer, 1L)), taskOfInt, false)));
        return Judge(new PurityAnalyzer(), run);
    }

    public IReadOnlyList<Diagnostic> PureMethodStoresAFrozenReference()
    {
        var holder = HandBuiltModel.Class("Holder");
        var item = Field(holder, "Item", bag);
        var b = Input("b", bag, OwnershipKind.Frozen);
        var h = new LocalVariable("h", holder);
        var keep = Method(probe, "Keep", Integer, PureStatic, HandBuiltModel.Block(
            new LocalDeclarationStatement(h, new NewExpression(Node(), holder, [], PureConstructor(holder), [], [])),
            new ExpressionStatement(Assign(Access(Ref(h), item), Ref(b, 37))),
            new ReturnStatement(Literal(Integer, 1L), Integer)), b);
        return Judge(new PurityAnalyzer(), keep);
    }

    public IReadOnlyList<Diagnostic> PureMethodWritesASpanParameter()
    {
        var s = Input("s", SpanOfTwo());
        var fill = Method(probe, "Fill", Integer, PureStatic, HandBuiltModel.Block(
            new ExpressionStatement(Assign(new IndexExpression(Node(37), Ref(s), Literal(Integer, 0L), Integer), Literal(Integer, 1L))),
            new ReturnStatement(Literal(Integer, 1L), Integer)), s);
        return Judge(new PurityAnalyzer(), fill);
    }

    public IReadOnlyList<Diagnostic> PureMethodWritesAStatic()
    {
        var bump = Method(clock, "Bump", Integer, PureStatic, HandBuiltModel.Block(
            new ExpressionStatement(Assign(new FieldReferenceExpression(Node(37), ticks), Literal(Integer, 1L))),
            new ReturnStatement(Literal(Integer, 1L), Integer)));
        return Judge(new PurityAnalyzer(), bump);
    }

    public IReadOnlyList<Diagnostic> PureMethodWritesAnElementOfAFrozenList()
    {
        var (list, listOfInt) = IntrinsicList();
        var indexer = new Indexer(Integer, [new Parameter("index", Integer)], Public with { IsIntrinsic = true })
        {
            DeclaringType = list,
            Getter = new PropertyAccessor { OwnModifiers = LocalReadonly },
            Setter = new PropertyAccessor { OwnModifiers = Local },
        };
        list.IndexersList.Add(indexer);
        var xs = Input("xs", listOfInt, OwnershipKind.Frozen);
        var poke = Method(probe, "Poke", Integer, PureStatic, HandBuiltModel.Block(
            new ExpressionStatement(Assign(new IndexExpression(Node(37), Ref(xs), Literal(Integer, 0L), Integer) { Indexer = indexer }, Literal(Integer, 1L))),
            new ReturnStatement(Literal(Integer, 0L), Integer)), xs);
        return Judge(new PurityAnalyzer(), poke);
    }

    public IReadOnlyList<Diagnostic> PureTypeMemberWrites()
    {
        var acc = HandBuiltModel.Class("Acc");
        acc.Modifiers = Pure;
        var total = Field(acc, "Total", Integer);
        var argument = Input("n", Integer);
        var set = Method(acc, "Set", unit, Pure,
            HandBuiltModel.Block(new ExpressionStatement(Assign(new FieldReferenceExpression(Node(37), total), Ref(argument)))), argument);
        return Judge(new PurityAnalyzer(), set);
    }

    public IReadOnlyList<Diagnostic> ReadonlyTypeSettablePropertyReadThroughAnUnrestrictedReference()
    {
        var frozenType = HandBuiltModel.Class("R");
        frozenType.Modifiers = Public with { IsReadonly = true };
        var x = new Property("X", Integer, Public with { IsReadonly = true })
        {
            DeclaringType = frozenType,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        frozenType.PropertiesList.Add(x);
        var r = Input("r", frozenType);
        var peek = Method(probe, "Peek", Integer, PureStatic,
            Returning(new MemberAccessExpression(Node(37), Ref(r), "X", Integer, member: new PropertyResult(x, frozenType, []))), r);
        return Judge(new PurityAnalyzer(), peek);
    }

    public IReadOnlyList<Diagnostic> StaticInitializerLambdaConvertingToAPureFunctionType()
    {
        var holder = HandBuiltModel.Class("Holder");
        var reader = Function(pure: true, Integer);
        var lambda = new LambdaExpression(Node(), [], null, HandBuiltModel.Block(
            new ExpressionStatement(Assign(StaticRead(ticks, 37), Literal(Integer, 1L))),
            new ReturnStatement(Literal(Integer, 1L), Integer)), false, reader);
        var stored = Field(holder, "R", reader, isStatic: true, isReadonly: true);
        stored.Initializer = lambda;
        return model.Analyze(new PurityAnalyzer(), lambda, owner: holder, member: stored);
    }

    public IReadOnlyList<Diagnostic> StructLocalMemberWritesThroughAnOwnedFieldOfACopy()
    {
        var target = new MemberAccessExpression(Node(37), new FieldReferenceExpression(Node(), inner), "N", Integer, member: new FieldResult(n, box, []));
        var bump = Method(cell, "Bump", unit, Local, HandBuiltModel.Block(new ExpressionStatement(Assign(target, Literal(Integer, 42L)))));
        return Judge(new PurityAnalyzer(), bump);
    }

    private (LocalDeclarationStatement Declared, ForEachStatement Loop) ImpureLoop()
    {
        var sequence = HandBuiltModel.Class("Seq");
        var enumerator = HandBuiltModel.Struct("Enumerator");
        var getEnumerator = Method(sequence, "GetEnumerator", enumerator, Public,
            HandBuiltModel.Block(WriteStatic(ticks), new ReturnStatement(Literal(enumerator), enumerator)));
        var s = new LocalVariable("s", sequence);
        var declared = new LocalDeclarationStatement(s, new NewExpression(Node(), sequence, [], null, [], null));
        var loop = new ForEachStatement(new LocalVariable("x", Integer), Ref(s, 37), HandBuiltModel.Block()) { GetEnumerator = getEnumerator };
        return (declared, loop);
    }

    private (ClassType List, ConstructedType OfInt) IntrinsicList()
    {
        var list = model.Type("List<>");
        list.Modifiers = Public with { IsIntrinsic = true };
        return (list, model.Interner.GetOrCreateConstructedType(list, [Integer]));
    }

    private ConstructedType SpanOfTwo()
    {
        var span = new StructType("Span<,>", "Standard", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsRef = true, IsIntrinsic = true } };
        return model.Interner.GetOrCreateConstructedType(span, [Integer, model.Interner.LiftLiteral(Integer, 2L)]);
    }

    private ClassType Primitive(string name)
    {
        var type = model.Type(name);
        type.Modifiers = new MemberModifiers { IsReadonly = true, IsIntrinsic = true };
        return type;
    }

    public FunctionType Function(bool pure, IMistType returns, params IMistType[] parameters)
    {
        return model.Interner.GetOrCreateFunctionType(parameters, returns, pure);
    }

    private IReadOnlyList<Diagnostic> Judge(IProgramAnalyzer analyzer, Method member, params MistType[] types)
    {
        return model.Analyze(analyzer, member.Body, types, member.DeclaringType, member);
    }

    private static AbstractType Contract(string name)
    {
        return new AbstractType(name, "Probe", new Scope(null), null, null);
    }

    private static ClassType Implementer(string name, AbstractType contract, bool declared = false)
    {
        var type = declared
            ? new ClassType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>(37))
            : HandBuiltModel.Class(name);
        type.BaseAbstractTypes.Add(contract);
        return type;
    }

    private static Field Field(
        ConcreteType owner, string name, IMistType type, bool isStatic = false, bool isReadonly = false, OwnershipKind ownership = OwnershipKind.Unrestricted)
    {
        var field = new Field(name, type, ownership, Public with { IsStatic = isStatic, IsReadonly = isReadonly }) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        return field;
    }

    private static Constructor PureConstructor(ConcreteType owner)
    {
        var constructor = new Constructor(owner.Name, owner, [], Pure) { DeclaringType = owner, Body = HandBuiltModel.Block() };
        owner.ConstructorsList.Add(constructor);
        return constructor;
    }

    private static Method Method(MemberType owner, string name, IMistType returns, MemberModifiers modifiers, Block? body, params LocalVariable[] inputs)
    {
        var method = new Method(name, returns, [.. inputs.Select(input => input.Parameter!)], modifiers) { DeclaringType = owner, Body = body };
        owner.MethodsList.Add(method);
        return method;
    }

    private static LocalVariable Input(string name, IMistType type, OwnershipKind ownership = OwnershipKind.Unrestricted, bool isRef = false)
    {
        return new LocalVariable(name, type)
        {
            Ownership = ownership,
            IsRef = isRef,
            Parameter = new Parameter(name, type, new ParameterModifier(false, isRef, ownership)),
        };
    }

    private static SyntaxNode Node(int offset = 0)
    {
        return HandBuiltModel.Node(offset);
    }

    private static LiteralExpression Literal(IMistType type, object? value = null)
    {
        return HandBuiltModel.Literal(type, value);
    }

    private static LocalReferenceExpression Ref(LocalVariable local, int offset = 0)
    {
        return new LocalReferenceExpression(Node(offset), local);
    }

    private static MemberAccessExpression Access(Expression receiver, Field field, int offset = 0)
    {
        return new MemberAccessExpression(Node(offset), receiver, field.Name, field.Type, member: new FieldResult(field, receiver.Type, []));
    }

    private static MemberAccessExpression StaticRead(Field field, int offset = 0)
    {
        var owner = field.DeclaringType!;
        return new MemberAccessExpression(Node(offset), new TypeReferenceExpression(Node(), owner), field.Name, field.Type, member: new FieldResult(field, owner, []));
    }

    private static AssignmentExpression Assign(Expression target, Expression value)
    {
        return new AssignmentExpression(Node(), target, value, target.Type);
    }

    private ExpressionStatement WriteStatic(Field field)
    {
        return new ExpressionStatement(Assign(StaticRead(field), Literal(Integer, 1L)));
    }

    private static Block Returning(Expression value)
    {
        return HandBuiltModel.Block(new ReturnStatement(value, value.Type));
    }

    private static InvocationExpression Call(Method method, Expression? receiver, int offset, params Expression[] arguments)
    {
        Expression callee = receiver is null
            ? new MethodReferenceExpression(Node(), method)
            : new MemberAccessExpression(Node(), receiver, method.Name, method.ReturnType);
        return new InvocationExpression(Node(offset), callee, arguments, method.ReturnType, method, [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}