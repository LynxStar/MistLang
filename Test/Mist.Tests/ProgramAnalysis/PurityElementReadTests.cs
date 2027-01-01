// Purity Requirements 7.1 and 7.2: an element of a tuple or a struct is part of the value its field holds, so the field
// that holds the value decides whether a pure scope may read the element. An object a field holds is not part of it.

using Mist.ProgramAnalysis.Content;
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

public sealed class PurityElementReadTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    private readonly HandBuiltModel model = new();
    private readonly ClassType integer;
    private readonly ClassType bag = HandBuiltModel.Class("Bag");
    private readonly StructType point = HandBuiltModel.Struct("Point");
    private readonly ClassType host = HandBuiltModel.Class("Host");

    public PurityElementReadTests()
    {
        integer = model.Type("Int32");
        integer.Modifiers = new MemberModifiers { IsReadonly = true, IsIntrinsic = true };
        _ = Declare(bag, "Count", integer, Public);
        _ = Declare(point, "X", integer, Public);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("tuple", true)]
    [InlineData("named tuple", true)]
    [InlineData("nested tuple", true)]
    [InlineData("struct", true)]
    [InlineData("class", false)]
    public void AReadonlyStaticIsTheStorageOfItsElementsOnlyWhenItHoldsAValue(string held, bool expected)
    {
        var (type, _) = Shape(held);

        Assert.Equal(expected, SourceAccess.IsValueStorage(Static(Holder(type, isStatic: true, isReadonly: true))));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ATupleElementIsTheStorageOfItsOwnElements()
    {
        var (type, path) = Shape("nested tuple");
        var inner = Access(Static(Holder(type, isStatic: true, isReadonly: true)), path[0]);

        Assert.True(SourceAccess.IsValueStorage(inner));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("tuple", "static", true, null)]
    [InlineData("named tuple", "static", true, null)]
    [InlineData("nested tuple", "static", true, null)]
    [InlineData("struct", "static", true, null)]
    [InlineData("tuple", "this", true, null)]
    [InlineData("tuple", "parameter", true, null)]
    [InlineData("tuple", "static", false, "field 'Held'")]
    [InlineData("named tuple", "static", false, "field 'Held'")]
    [InlineData("nested tuple", "static", false, "field 'Held'")]
    [InlineData("struct", "static", false, "field 'Held'")]
    [InlineData("tuple", "this", false, "field 'Held'")]
    [InlineData("tuple", "parameter", false, "field 'Held'")]
    [InlineData("class", "static", true, "field 'Count'")]
    [InlineData("tuple of class", "static", true, "field 'Count'")]
    public void APureMethodReadsAnElementWhenTheFieldHoldingItIsStable(string held, string through, bool isReadonly, string? refused)
    {
        var (type, path) = Shape(held);
        var field = Holder(type, through == "static", isReadonly);
        var input = new LocalVariable("h", host) { Parameter = new Parameter("h", host) };
        Expression read = through switch
        {
            "static" => Static(field),
            "this" => new FieldReferenceExpression(HandBuiltModel.Node(), field),
            _ => Access(new LocalReferenceExpression(HandBuiltModel.Node(), input), field),
        };
        read = path.Aggregate(read, Access);
        var method = new Method("M", integer, through == "parameter" ? [input.Parameter] : [], Public with { IsPure = true, IsReadonly = true })
        {
            DeclaringType = host,
            Body = HandBuiltModel.Block(new ReturnStatement(read, integer)),
        };
        host.MethodsList.Add(method);

        var findings = model.Analyze(new PurityAnalyzer(), method.Body, [bag, point, host], host, method);

        if(refused is null)
        {
            Assert.True(findings.Count == 0, string.Join("; ", findings.Select(finding => finding.Message)));
            return;
        }

        var finding = Assert.Single(findings);
        Assert.Equal("MIST0138", finding.Number.Value);
        Assert.Contains(refused, finding.Message, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("coalesce", "a readonly field", true, null)]
    [InlineData("switch", "a readonly field", true, null)]
    [InlineData("coalesce", "a readonly field", false, null)]
    [InlineData("switch", "a readonly field", false, null)]
    [InlineData("coalesce", "a new value", true, null)]
    [InlineData("coalesce", "a mutable field", true, "field 'Other'")]
    [InlineData("switch", "a mutable field", true, "field 'Other'")]
    public void APureMethodReadsAFieldOfTheStructItSelectsWhenEveryChoiceIsStable(string selection, string other, bool isAccess, string? refused)
    {
        var maybe = new UnionType([point, model.Type("Void")]);
        var first = Static(Holder(selection == "coalesce" ? maybe : point, isStatic: true, isReadonly: true));
        Expression second = other == "a new value"
            ? new DefaultExpression(HandBuiltModel.Node(), point)
            : Static(Declare(host, "Other", point, Public with { IsStatic = true, IsReadonly = other == "a readonly field" }));
        var any = new CatchAllPattern(HandBuiltModel.Node(), integer, null);
        Expression selected = selection == "coalesce"
            ? new CoalesceExpression(HandBuiltModel.Node(), first, second, point)
            : new SwitchExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(integer, 0L),
                [new SwitchArm(HandBuiltModel.Node(), new ComparisonPattern(HandBuiltModel.Node(), integer, ComparisonKind.Equal, HandBuiltModel.Literal(integer, 0L)), null, first),
                    new SwitchArm(HandBuiltModel.Node(), any, null, second)], point);
        var field = point.FieldsList[0];
        Expression read = isAccess
            ? Access(selected, field)
            : new IsPatternExpression(HandBuiltModel.Node(), selected,
                new PropertyPattern(HandBuiltModel.Node(), point, [new PropertySubpattern(HandBuiltModel.Node(), field.Name, any, integer, new FieldResult(field, point, []))]), model.Type("Boolean"));
        var method = new Method("M", read.Type, [], Public with { IsStatic = true, IsPure = true })
        {
            DeclaringType = host,
            Body = HandBuiltModel.Block(new ReturnStatement(read, read.Type)),
        };
        host.MethodsList.Add(method);

        var findings = model.Analyze(new PurityAnalyzer(), method.Body, [bag, point, host], host, method);

        Assert.Equal(refused is null ? [] : ["MIST0138"], findings.Select(finding => finding.Number.Value));
        Assert.All(findings, finding => Assert.Contains(refused!, finding.Message, StringComparison.Ordinal));
    }

    private (IMistType Type, Field[] Path) Shape(string held)
    {
        var pair = model.Interner.GetOrCreateTupleType([integer, integer]);
        var named = new NamedTupleType(pair, ["x", "y"]);
        var nested = model.Interner.GetOrCreateTupleType([pair, integer]);
        var bags = model.Interner.GetOrCreateTupleType([bag, integer]);

        return held switch
        {
            "tuple" => (pair, [pair.PositionalFields[0]]),
            "named tuple" => (named, [named.Fields.Single(field => field.Name == "x")]),
            "nested tuple" => (nested, [nested.PositionalFields[0], pair.PositionalFields[1]]),
            "tuple of class" => (bags, [bags.PositionalFields[0], bag.FieldsList[0]]),
            "struct" => (point, [point.FieldsList[0]]),
            _ => (bag, [bag.FieldsList[0]]),
        };
    }

    private Field Holder(IMistType type, bool isStatic, bool isReadonly)
    {
        return Declare(host, "Held", type, Public with { IsStatic = isStatic, IsReadonly = isReadonly });
    }

    private static Field Declare(ConcreteType owner, string name, IMistType type, MemberModifiers modifiers)
    {
        var field = new Field(name, type, OwnershipKind.Unrestricted, modifiers) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        return field;
    }

    private MemberAccessExpression Static(Field field)
    {
        return Access(new TypeReferenceExpression(HandBuiltModel.Node(), host), field);
    }

    private static MemberAccessExpression Access(Expression receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, receiver.Type, []));
    }
}