using Mist.Common.Diagnostics;
using Mist.Generated;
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
/// ownership-v3 Requirement 2 at the sites a body walk reaches only through a pattern or a declaration: a binding
/// nested in a pattern meets the subvalue it binds, and an initializer, an expression body or a chained constructor's
/// argument meets its member's type.
/// </summary>
[Trait("Tier", "2")]
public sealed class HandOutSiteTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly AbstractType shape = new("IShape", "Probe", new Scope(null), null, null);

    public HandOutSiteTests()
    {
        f.Engine.BaseAbstractTypes.Add(shape);
    }

    [Theory]
    [InlineData("as")]
    [InlineData("switch arm")]
    [InlineData("property pattern")]
    [InlineData("type pattern nested in a tuple pattern")]
    [InlineData("type pattern nested in a property pattern")]
    public void ANarrowingToAnOwnedValueNeedsAnOwnedOperandAtEverySite(string site)
    {
        var o = Bound(Declared("o", shape));
        var x = new LocalVariable("x", f.Engine);
        var holder = Class("Frame", default);
        var held = Hold(holder, "S", shape);
        Expression test = site switch
        {
            "as" => new AsExpression(HandBuiltModel.Node(), Ref(o, 37), f.Engine, AsConversionKind.Narrowing, null, f.Model.Interner.GetOrCreateUnionType([f.Engine, f.Void])),
            "switch arm" => new SwitchExpression(HandBuiltModel.Node(), Ref(o), [new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(37), f.Engine, x), null, One())], f.Int32),
            "property pattern" => Is(Ref(o), new PropertyPattern(HandBuiltModel.Node(37), f.Engine, [], x)),
            "type pattern nested in a tuple pattern" => Is(
                Literal(Tuple(shape, f.Int32), Ref(o), One()),
                new TuplePattern(HandBuiltModel.Node(), [new TypeTestPattern(HandBuiltModel.Node(37), f.Engine, x), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null)], Tuple(f.Engine, f.Int32), null, null)),
            _ => Is(New(holder), new PropertyPattern(HandBuiltModel.Node(), holder, [Member(held, new TypeTestPattern(HandBuiltModel.Node(37), f.Engine, x))])),
        };

        var diagnostic = Assert.Single(f.Model.Analyze(new HandOutAnalyzer(), HandBuiltModel.Block(Run(test))));

        Assert.Equal("MIST0566", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Theory]
    [InlineData("tuple element")]
    [InlineData("member of an owned value")]
    public void ABindingNestedInAPatternIsAHandOutOfTheSubvalueItBinds(string site)
    {
        var s = new LocalVariable("s", shape);
        var edge = f.Margin.FieldsList.Single(field => field.Name == "Edge");
        var pair = Local("pair", Tuple(f.Engine, f.Int32), OwnershipKind.Owned);
        var margin = Local("m", f.Margin, OwnershipKind.Owned);
        Expression test = site == "tuple element"
            ? Is(Ref(pair), new TuplePattern(HandBuiltModel.Node(), [new TypeTestPattern(HandBuiltModel.Node(37), shape, s), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null)], Tuple(shape, f.Int32), null, null))
            : Is(Ref(margin), new PropertyPattern(HandBuiltModel.Node(), f.Margin, [Member(edge, new TypeTestPattern(HandBuiltModel.Node(37), shape, s))]));

        var diagnostic = Assert.Single(f.Model.Analyze(new HandOutAnalyzer(), HandBuiltModel.Block(Run(test))));

        Assert.Equal("MIST0486", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Theory]
    [InlineData("tuple pattern")]
    [InlineData("property pattern")]
    [InlineData("deconstruction")]
    [InlineData("spread filling an owned slot")]
    public void ARefusedBindingOfAPartLeavesTheWholeUsable(string site)
    {
        var s = new LocalVariable("s", shape);
        var edge = f.Margin.FieldsList.Single(field => field.Name == "Edge");
        var pairType = site.StartsWith("spread", StringComparison.Ordinal) ? Tuple(f.Engine, f.Engine) : Tuple(f.Engine, f.Int32);
        var whole = Local("whole", site == "property pattern" ? f.Margin : pairType, OwnershipKind.Owned);
        var take = Static("Take", f.Void, Declared("a", f.Engine, OwnershipKind.Owned), Declared("b", shape));
        var spread = Ref(whole);
        Statement refused = site switch
        {
            "spread filling an owned slot" => Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), take),
                [Spread(spread, 1), Spread(spread, 2)], f.Void, take, [f.Engine, shape])),
            "tuple pattern" => Run(Is(Ref(whole), new TuplePattern(HandBuiltModel.Node(), [new TypeTestPattern(HandBuiltModel.Node(37), shape, s), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null)], Tuple(shape, f.Int32), null, null))),
            "property pattern" => Run(Is(Ref(whole), new PropertyPattern(HandBuiltModel.Node(), f.Margin, [Member(edge, new TypeTestPattern(HandBuiltModel.Node(37), shape, s))]))),
            _ => new TupleDeconstructionStatement([s, new LocalVariable("n", f.Int32)], Ref(whole, 37)),
        };
        var keep = Static("Keep", f.Void, Declared("whole", whole.Type, OwnershipKind.Owned));
        var body = HandBuiltModel.Block(
            Declare(whole, site == "property pattern" ? New(f.Margin) : Literal(pairType, New(f.Engine), pairType.ElementTypes[1] == f.Engine ? New(f.Engine) : One())), refused,
            Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), keep), [Ref(whole)], f.Void, keep, [whole.Type])));

        var found = f.Model.Analyze(new OwnershipAnalyzer(), body).Concat(f.Model.Analyze(new HandOutAnalyzer(), body)).ToList();

        Assert.Equal(["MIST0486"], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("deconstruction")]
    [InlineData("spread")]
    [InlineData("deconstructing assignment")]
    public void AnOperandNoElementOfWhichIsHandedOutIsTakenApart(string form)
    {
        var pair = Tuple(f.Engine, f.Engine);
        var whole = Local("whole", pair, OwnershipKind.Owned);
        var a = new LocalVariable("a", f.Engine);
        var b = new LocalVariable("b", f.Engine);
        var take = Static("Take", f.Void, Declared("a", f.Engine, OwnershipKind.Owned), Declared("b", f.Engine, OwnershipKind.Owned));
        var keep = Static("Keep", f.Void, Declared("whole", pair, OwnershipKind.Owned));
        var spread = Ref(whole);
        Statement[] split = form switch
        {
            "deconstruction" => [new TupleDeconstructionStatement([a, b], Ref(whole))],
            "spread" => [Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), take),
                [Spread(spread, 1), Spread(spread, 2)], f.Void, take, [f.Engine, f.Engine]))],
            _ => [Declare(a, null), Declare(b, null), Run(Assign(Literal(pair, Ref(a), Ref(b)), Ref(whole)))],
        };
        var body = HandBuiltModel.Block([
            Declare(whole, Literal(pair, New(f.Engine), New(f.Engine))), .. split,
            Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), keep), [Ref(whole)], f.Void, keep, [pair]))]);

        var found = f.Model.Analyze(new OwnershipAnalyzer(), body).Concat(f.Model.Analyze(new HandOutAnalyzer(), body));

        Assert.Equal(["MIST0227"], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Fact]
    public void ADeconstructingAssignmentHandsNothingOutSoItTakesItsOperandApart()
    {
        var pair = Tuple(f.Engine, f.Int32);
        var whole = Local("whole", pair, OwnershipKind.Owned);
        var s = new LocalVariable("s", shape);
        var n = new LocalVariable("n", f.Int32);
        var keep = Static("Keep", f.Void, Declared("whole", pair, OwnershipKind.Owned));
        var body = HandBuiltModel.Block(
            Declare(whole, Literal(pair, New(f.Engine), One())), Declare(s, null), Declare(n, null),
            Run(Assign(Literal(Tuple(shape, f.Int32), Ref(s), Ref(n)), Ref(whole, 37))),
            Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), keep), [Ref(whole)], f.Void, keep, [pair])));

        var found = f.Model.Analyze(new OwnershipAnalyzer(), body).Concat(f.Model.Analyze(new HandOutAnalyzer(), body));

        Assert.Equal(["MIST0227"], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Fact]
    public void ADeconstructionHandingOutTwoAlikeElementsIsOneReportAndConsumesNothing()
    {
        var both = Tuple(f.Engine, f.Engine);
        var pair = Local("pair", both, OwnershipKind.Owned);
        var keep = Static("Keep", f.Void, Declared("pair", both, OwnershipKind.Owned));
        var body = HandBuiltModel.Block(
            Declare(pair, Literal(both, New(f.Engine), New(f.Engine))),
            new TupleDeconstructionStatement([new LocalVariable("a", shape), new LocalVariable("b", shape)], Ref(pair, 37)),
            Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), keep), [Ref(pair)], f.Void, keep, [both])));

        var found = f.Model.Analyze(new OwnershipAnalyzer(), body).Concat(f.Model.Analyze(new HandOutAnalyzer(), body));

        Assert.Equal("MIST0486", Assert.Single(found).Number.Value);
    }

    [Fact]
    public void ACallThatResolvedToNothingHandsNothingOut()
    {
        var e = Local("e", f.Engine, OwnershipKind.Owned);
        var keep = Static("Keep", f.Void, Declared("e", f.Engine, OwnershipKind.Owned));
        var body = HandBuiltModel.Block(
            Declare(e, New(f.Engine)),
            Run(new InvocationExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("unknown", UnknownType.Instance)), [Ref(e)], UnknownType.Instance, null, null)),
            Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), keep), [Ref(e)], f.Void, keep, [f.Engine])));

        Assert.Empty(f.Model.Analyze(new OwnershipAnalyzer(), body));
    }

    [Theory]
    [InlineData("field initializer", true)]
    [InlineData("property initializer", true)]
    [InlineData("property expression body", true)]
    [InlineData("chained constructor argument", true)]
    [InlineData("int initializer of an unknown field", false)]
    public void ADeclarationHandsOutAnOwnedValueAtItsInitializerOnce(string site, bool refused)
    {
        var holder = Class("Frame", default);
        var made = New(f.Engine, 37);
        switch(site)
        {
            case "field initializer":
                Hold(holder, "S", shape).Initializer = made;
                break;
            case "property initializer":
                holder.PropertiesList.Add(new Property("S", shape, DeclarationFragments.Public) { Initializer = made });
                break;
            case "property expression body":
                holder.PropertiesList.Add(new Property("S", shape, DeclarationFragments.Public) { Getter = new PropertyAccessor { ExpressionBody = made } });
                break;
            case "chained constructor argument":
                var target = new Constructor("Frame", holder, [Declared("s", shape)], DeclarationFragments.Public) { DeclaringType = holder, Body = HandBuiltModel.Block() };
                var chaining = new Constructor("Frame", holder, [], DeclarationFragments.Public)
                {
                    DeclaringType = holder,
                    ChainedConstructor = target,
                    ChainParameterTypes = [shape],
                    Body = HandBuiltModel.Block(),
                };
                chaining.ChainArgumentsList.Add(made);
                holder.ConstructorsList.AddRange([target, chaining]);
                break;
            default:
                Hold(holder, "S", UnknownType.Instance).Initializer = HandBuiltModel.Literal(f.Int32, 1L, 37);
                break;
        }

        var found = f.Model.Analyze(new HandOutAnalyzer(), types: [holder, f.Engine]);

        Assert.Equal(refused ? ["MIST0486"] : [], found.Select(diagnostic => diagnostic.Number.Value));
    }

    private static IsPatternExpression Is(Expression scrutinee, Pattern pattern)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, UnknownType.Instance);
    }

    private static PropertySubpattern Member(Field field, Pattern pattern)
    {
        return new PropertySubpattern(HandBuiltModel.Node(), field.Name, pattern, field.Type, new FieldResult(field, field.DeclaringType!, []));
    }

    private static MemberAccessExpression Spread(Expression operand, int item)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(90), operand, $"Item{item}", ((TupleType)operand.Type).ElementTypes[item - 1]);
    }

    private LiteralExpression One()
    {
        return HandBuiltModel.Literal(f.Int32, 1L);
    }

    private static NewExpression New(IMistType type, int offset = 0)
    {
        return new NewExpression(HandBuiltModel.Node(offset), type, [], null, [], []);
    }

    private static Parameter Declared(string name, IMistType type, OwnershipKind ownership = OwnershipKind.Unrestricted)
    {
        return new Parameter(name, type, new ParameterModifier(false, false, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(37) };
    }
}