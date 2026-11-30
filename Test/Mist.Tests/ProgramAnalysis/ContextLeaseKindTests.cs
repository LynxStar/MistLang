using System.Runtime.CompilerServices;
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
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Ownership-v3 Requirement 20.2 for every kind of model node: each kind that runs a member's body carries the value in context
/// as an implicit Lease where the member runs, and the flow judges it there, so a writer reached through any kind is refused
/// beside a pending reader exactly as its argument twin is. The kinds come from the model itself, as in
/// <see cref="BodyWalkerCoverageTest"/>: a kind added later belongs to neither list and fails the table until it is placed.
/// </summary>
[Trait("Tier", "2")]
public sealed class ContextLeaseKindTests
{
    private static readonly Type[] NodeBases = [typeof(Expression), typeof(Statement), typeof(Pattern), typeof(InterpolatedStringPart)];

    private static readonly string?[] NodeNamespaces = [typeof(Expression).Namespace, typeof(Statement).Namespace, typeof(Pattern).Namespace];

    private static readonly HashSet<Type> RunNoMember =
    [
        typeof(AnonymousObjectExpression), typeof(ArrayCreationExpression), typeof(ArrayLiteralExpression), typeof(AsExpression),
        typeof(AssignmentExpression), typeof(AsyncBlockExpression), typeof(AsyncExpression), typeof(BackingFieldReferenceExpression), typeof(Block),
        typeof(BreakStatement), typeof(CatchAllPattern), typeof(CloneExpression), typeof(CoalesceExpression), typeof(ComparisonPattern),
        typeof(ConjunctionPattern), typeof(DefaultExpression), typeof(DisjunctionPattern), typeof(ElementReadExpression), typeof(ErrorExpression),
        typeof(ExpressionStatement), typeof(FieldReferenceExpression), typeof(ForStatement), typeof(IfStatement),
        typeof(InterpolatedStringExpression), typeof(InterpolatedStringHole), typeof(InterpolatedStringText), typeof(IsPatternExpression),
        typeof(ListPatternElement), typeof(LiteralExpression), typeof(LocalFunctionStatement), typeof(LocalReferenceExpression),
        typeof(MethodGroupExpression), typeof(MethodReferenceExpression), typeof(NamespaceReferenceExpression), typeof(NegatedPattern),
        typeof(PropertyPattern), typeof(RangeExpression), typeof(RegexLiteralExpression), typeof(RegexPattern), typeof(ReplaceExpression),
        typeof(ResultConstructionExpression), typeof(ResultIdentityExpression), typeof(ResultPropagationExpression), typeof(ReturnStatement),
        typeof(SpreadExpression), typeof(StackallocExpression), typeof(SwapExpression), typeof(SwitchArm), typeof(SwitchExpression),
        typeof(ThisExpression), typeof(TupleDeconstructionStatement), typeof(TupleLiteralExpression), typeof(TuplePattern),
        typeof(TypeLiteralExpression), typeof(TypeReferenceExpression), typeof(TypeTestPattern), typeof(UnboundContextualExpression),
        typeof(UnboundLambdaExpression), typeof(UnresolvedExpression), typeof(UnsupportedStatement), typeof(VoidLiteralExpression),
        typeof(WhileStatement),
    ];

    private static readonly HashSet<Type> Captures = [typeof(LambdaExpression), typeof(FunctionReferenceExpression)];

    private readonly OwnedSlotFragments f = new();
    private readonly IMistType task;
    private readonly Method drop;
    private readonly Method peek;
    private readonly Method peekNow;
    private readonly Method bumpNow;
    private readonly ClassType box;
    private readonly LocalVariable tk;
    private readonly LocalVariable b;

    public ContextLeaseKindTests()
    {
        var definition = f.Model.Type("Task<>");
        definition.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant, IsIntrinsic = true };
        drop = new Method("Drop", f.Int32, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = definition };
        definition.MethodsList.Add(drop);
        task = f.Model.Interner.GetOrCreateConstructedType(definition, [f.Int32]);
        peek = Reader("Peek", task, writes: false, isAsync: true);
        peekNow = Reader("PeekNow", f.Int32, writes: false, isAsync: false);
        bumpNow = Reader("BumpNow", f.Int32, writes: true, isAsync: false);
        box = Class("Box", default);
        tk = Local("tk", f.Ticket);
        b = Local("b", box);
    }

    public static TheoryData<string> Kinds => [.. KindNames];

    private static string[] KindNames => ["invocation", "new", "field initializer", "getter", "setter", "static property", "extension property", "indexer", "indexer setter",
        "operator", "unary", "compound operator", "compound target", "cast", "conversion", "object initializer", "foreach", "property pattern", "list pattern",
        "inserted drop", "with release"];

    [Fact]
    public void EveryNodeKindThatRunsAMemberCarriesTheInstalledValueAsAFrozenLease()
    {
        var kinds = typeof(Expression).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } && !type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false) && !type.Name.Contains('<')
                && (NodeBases.Any(nodeBase => nodeBase.IsAssignableFrom(type)) || NodeNamespaces.Contains(type.Namespace)))
            .ToHashSet();
        var running = KindNames.Select(kind => (Kind: kind, Use: Use(kind, peekNow))).ToList();
        var placed = running.Select(row => row.Use.Runs).ToHashSet();

        var unplaced = kinds.Except(placed).Except(RunNoMember).Except(Captures).Select(type => type.Name).Order().ToList();
        Assert.True(unplaced.Count == 0, "Node kinds that neither carry the context Lease nor are listed as running no member: " + string.Join(", ", unplaced));

        foreach(var (kind, use) in running)
        {
            var reads = Reads(use);
            var argument = Assert.Single(reads.ArgumentsOf(use.Anchor));
            Assert.True(argument.Argument is LocalReferenceExpression { Local: var lender } && ReferenceEquals(lender, tk), kind);
            Assert.True(argument.Taken.Ownership == OwnershipKind.Frozen, kind);
        }
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void AWriterReachedThroughAnyKindIsRefusedBesideAPendingReader(string kind)
    {
        var use = Use(kind, bumpNow);
        var a = Local("a", task);

        var found = Flow(use, Declare(a, Invoke(peek, 0)), use.Statement, Run(Await(Ref(a))));

        Assert.Equal([("MIST0229", 37), ("MIST0229", 37)], found.Select(only => (only.Number.Value, Assert.IsType<SourceRange>(only.Location).Offset)));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void AWriterReachedThroughAnyKindIsAdmittedOnceTheReaderIsAwaited(string kind)
    {
        var use = Use(kind, bumpNow);
        var a = Local("a", task);

        Assert.Empty(Flow(use, Declare(a, Invoke(peek, 0)), Run(Await(Ref(a))), use.Statement));
    }

    [Fact]
    public void TheArgumentTwinIsRefusedAtTheSamePoint()
    {
        var bumpArg = new Method("BumpArg", f.Int32, [new Parameter("t", f.Ticket, new ParameterModifier(false, false, OwnershipKind.Borrowed))], new MemberModifiers { IsStatic = true });
        var a = Local("a", task);

        var found = Flow(new KindUse(Run(Invoke(peekNow, 0)), new object(), typeof(object), []), Declare(a, Invoke(peek, 0)), Run(Invoke(bumpArg, 37, Ref(tk, 37))), Run(Await(Ref(a))));

        Assert.Equal([("MIST0229", 37), ("MIST0229", 37)], found.Select(only => (only.Number.Value, Assert.IsType<SourceRange>(only.Location).Offset)));
    }

    private sealed record KindUse(Statement Statement, object Anchor, Type Runs, IReadOnlyList<SourceRoot> Roots);

    private KindUse Use(string kind, Method reader)
    {
        var one = HandBuiltModel.Literal(f.Int32, 1L);
        switch(kind)
        {
            case "invocation":
                {
                    var call = Invoke(reader, 37);
                    return new KindUse(Run(call), call, typeof(InvocationExpression), []);
                }

            case "new":
                {
                    var made = Class("Made", default);
                    var constructor = new Constructor(".ctor", made, [], default) { DeclaringType = made, Body = Calls(reader) };
                    made.ConstructorsList.Add(constructor);
                    var creation = new NewExpression(HandBuiltModel.Node(37), made, [], constructor, [], []);
                    return new KindUse(Run(creation), creation, typeof(NewExpression), [Root(constructor)]);
                }

            case "field initializer":
                {
                    var gadget = Class("Gadget", default);
                    var initializer = Invoke(reader, 0);
                    var field = Hold(gadget, "N", f.Int32);
                    var constructor = new Constructor(".ctor", gadget, [], default) { DeclaringType = gadget, Body = HandBuiltModel.Block() };
                    gadget.ConstructorsList.Add(constructor);
                    var creation = new NewExpression(HandBuiltModel.Node(37), gadget, [], constructor, [], []);
                    return new KindUse(Run(creation), creation, typeof(NewExpression), [new SourceRoot(initializer, gadget, MistAssembly.Synthetic, field)]);
                }

            case "getter":
                {
                    var (property, root) = Property("P", reader, getter: true, isStatic: false);
                    var access = new MemberAccessExpression(HandBuiltModel.Node(37), Ref(b), "P", f.Int32, member: new PropertyResult(property, box, []));
                    return new KindUse(Run(access), access, typeof(MemberAccessExpression), [root]);
                }

            case "setter":
                {
                    var (property, root) = Property("P", reader, getter: false, isStatic: false);
                    var access = new MemberAccessExpression(HandBuiltModel.Node(37), Ref(b), "P", f.Int32, member: new PropertyResult(property, box, []));
                    return new KindUse(Run(Assign(access, one)), access, typeof(MemberAccessExpression), [root]);
                }

            case "static property":
                {
                    var (property, root) = Property("S", reader, getter: true, isStatic: true);
                    var reference = new PropertyReferenceExpression(HandBuiltModel.Node(37), property);
                    return new KindUse(Run(reference), reference, typeof(PropertyReferenceExpression), [root]);
                }

            case "extension property":
                {
                    var (property, root) = Property("E", reader, getter: true, isStatic: false);
                    var access = new ExtensionPropertyAccessExpression(HandBuiltModel.Node(37), Ref(b), property, "BoxExtensions", f.Int32);
                    return new KindUse(Run(access), access, typeof(ExtensionPropertyAccessExpression), [root]);
                }

            case "indexer":
            case "indexer setter":
                {
                    var getter = kind == "indexer";
                    var accessor = new PropertyAccessor { Body = Calls(reader) };
                    var indexer = new Indexer(f.Int32, [new Parameter("i", f.Int32)], default) { Getter = getter ? accessor : null, Setter = getter ? null : accessor };
                    var index = new IndexExpression(HandBuiltModel.Node(37), Ref(b), one, f.Int32) { Indexer = indexer };
                    var root = new SourceRoot(accessor.Body!, null, MistAssembly.Synthetic, new Property("this[]", f.Int32, default) { Getter = indexer.Getter, Setter = indexer.Setter });
                    return new KindUse(Run(getter ? index : Assign(index, one)), index, typeof(IndexExpression), [root]);
                }

            case "operator":
                {
                    var plus = new Operator(OperatorKind.Plus, box, [new Parameter("x", box), new Parameter("y", box)], new MemberModifiers { IsStatic = true }) { Body = Calls(reader) };
                    var binary = new BinaryExpression(HandBuiltModel.Node(37), Ref(b), BinaryOperatorKind.Add, Ref(b), box) { Operator = plus };
                    return new KindUse(Run(binary), binary, typeof(BinaryExpression), [Root(plus)]);
                }

            case "unary":
                {
                    var minus = new Operator(OperatorKind.Minus, box, [new Parameter("x", box)], new MemberModifiers { IsStatic = true }) { Body = Calls(reader) };
                    var unary = new UnaryExpression(HandBuiltModel.Node(37), UnaryOperatorKind.Negate, Ref(b), box) { Operator = minus };
                    return new KindUse(Run(unary), unary, typeof(UnaryExpression), [Root(minus)]);
                }

            case "compound operator":
                {
                    var plus = new Operator(OperatorKind.Plus, box, [new Parameter("x", box), new Parameter("y", box)], new MemberModifiers { IsStatic = true }) { Body = Calls(reader) };
                    var compound = new CompoundAssignmentExpression(HandBuiltModel.Node(37), Ref(b), BinaryOperatorKind.Add, Ref(b), box, plus, IncrementForm.None);
                    return new KindUse(Run(compound), compound, typeof(CompoundAssignmentExpression), [Root(plus)]);
                }

            case "compound target":
                {
                    var (property, root) = Property("P", reader, getter: false, isStatic: false);
                    var access = new MemberAccessExpression(HandBuiltModel.Node(37), Ref(b), "P", f.Int32, member: new PropertyResult(property, box, []));
                    var compound = new CompoundAssignmentExpression(HandBuiltModel.Node(), access, BinaryOperatorKind.Add, one, f.Int32, null, IncrementForm.None);
                    return new KindUse(Run(compound), access, typeof(CompoundAssignmentExpression), [root]);
                }

            case "cast":
                {
                    var cast = new CastOperator(f.Int32, new Parameter("value", box), isImplicit: false, new MemberModifiers { IsStatic = true }) { Body = Calls(reader) };
                    var converted = new CastExpression(HandBuiltModel.Node(37), Ref(b), f.Int32, [new ConversionFunction(cast, box, f.Int32)], f.Int32);
                    return new KindUse(Run(converted), converted, typeof(CastExpression), [Root(cast)]);
                }

            case "conversion":
                {
                    var widen = new CastOperator(f.Int32, new Parameter("value", box), isImplicit: true, new MemberModifiers { IsStatic = true }) { Body = Calls(reader) };
                    var converted = new ImplicitConversionExpression(HandBuiltModel.Node(37), Ref(b), f.Int32, [new ConversionFunction(widen, box, f.Int32)]);
                    return new KindUse(Run(converted), converted, typeof(ImplicitConversionExpression), [Root(widen)]);
                }

            case "object initializer":
                {
                    var (property, root) = Property("P", reader, getter: false, isStatic: false);
                    var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(37), "P", one, f.Int32, member: new PropertyResult(property, box, []));
                    var constructor = new Constructor(".ctor", box, [], default) { DeclaringType = box };
                    return new KindUse(Run(new NewExpression(HandBuiltModel.Node(), box, [], constructor, [entry], [])), entry, typeof(ObjectInitializerAssignment), [root]);
                }

            case "foreach":
                {
                    var next = new Method("MoveNext", f.Int32, [], DeclarationFragments.Public) { DeclaringType = box, Body = Calls(reader) };
                    var loop = new ForEachStatement(Local("v", f.Int32), Ref(b, 37), HandBuiltModel.Block()) { MoveNext = next };
                    return new KindUse(loop, loop, typeof(ForEachStatement), [new SourceRoot(next.Body!, box, MistAssembly.Synthetic, next)]);
                }

            case "property pattern":
                {
                    var (property, root) = Property("P", reader, getter: true, isStatic: false);
                    var subpattern = new PropertySubpattern(HandBuiltModel.Node(37), "P", new CatchAllPattern(HandBuiltModel.Node(), f.Int32, binding: null), f.Int32, new PropertyResult(property, box, []));
                    var scrutinee = Ref(b);
                    var test = new IsPatternExpression(HandBuiltModel.Node(), scrutinee, new PropertyPattern(HandBuiltModel.Node(), box, [subpattern]), f.Int32);
                    return new KindUse(Run(test), scrutinee, typeof(PropertySubpattern), [root]);
                }

            case "list pattern":
                {
                    var (count, root) = Property("Count", reader, getter: true, isStatic: false);
                    var indexer = new Indexer(f.Int32, [new Parameter("i", f.Int32)], default) { Getter = new PropertyAccessor { Body = HandBuiltModel.Block() } };
                    var list = new ListPattern(HandBuiltModel.Node(37), [], box) { Reads = new CountedIndexer(indexer, f.Int32, count) };
                    var scrutinee = Ref(b);
                    var test = new IsPatternExpression(HandBuiltModel.Node(), scrutinee, list, f.Int32);
                    return new KindUse(Run(test), scrutinee, typeof(ListPattern), [root]);
                }

            case "inserted drop":
                {
                    var dropping = Dropping("Held", reader);
                    var declaration = Declare(Local("w", dropping), new NewExpression(HandBuiltModel.Node(37), dropping, [], null, [], []));
                    return new KindUse(HandBuiltModel.Block(declaration), declaration, typeof(LocalDeclarationStatement), [Root(dropping.MethodsList[0])]);
                }

            default:
                {
                    var dropping = Dropping("Released", reader);
                    var scope = new WithBlockStatement(new NewExpression(HandBuiltModel.Node(37), dropping, [], null, [], []), HandBuiltModel.Block());
                    return new KindUse(scope, scope, typeof(WithBlockStatement), [Root(dropping.MethodsList[0])]);
                }
        }
    }

    private ClassType Dropping(string name, Method reader)
    {
        var type = Class(name, new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        type.MethodsList.Add(new Method("Drop", f.Void, [], DeclarationFragments.Public) { DeclaringType = type, Body = Calls(reader) });
        return type;
    }

    private (Property Property, SourceRoot Root) Property(string name, Method reader, bool getter, bool isStatic)
    {
        var accessor = new PropertyAccessor { Body = Calls(reader) };
        var property = new Property(name, f.Int32, new MemberModifiers { IsStatic = isStatic }) { Getter = getter ? accessor : null, Setter = getter ? null : accessor };
        return (property, new SourceRoot(accessor.Body!, null, MistAssembly.Synthetic, property));
    }

    private static SourceRoot Root(Method member)
    {
        return new SourceRoot(member.Body!, member.DeclaringType, MistAssembly.Synthetic, member);
    }

    private static Block Calls(Method reader)
    {
        return HandBuiltModel.Block(Run(Invoke(reader, 0)));
    }

    private ContextReads Reads(KindUse use)
    {
        var body = HandBuiltModel.Block(new WithBlockStatement(New(f.Ticket), HandBuiltModel.Block(Declare(b, New(box)), use.Statement), tk));
        return ContextReads.Of(new AnalysisScope([], [new SourceRoot(body, null, MistAssembly.Synthetic, null), .. use.Roots], [], []), f.Model.Interner, new([]));
    }

    private IReadOnlyList<Diagnostic> Flow(KindUse use, params Statement[] statements)
    {
        var body = HandBuiltModel.Block(new WithBlockStatement(New(f.Ticket), HandBuiltModel.Block([Declare(b, New(box)), .. statements]), tk));
        var reads = ContextReads.Of(new AnalysisScope([], [new SourceRoot(body, null, MistAssembly.Synthetic, null), .. use.Roots], [], []), f.Model.Interner, new([]));
        using var graphs = FlowGraphs.Enter(new FlowGraphs { Reads = reads });
        return f.Model.Analyze(new OwnershipAnalyzer(), body, member: null);
    }

    private Method Reader(string name, IMistType returns, bool writes, bool isAsync)
    {
        var bound = new LocalVariable("t", f.Ticket) { IsContextBound = true };
        var body = writes ? HandBuiltModel.Block(Run(Assign(Access(Ref(bound), f.Id), HandBuiltModel.Literal(f.Int32, 2L)))) : HandBuiltModel.Block(Run(Access(Ref(bound), f.Id)));
        var reader = new Method(name, returns, [], new MemberModifiers { IsStatic = true, IsAsync = isAsync, Accessibility = Accessibility.Public }) { Body = body };
        reader.ContextBindingsList.Add(new ContextBinding(f.Ticket, "t"));
        return reader;
    }

    private InvocationExpression Await(Expression awaited)
    {
        return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), awaited, "Drop", f.Int32), [], f.Int32, drop, []);
    }

    private static InvocationExpression Invoke(Method method, int offset, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(offset), new MethodReferenceExpression(HandBuiltModel.Node(offset), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)])
        {
            InAsyncContext = true,
        };
    }
}