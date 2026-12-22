using Mist.ProgramAnalysis;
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
public sealed class ValueWritesTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType counter = HandBuiltModel.Class("Counter");
    private readonly StructType point = HandBuiltModel.Struct("Pt");
    private readonly ClassType integer;
    private readonly Field count;
    private readonly Field spot;
    private readonly Field other;
    private readonly Field calls;
    private readonly Field x;
    private readonly Method add;
    private readonly Method log;
    private readonly Method move;
    private readonly Property level;
    private readonly Property written;

    public ValueWritesTests()
    {
        integer = model.Type("Int32");
        count = Of(new Field("Count", integer, default, default) { DeclaringType = counter });
        spot = Of(new Field("Spot", point, default, default) { DeclaringType = counter });
        other = Of(new Field("Other", counter, default, default) { DeclaringType = counter });
        calls = Of(new Field("Calls", integer, default, new MemberModifiers { IsStatic = true }) { DeclaringType = counter });
        x = new Field("X", integer, default, default) { DeclaringType = point };
        point.FieldsList.Add(x);
        add = Member("Add", counter, Set(Own(count)));
        log = Member("Log", counter, Set(Own(calls)));
        move = Member("Move", point, Set(Own(x)));
        level = new Property("Level", integer, default) { Getter = new PropertyAccessor { IsAuto = true }, Setter = new PropertyAccessor { IsAuto = true }, DeclaringType = counter };
        written = new Property("Written", integer, default)
        {
            Getter = new PropertyAccessor { Body = add.Body },
            Setter = new PropertyAccessor { Body = log.Body },
            DeclaringType = counter,
        };
    }

    [Theory]
    [InlineData("own field")]
    [InlineData("compound assignment")]
    [InlineData("exchange")]
    [InlineData("field of a stored struct")]
    [InlineData("member of a stored struct")]
    [InlineData("auto setter")]
    [InlineData("getter that writes")]
    [InlineData("getter in a pattern")]
    [InlineData("another member")]
    [InlineData("method group")]
    [InlineData("local that refers to it")]
    [InlineData("handed to a method that writes it")]
    [InlineData("handed to an operator that writes it")]
    [InlineData("field lent to a method that writes it")]
    [InlineData("field lent to a method not seen")]
    [InlineData("ref local")]
    [InlineData("local function")]
    public void AMemberThatChangesTheValueItRunsOnWritesIt(string form)
    {
        Assert.True(ValueWrites.By(Member("Probe", counter, Body(form))));
    }

    [Theory]
    [InlineData("static field")]
    [InlineData("field of another object")]
    [InlineData("member of the object a field refers to")]
    [InlineData("local of the same type")]
    [InlineData("copy of a stored struct")]
    [InlineData("setter that writes only a static")]
    [InlineData("handed to a method that only reads it")]
    [InlineData("stored struct handed by value")]
    [InlineData("field lent to a method that only reads it")]
    [InlineData("ref local only read")]
    [InlineData("member of object")]
    public void AMemberThatChangesSomethingElseDoesNotWriteItsValue(string form)
    {
        Assert.False(ValueWrites.By(Member("Probe", counter, Body(form))));
    }

    [Fact]
    public void AMemberWhoseBodyMayNotBeTheOneThatRunsIsNotKnownToWrite()
    {
        var shape = new AbstractType("Shape", "Probe", new Scope(null), null, null);

        Assert.False(ValueWrites.By(Member("Default", shape, Set(Own(count)))));
        Assert.False(ValueWrites.By(new Method("Bodiless", integer, [], default) { DeclaringType = counter }));
        Assert.False(ValueWrites.By(null));
    }

    [Fact]
    public void MembersThatCallEachOtherAreEachReadOnce()
    {
        var calling = HandBuiltModel.Block(new ExpressionStatement(new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("n", integer))));
        var first = new Method("First", integer, [], default) { Body = calling, DeclaringType = counter };
        calling.Statements = [new ExpressionStatement(Call(new ThisExpression(HandBuiltModel.Node(), counter), first))];

        Assert.False(ValueWrites.By(first));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnExtensionMemberIsJudgedByItsReceiver(bool writes)
    {
        var self = new LocalVariable("self", counter);
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { Receiver = self };
        var target = writes ? Read(Name(self), count) : Read(Name(new LocalVariable("made", counter)), count);

        Assert.Equal(writes, ValueWrites.By(new Method("Grow", integer, [], default) { Body = HandBuiltModel.Block(Set(target)), DeclaringBlock = block }));
    }

    [Theory]
    [InlineData("argument", true)]
    [InlineData("argument", false)]
    [InlineData("ref local", true)]
    [InlineData("ref local", false)]
    public void AFieldOfAReadonlyConstrainedValueIsLentToARefThatOnlyReadsIt(string site, bool writes)
    {
        var type = new TypeParameter("T", 0, new Scope(null), null);
        type.ConstraintsList.AddRange([new TypeConstraint(counter), new KeywordConstraint(TypeParameterConstraintKind.Readonly)]);
        var lent = Read(Name(new LocalVariable("t", type)), count);
        var alias = new LocalVariable("r", integer) { IsRef = true };
        Statement use = writes ? Set(Name(alias)) : new ExpressionStatement(Name(alias));
        Statement[] body = site == "argument" ? [Lend(lent, writes)] : [new LocalDeclarationStatement(alias, lent), use];

        var findings = model.Analyze(new PositionAnalyzer(), HandBuiltModel.Block(body));

        Assert.Equal(writes ? ["MIST0252"] : [], findings.Select(finding => finding.Number.Value));
    }

    private Statement[] Body(string form)
    {
        var node = HandBuiltModel.Node();
        var self = new ThisExpression(node, counter);
        var alias = new LocalVariable("me", counter);
        var made = new LocalVariable("made", counter);
        var copy = new LocalVariable("copy", point);
        var reference = new LocalVariable("r", integer) { IsRef = true };

        return form switch
        {
            "own field" => [Set(Own(count))],
            "compound assignment" => [new ExpressionStatement(new CompoundAssignmentExpression(node, Own(count), BinaryOperatorKind.Add, HandBuiltModel.Literal(integer, 1L), integer, null, IncrementForm.None))],
            "exchange" => [new ExpressionStatement(new SwapExpression(node, Own(count), Name(new LocalVariable("n", integer)), model.Type("Void")))],
            "field of a stored struct" => [Set(Read(Own(spot), x))],
            "member of a stored struct" => [new ExpressionStatement(Call(Own(spot), move))],
            "auto setter" => [Set(Get(self, level))],
            "getter that writes" => [new ExpressionStatement(Get(self, written))],
            "getter in a pattern" => [new ExpressionStatement(new IsPatternExpression(node, self, new PropertyPattern(node, counter,
                [new PropertySubpattern(node, written.Name, new CatchAllPattern(node, integer, new LocalVariable("read", integer)), integer, new PropertyResult(written, counter, []))]), model.Type("Boolean")))],
            "another member" => [new ExpressionStatement(Call(self, add))],
            "method group" => [new ExpressionStatement(new FunctionReferenceExpression(node, self, add, new FunctionType([], integer)))],
            "local that refers to it" => [new LocalDeclarationStatement(alias, self), Set(Read(Name(alias), count))],
            "handed to a method that writes it" => [Hand(self, writes: true)],
            "handed to an operator that writes it" => [new ExpressionStatement(new UnaryExpression(node, UnaryOperatorKind.Negate, self, integer) { Operator = Negation() })],
            "field lent to a method that writes it" => [Lend(Own(count), writes: true)],
            "field lent to a method not seen" => [Lend(Own(count), writes: null)],
            "ref local" => [new LocalDeclarationStatement(reference, Own(count)), Set(Name(reference))],
            "local function" => [new LocalFunctionStatement(new Method("go", integer, [], default) { Body = add.Body }, [])],
            "static field" => [Set(Own(calls))],
            "field of another object" => [Set(Read(Name(made), count))],
            "member of the object a field refers to" => [new ExpressionStatement(Call(Own(other), add))],
            "local of the same type" => [new LocalDeclarationStatement(made, Name(new LocalVariable("given", counter))), new ExpressionStatement(Call(Name(made), add))],
            "copy of a stored struct" => [new LocalDeclarationStatement(copy, Own(spot)), new ExpressionStatement(Call(Name(copy), move))],
            "setter that writes only a static" => [Set(Get(self, written))],
            "handed to a method that only reads it" => [Hand(self, writes: false)],
            "stored struct handed by value" => [HandStruct()],
            "field lent to a method that only reads it" => [Lend(Own(count), writes: false)],
            "ref local only read" => [new LocalDeclarationStatement(reference, Own(count)), new ExpressionStatement(Name(reference))],
            "member of object" => [new ExpressionStatement(Call(self, new Method("GetHashCode", integer, [], default) { DeclaringType = model.Type("Object") }))],
            _ => throw new ArgumentOutOfRangeException(nameof(form)),
        };
    }

    private Operator Negation()
    {
        var operand = new Parameter("operand", counter);
        return new Operator(OperatorKind.Minus, integer, [operand], new MemberModifiers { IsStatic = true })
        {
            Body = HandBuiltModel.Block(Set(Read(Name(new LocalVariable("operand", counter) { Parameter = operand }), count))),
            DeclaringType = counter,
        };
    }

    private ExpressionStatement Hand(Expression value, bool writes)
    {
        return Pass(value, counter, default, given => writes ? Set(Read(given, count)) : new ExpressionStatement(Read(given, count)));
    }

    private ExpressionStatement HandStruct()
    {
        return Pass(Own(spot), point, default, given => Set(Read(given, x)));
    }

    private ExpressionStatement Lend(Expression place, bool? writes)
    {
        var byRef = new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref);
        return Pass(place, integer, byRef, given => writes switch { true => Set(given), false => new ExpressionStatement(given), null => null });
    }

    private ExpressionStatement Pass(Expression value, IMistType type, ParameterModifier modifier, Func<LocalReferenceExpression, Statement?> use)
    {
        var parameter = new Parameter("given", type, modifier);
        var statement = use(Name(new LocalVariable("given", type) { Parameter = parameter, IsRef = modifier.IsRef }));
        var callee = new Method("Take", integer, [parameter], new MemberModifiers { IsStatic = true })
        {
            Body = statement is null ? null : HandBuiltModel.Block(statement),
            DeclaringType = counter,
        };
        var named = new MethodGroupExpression(HandBuiltModel.Node(), null, callee.Name, [callee], null);
        return new ExpressionStatement(new InvocationExpression(HandBuiltModel.Node(), named, [value], integer, callee, [type]) { WrittenRef = [modifier.IsRef] });
    }

    private Method Member(string name, MemberType declaring, params Statement[] body)
    {
        return new Method(name, integer, [], default) { Body = HandBuiltModel.Block(body), DeclaringType = declaring };
    }

    private Field Of(Field field)
    {
        counter.FieldsList.Add(field);
        return field;
    }

    private ExpressionStatement Set(Expression target)
    {
        return new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), target, HandBuiltModel.Literal(integer, 1L), integer));
    }

    private static FieldReferenceExpression Own(Field field)
    {
        return new FieldReferenceExpression(HandBuiltModel.Node(), field);
    }

    private static LocalReferenceExpression Name(LocalVariable local)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }

    private static MemberAccessExpression Read(Expression receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, field.DeclaringType!, []));
    }

    private static MemberAccessExpression Get(Expression receiver, Property property)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, property.Name, property.Type, member: new PropertyResult(property, property.DeclaringType!, []));
    }

    private static InvocationExpression Call(Expression receiver, Method method)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, method.ReturnType), [], method.ReturnType, method, []);
    }
}