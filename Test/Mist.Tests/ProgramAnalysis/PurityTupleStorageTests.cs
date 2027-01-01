// Purity Requirements 6 and 7, "Where an input comes from": a tuple passed by value is the scope's own copy, so its
// elements are the scope's to read and write, while an object an element holds is still whoever's it was.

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

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PurityTupleStorageTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };
    private static readonly MemberModifiers Pure = Public with { IsPure = true, IsReadonly = true };

    private readonly HandBuiltModel model = new();
    private readonly ClassType integer;
    private readonly ClassType boolean;
    private readonly ClassType bag = HandBuiltModel.Class("Bag");
    private readonly ClassType host = HandBuiltModel.Class("Host");
    private readonly StructType point = HandBuiltModel.Struct("Point");
    private readonly Field count;
    private readonly Field x;

    public PurityTupleStorageTests()
    {
        integer = model.Type("Int32");
        integer.Modifiers = new MemberModifiers { IsReadonly = true, IsIntrinsic = true };
        boolean = model.Type("Boolean");
        count = Declare(bag, "Count", integer);
        x = Declare(point, "X", integer);
    }

    [Theory]
    [InlineData("a parameter", "Own", "External")]
    [InlineData("a ref parameter", "External", "External")]
    [InlineData("a frozen parameter", "Frozen", "Frozen")]
    [InlineData("a call result", "Own", "External")]
    [InlineData("a call returning by reference", "External", "External")]
    [InlineData("a property", "Own", "External")]
    [InlineData("a static field", "External", "External")]
    [InlineData("a field of this", "External", "External")]
    [InlineData("a field of an input", "External", "External")]
    [InlineData("a pattern binding", "Own", "External")]
    [InlineData("a ref local over a parameter", "Own", "External")]
    [InlineData("a tuple in a tuple parameter", "Own", "External")]
    public void TheElementsOfATupleHeldByValueAreOwned_WhileTheTupleItselfAnswersForWhatItHolds(string held, string storage, string value)
    {
        var bags = model.Interner.GetOrCreateTupleType([bag, integer]);
        var (tuple, body) = Held(held, bags);
        var origins = new Origins(new FlowGraphs(), body, null, ScopeKind.Pure);

        Assert.Equal(Enum.Parse<Origin>(storage), origins.OfStorage(tuple));
        Assert.Equal(Enum.Parse<Origin>(value), origins.Of(tuple));
    }

    [Theory]
    [InlineData("Local", "Own")]
    [InlineData("Pure", "External")]
    public void ATupleFieldOfThisIsPartOfTheInstance(string scope, string expected)
    {
        var field = Declare(host, "Held", model.Interner.GetOrCreateTupleType([integer, integer]));
        var read = new FieldReferenceExpression(HandBuiltModel.Node(), field);

        Assert.Equal(Enum.Parse<Origin>(expected), new Origins(new FlowGraphs(), HandBuiltModel.Block(new ExpressionStatement(read)), null, Enum.Parse<ScopeKind>(scope)).OfStorage(read));
    }

    [Theory]
    [InlineData(false, "Frozen")]
    [InlineData(true, "External")]
    public void APureLambdaReadsACapturedTuplesElementsOnlyWhenNothingWritesThem(bool written, string expected)
    {
        var numbers = model.Interner.GetOrCreateTupleType([integer, integer]);
        var held = new LocalVariable("t", numbers);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], Element(Read(held), 0), null, false, model.Type("Action"));
        List<Statement> statements = [new ExpressionStatement(lambda)];
        if(written)
        {
            statements.Add(new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), Element(Read(held), 0), HandBuiltModel.Literal(integer, 4L), integer)));
        }

        var enclosing = new Origins(new FlowGraphs(), HandBuiltModel.Block([.. statements]), null, ScopeKind.Pure);
        var closure = new Origins(new FlowGraphs(), lambda, lambda, ScopeKind.Pure, enclosing, capturesAreInputs: true);

        Assert.Equal(Enum.Parse<Origin>(expected), closure.OfStorage(Read(held)));
    }

    [Theory]
    [InlineData("reads an element", null)]
    [InlineData("writes an element", null)]
    [InlineData("writes a field of a struct element", null)]
    [InlineData("matches an element by name", null)]
    [InlineData("matches a struct element by position", null)]
    [InlineData("reads through an object element", "Cannot read field 'Count'")]
    [InlineData("matches through an object element", "Cannot read field 'Count'")]
    [InlineData("matches a struct boxed in a union element", "Cannot read field 'X'")]
    public void APureMethodOwnsTheElementsOfATupleParameterAndNotTheObjectsTheyHold(string body, string? refused)
    {
        var pair = model.Interner.GetOrCreateTupleType([point, bag, new UnionType([point, model.Type("String")])]);
        var t = new LocalVariable("t", pair) { Parameter = new Parameter("t", pair) };
        var one = HandBuiltModel.Literal(integer, 1L);
        var ofPoint = Named(point, x, new CatchAllPattern(HandBuiltModel.Node(), integer, null));
        var ofBag = Named(bag, count, new CatchAllPattern(HandBuiltModel.Node(), integer, null));
        Expression judged = body switch
        {
            "reads an element" => Element(Read(t), 0),
            "writes an element" => Assign(Element(Read(t), 0), new DefaultExpression(HandBuiltModel.Node(), point)),
            "writes a field of a struct element" => Assign(Access(Element(Read(t), 0), x), one),
            "matches an element by name" => Matches(t, Named(pair, pair.PositionalFields[0], ofPoint)),
            "matches a struct element by position" => Matches(t, Positions(pair, ofPoint, Any(bag), Any(pair.ElementTypes[2]))),
            "reads through an object element" => Access(Element(Read(t), 1), count),
            "matches through an object element" => Matches(t, Named(pair, pair.PositionalFields[1], ofBag)),
            "matches a struct boxed in a union element" => Matches(t, Positions(pair, Any(point), Any(bag), ofPoint)),
            _ => throw new ArgumentOutOfRangeException(nameof(body)),
        };

        var findings = Judge(judged, Pure with { IsStatic = true }, t);

        if(refused is null)
        {
            Assert.True(findings.Count == 0, string.Join("; ", findings.Select(finding => finding.Message)));
            return;
        }

        Assert.Contains(refused, Assert.Single(findings).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AReadonlyMethodWritesTheElementsOfItsOwnTuple()
    {
        var numbers = model.Interner.GetOrCreateTupleType([integer, integer]);
        var t = new LocalVariable("t", numbers) { Parameter = new Parameter("t", numbers) };

        Assert.Empty(Judge(Assign(Element(Read(t), 0), HandBuiltModel.Literal(integer, 1L)), Public with { IsReadonly = true, IsStatic = true }, t, new ReadonlyAnalyzer()));
    }

    private IReadOnlyList<Diagnostic> Judge(Expression body, MemberModifiers modifiers, LocalVariable parameter, IProgramAnalyzer? rule = null)
    {
        var method = new Method("M", model.Type("Void"), [parameter.Parameter!], modifiers)
        {
            DeclaringType = host,
            Body = HandBuiltModel.Block(new ExpressionStatement(body)),
        };
        host.MethodsList.Add(method);
        return model.Analyze(rule ?? new PurityAnalyzer(), method.Body, [bag, point, host], host, method);
    }

    private (Expression Tuple, Block Body) Held(string held, ITupleType tuple)
    {
        var type = (IMistType)tuple;
        var given = new LocalVariable("t", type)
        {
            Parameter = new Parameter("t", type),
            IsRef = held is "a ref parameter",
            Ownership = held is "a frozen parameter" ? OwnershipKind.Frozen : OwnershipKind.Unrestricted,
        };
        var h = new LocalVariable("h", host) { Parameter = new Parameter("h", host) };
        var method = new Method("Get", type, [], Public with { IsStatic = true, IsRef = held is "a call returning by reference" }) { DeclaringType = host };
        var property = new Property("Get", type, Public) { DeclaringType = host, Getter = new PropertyAccessor() };
        var bound = new LocalVariable("v", type);
        var nested = model.Interner.GetOrCreateTupleType([type, integer]);
        var outer = new LocalVariable("o", nested) { Parameter = new Parameter("o", nested) };
        var statement = new List<Statement>();

        if(held is "a pattern binding")
        {
            statement.Add(new ExpressionStatement(new IsPatternExpression(HandBuiltModel.Node(), Read(given), new TypeTestPattern(HandBuiltModel.Node(), type, bound), boolean)));
        }

        var alias = new LocalVariable("r", type) { IsRef = true };
        if(held is "a ref local over a parameter")
        {
            statement.Add(new LocalDeclarationStatement(alias, Read(given)));
        }

        Expression expression = held switch
        {
            "a call result" or "a call returning by reference" => new InvocationExpression(
                HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [], type, method, []),
            "a property" => new MemberAccessExpression(HandBuiltModel.Node(), Read(h), "Get", type, member: new PropertyResult(property, host, [])),
            "a static field" => Access(new TypeReferenceExpression(HandBuiltModel.Node(), host), Declare(host, "Held", type, Public with { IsStatic = true })),
            "a field of this" => new FieldReferenceExpression(HandBuiltModel.Node(), Declare(host, "Held", type)),
            "a field of an input" => Access(Read(h), Declare(host, "Held", type)),
            "a pattern binding" => Read(bound),
            "a ref local over a parameter" => Read(alias),
            "a tuple in a tuple parameter" => Access(Read(outer), nested.PositionalFields[0]),
            _ => Read(given),
        };
        statement.Add(new ExpressionStatement(expression));
        return (expression, HandBuiltModel.Block([.. statement]));
    }

    private static Field Declare(ConcreteType owner, string name, IMistType type, MemberModifiers? modifiers = null)
    {
        var field = new Field(name, type, OwnershipKind.Unrestricted, modifiers ?? Public) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        return field;
    }

    private IsPatternExpression Matches(LocalVariable tuple, Pattern pattern)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), Read(tuple), pattern, boolean);
    }

    private static CatchAllPattern Any(IMistType type)
    {
        return new CatchAllPattern(HandBuiltModel.Node(), type, null);
    }

    private static TuplePattern Positions(IMistType tuple, params Pattern[] elements)
    {
        return new TuplePattern(HandBuiltModel.Node(), elements, tuple, testedType: null, binding: null);
    }

    private static PropertyPattern Named(MistType holder, Field field, Pattern pattern)
    {
        return new PropertyPattern(HandBuiltModel.Node(), holder, [new PropertySubpattern(HandBuiltModel.Node(), field.Name, pattern, field.Type, new FieldResult(field, holder, []))]);
    }

    private static AssignmentExpression Assign(Expression target, Expression value)
    {
        return new AssignmentExpression(HandBuiltModel.Node(), target, value, target.Type);
    }

    private static MemberAccessExpression Element(Expression tuple, int index)
    {
        return Access(tuple, ((TupleType)tuple.Type).PositionalFields[index]);
    }

    private static MemberAccessExpression Access(Expression receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, receiver.Type, []));
    }

    private static LocalReferenceExpression Read(LocalVariable local)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }
}