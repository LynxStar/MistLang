using System.Reflection;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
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
/// ownership-v3 Requirements 2.1 and 2.2 at every form that stores a value: each row hands a fresh owned value to an abstract
/// type, and its twin hands it to the owned type itself. <see cref="EveryKindThatHoldsAValueHasAStoreForm"/> keeps the rows in
/// step with the model, so a kind added later is a failing test, not an unjudged store.
/// </summary>
[Trait("Tier", "2")]
public sealed class StoreFormHandOutTests
{
    private static readonly Dictionary<string, Type> Forms = new()
    {
        ["field initializer"] = typeof(Field),
        ["property initializer"] = typeof(Property),
        ["default-block entry"] = typeof(DefaultValueEntry),
        ["nested default-block entry"] = typeof(DefaultBindingEntry),
        ["default-block binding of a type"] = typeof(DefaultBindingEntry),
        ["constructor store"] = typeof(AssignmentExpression),
        ["property setter"] = typeof(AssignmentExpression),
        ["indexer setter"] = typeof(AssignmentExpression),
        ["null-coalescing assignment"] = typeof(AssignmentExpression),
        ["compound assignment"] = typeof(CompoundAssignmentExpression),
        ["replace"] = typeof(ReplaceExpression),
        ["object-initializer entry"] = typeof(ObjectInitializerAssignment),
        ["collection-initializer element"] = typeof(ObjectInitializerAssignment),
        ["local declaration"] = typeof(LocalDeclarationStatement),
        ["return"] = typeof(ReturnStatement),
        ["lambda result"] = typeof(LambdaExpression),
        ["switch arm"] = typeof(SwitchArm),
        ["coalesce"] = typeof(CoalesceExpression),
        ["deconstruction target"] = typeof(TupleDeconstructionStatement),
        ["with binding"] = typeof(WithBlockStatement),
        ["array literal element"] = typeof(ArrayLiteralExpression),
        ["tuple literal element"] = typeof(TupleLiteralExpression),
        ["call argument"] = typeof(InvocationExpression),
        ["constructor argument"] = typeof(NewExpression),
        ["indexer argument"] = typeof(IndexExpression),
        ["generic default-block binding"] = typeof(DefaultBindingEntry),
        ["cast"] = typeof(CastExpression),
        ["as"] = typeof(AsExpression),
        ["moving type pattern"] = typeof(IsPatternExpression),
        ["switch arm pattern"] = typeof(SwitchExpression),
        ["foreach element"] = typeof(ForEachStatement),
        ["binary operator operand"] = typeof(BinaryExpression),
        ["unary operator operand"] = typeof(UnaryExpression),
        ["result payload"] = typeof(ResultConstructionExpression),
    };

    private static readonly Dictionary<Type, string> CarryNoStore = new()
    {
        [typeof(EnumMember)] = "a constant of the enum's base type",
        [typeof(ImplicitConversionExpression)] = "without an operator it is judged at the store it feeds, and with one it pairs its operand as every operator call does",
        [typeof(AsyncExpression)] = "a lift keeps its operand's type, and its task is judged where it is stored",
        [typeof(ResultIdentityExpression)] = "reads a Result as its own type",
        [typeof(ResultPropagationExpression)] = "reads a Result's success case as its own type",
        [typeof(SpreadExpression)] = "its elements meet the pack they spread into, judged with the call's arguments",
        [typeof(SwapExpression)] = "exchanges two locations of one type, so nothing converts and neither operand moves",
        [typeof(CloneExpression)] = "copies its source into the source's own type",
    };

    private readonly OwnedSlotFragments f = new();
    private readonly AbstractType shape = new("IShape", "Probe", new Scope(null), null, null);

    public StoreFormHandOutTests()
    {
        f.Engine.BaseAbstractTypes.Add(shape);
    }

    public static TheoryData<string> Sites => [.. Forms.Keys];

    [Theory]
    [MemberData(nameof(Sites))]
    public void AnOwnedValueStoredIntoAnAbstractTypeIsRefusedAndIntoItsOwnTypeIsAdmitted(string site)
    {
        Assert.Equal(["MIST0486"], Store(site, shape));
        Assert.Empty(Store(site, f.Engine));
    }

    [Theory]
    [MemberData(nameof(Valued))]
    public void AnOwnedValueStoredIntoATypeParameterItDoesNotConvertToIsAlsoAHandOut(string site)
    {
        var host = Class("Host", default);
        var t = DeclarationFragments.Parameter(host, host.Scope, "T");

        Assert.Equal(["MIST0486"], Store(site, t));
    }

    public static TheoryData<string> Valued =>
    [
        "field initializer", "default-block entry", "nested default-block entry", "generic default-block binding", "constructor store", "property setter",
        "indexer setter", "null-coalescing assignment", "replace", "object-initializer entry", "collection-initializer element", "local declaration", "return",
        "lambda result", "switch arm", "coalesce", "array literal element", "call argument", "constructor argument", "indexer argument",
    ];

    [Fact]
    public void EveryKindThatHoldsAValueHasAStoreForm()
    {
        string[] stored = ["Value", "Initializer", "Result", "Elements", "Arguments", "Index", "Operand", "Left", "Right", "Scrutinee", "Collection", "Source", "Slot", "Payload"];
        var holders = typeof(Expression).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } && type.Namespace?.StartsWith("Mist.ProgramModel.Model", StringComparison.Ordinal) == true
                && type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Any(property => stored.Contains(property.Name)
                    && (property.PropertyType == typeof(Expression) || property.PropertyType == typeof(IReadOnlyList<Expression>))))
            .ToHashSet();

        var unjudged = holders.Except(Forms.Values).Except(CarryNoStore.Keys).Select(type => type.Name).Order();

        Assert.Empty(unjudged);
    }

    private string[] Store(string site, IMistType to)
    {
        var holder = Class("Frame", default);
        holder.ConstructorsList.Add(new Constructor("Frame", holder, [], DeclarationFragments.Public) { DeclaringType = holder, Body = HandBuiltModel.Block() });
        var made = new NewExpression(HandBuiltModel.Node(37), f.Engine, [], null, [], []);
        var slot = Hold(holder, "W", to);
        var frame = Local("frame", holder);
        var types = new List<MistType> { holder, f.Engine };
        Statement? body = null;

        switch(site)
        {
            case "field initializer":
                slot.Initializer = made;
                break;
            case "property initializer":
                holder.PropertiesList.Add(new Property("P", to, DeclarationFragments.Public) { Initializer = made, DeclaringType = holder });
                break;
            case "default-block entry":
                holder.DefaultBlock = new DefaultBlock([new DefaultValueEntry("W", made)], DeclarationFragments.At<DefaultBlockDeclarationNode>());
                break;
            case "nested default-block entry":
                var inner = Class("Inner", default);
                _ = Hold(inner, "P", to);
                _ = Hold(holder, "I", inner);
                types.Add(inner);
                holder.DefaultBlock = new DefaultBlock(
                    [new DefaultBindingEntry("I", inner, [new DefaultValueEntry("P", made)], DeclarationFragments.At<DefaultTypeBindingDefaultFieldInitializerNode>())],
                    DeclarationFragments.At<DefaultBlockDeclarationNode>());
                break;
            case "generic default-block binding":
                var box = Class("Box", default);
                _ = DeclarationFragments.Parameter(box, box.Scope, "U");
                _ = Hold(box, "P", to);
                var closed = f.Model.Interner.GetOrCreateConstructedType(box, [f.Int32]);
                _ = Hold(holder, "B", closed);
                types.Add(box);
                holder.DefaultBlock = new DefaultBlock(
                    [new DefaultBindingEntry("B", closed, [new DefaultValueEntry("P", made)], DeclarationFragments.At<DefaultTypeBindingDefaultFieldInitializerNode>())],
                    DeclarationFragments.At<DefaultBlockDeclarationNode>());
                break;
            case "cast":
                body = Run(new CastExpression(HandBuiltModel.Node(), made, to, [], to));
                break;
            case "as":
                body = Run(new AsExpression(HandBuiltModel.Node(), made, to, AsConversionKind.Widening, null, to));
                break;
            case "moving type pattern":
                var tested = Local("e", f.Engine, OwnershipKind.Owned);
                body = HandBuiltModel.Block(Declare(tested, made), Run(new IsPatternExpression(HandBuiltModel.Node(), Ref(tested, 38),
                    new TypeTestPattern(HandBuiltModel.Node(39), to, new LocalVariable("s", to) { Ownership = OwnershipKind.Owned }) { MovesScrutinee = true }, f.Model.Type("Boolean"))));
                break;
            case "switch arm pattern":
                var scrutinee = Local("e", f.Engine, OwnershipKind.Owned);
                body = HandBuiltModel.Block(Declare(scrutinee, made), Run(new SwitchExpression(HandBuiltModel.Node(), Ref(scrutinee, 38),
                    [new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(39), to, new LocalVariable("s", to) { Ownership = OwnershipKind.Owned }) { MovesScrutinee = true },
                        null, HandBuiltModel.Literal(f.Int32, 1L))], f.Int32)));
                break;
            case "foreach element":
                var array = f.Model.Interner.GetOrCreateConstructedType(f.Model.Type(WellKnownTypes.Array.Name), [f.Engine, UnknownType.Instance]);
                body = new ForEachStatement(new LocalVariable("s", to), Ref(Local("es", array), 37), HandBuiltModel.Block());
                break;
            case "binary operator operand":
                var plus = new Operator(OperatorKind.Plus, f.Int32, [Parameter("left", to, OwnershipKind.Owned), Parameter("right", f.Int32, OwnershipKind.Unrestricted)],
                    DeclarationFragments.Public with { IsStatic = true })
                { DeclaringType = holder };
                body = Run(new BinaryExpression(HandBuiltModel.Node(), made, BinaryOperatorKind.Add, HandBuiltModel.Literal(f.Int32, 1L), f.Int32) { Operator = plus });
                break;
            case "unary operator operand":
                var minus = new Operator(OperatorKind.Minus, f.Int32, [Parameter("operand", to, OwnershipKind.Owned)], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = holder };
                body = Run(new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, made, f.Int32) { Operator = minus });
                break;
            case "result payload":
                var result = f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Result<,>"), [to, f.Int32]);
                body = Declare(new LocalVariable("r", result), new ResultConstructionExpression(HandBuiltModel.Node(), made, result, ResultCase.Success));
                break;
            case "default-block binding of a type":
                holder.DefaultBlock = new DefaultBlock(
                    [new DefaultBindingEntry("W", f.Engine, [], DeclarationFragments.At<DefaultTypeBindingDefaultFieldInitializerNode>(37))],
                    DeclarationFragments.At<DefaultBlockDeclarationNode>());
                break;
            case "constructor store":
                body = Run(Assign(Access(This(holder), slot), made));
                break;
            case "property setter":
                var property = new Property("P", to, DeclarationFragments.Public) { DeclaringType = holder, Setter = new PropertyAccessor() };
                holder.PropertiesList.Add(property);
                body = Run(Assign(new MemberAccessExpression(HandBuiltModel.Node(), Ref(frame), "P", to, member: new PropertyResult(property, holder, [])), made));
                break;
            case "indexer setter":
                var indexer = new Indexer(to, [new Parameter("i", f.Int32)], DeclarationFragments.Public) { DeclaringType = holder, Setter = new PropertyAccessor() };
                holder.IndexersList.Add(indexer);
                body = Run(Assign(new IndexExpression(HandBuiltModel.Node(), Ref(frame), HandBuiltModel.Literal(f.Int32, 0L), to) { Indexer = indexer }, made));
                break;
            case "null-coalescing assignment":
                body = Run(new AssignmentExpression(HandBuiltModel.Node(), Access(Ref(frame), slot), made, to, isCoalescing: true));
                break;
            case "compound assignment":
                body = Run(new CompoundAssignmentExpression(HandBuiltModel.Node(), Access(Ref(frame), slot), BinaryOperatorKind.Add, HandBuiltModel.Literal(f.Int32, 1L), f.Engine, null, IncrementForm.None)
                {
                    ResultType = f.Engine,
                });
                break;
            case "replace":
                body = Run(new ReplaceExpression(HandBuiltModel.Node(), Access(Ref(frame), slot), made, to));
                break;
            case "object-initializer entry":
                body = Run(new NewExpression(HandBuiltModel.Node(), holder, [], holder.ConstructorsList[0],
                    [new ObjectInitializerAssignment(HandBuiltModel.Node(), "W", made, to, member: new FieldResult(slot, holder, []))], []));
                break;
            case "collection-initializer element":
                var add = new Method("Add", f.Void, [Parameter("item", to, OwnershipKind.Owned)], DeclarationFragments.Public) { DeclaringType = holder };
                holder.MethodsList.Add(add);
                body = Run(new NewExpression(HandBuiltModel.Node(), holder, [], holder.ConstructorsList[0],
                    [new ObjectInitializerAssignment(HandBuiltModel.Node(), null, made, null, add) { AddParameterTypes = [to] }], []));
                break;
            case "local declaration":
                body = Declare(Local("x", to, OwnershipKind.Owned), made);
                break;
            case "return":
                body = new ReturnStatement(made, to);
                break;
            case "lambda result":
                body = Run(new LambdaExpression(HandBuiltModel.Node(), [], made, null, isStatic: false, f.Model.Interner.GetOrCreateFunctionType([], to)));
                break;
            case "switch arm":
                body = Run(new SwitchExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(f.Int32, 0L),
                    [new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), null, made)], to));
                break;
            case "coalesce":
                body = Run(new CoalesceExpression(HandBuiltModel.Node(), Ref(Local("o", f.Model.Interner.GetOrCreateUnionType([to, f.Void]))), made, to));
                break;
            case "deconstruction target":
                var pair = Local("pair", Tuple(f.Engine, f.Int32), OwnershipKind.Owned);
                body = HandBuiltModel.Block(
                    Declare(pair, Literal(Tuple(f.Engine, f.Int32), made, HandBuiltModel.Literal(f.Int32, 1L))),
                    new TupleDeconstructionStatement([new LocalVariable("a", to) { Ownership = OwnershipKind.Owned }, new LocalVariable("n", f.Int32)], Ref(pair)));
                break;
            case "with binding":
                body = new WithBlockStatement(made, HandBuiltModel.Block(), keyType: to);
                break;
            case "array literal element":
                body = Run(new ArrayLiteralExpression(HandBuiltModel.Node(), to, [made], UnknownType.Instance));
                break;
            case "tuple literal element":
                body = Declare(Local("t", Tuple(to, f.Int32), OwnershipKind.Owned), Literal(Tuple(f.Engine, f.Int32), made, HandBuiltModel.Literal(f.Int32, 1L)));
                break;
            case "call argument":
                var look = Static("Look", f.Void, Parameter("r", to, OwnershipKind.Owned));
                body = Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), look), [made], f.Void, look, [to]));
                break;
            case "constructor argument":
                var taking = new Constructor("Frame", holder, [Parameter("r", to, OwnershipKind.Owned)], DeclarationFragments.Public) { DeclaringType = holder, Body = HandBuiltModel.Block() };
                holder.ConstructorsList.Add(taking);
                body = Run(new NewExpression(HandBuiltModel.Node(), holder, [made], taking, [], [to]));
                break;
            default:
                var keyed = new Indexer(f.Int32, [Parameter("key", to, OwnershipKind.Owned)], DeclarationFragments.Public) { DeclaringType = holder, Getter = new PropertyAccessor() };
                holder.IndexersList.Add(keyed);
                body = Run(new IndexExpression(HandBuiltModel.Node(), Ref(frame), made, f.Int32) { Indexer = keyed, ParameterType = to });
                break;
        }

        var root = body is Block block ? block : body is null ? null : HandBuiltModel.Block(body);
        return [.. f.Model.Analyze(new HandOutAnalyzer(), root, types, owner: holder).Select(diagnostic => diagnostic.Number.Value)];
    }
}