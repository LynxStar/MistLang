using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class OriginsEscapeTests
{
    private readonly ClassType box = HandBuiltModel.Class("Box");
    private readonly StructType token = HandBuiltModel.Struct("Token");
    private readonly ClassType probe = HandBuiltModel.Class("Probe");

    [Theory]
    [InlineData("plain", true)]
    [InlineData("owned", false)]
    [InlineData("borrowed", false)]
    [InlineData("frozen", false)]
    [InlineData("readonly ref", false)]
    public void AnArgumentEscapesUnlessTheParameterTakesItOrLeasesIt(string modifier, bool escapes)
    {
        var a = new LocalVariable("a", box);
        var taken = modifier switch
        {
            "owned" => new ParameterModifier(false, false, OwnershipKind.Owned),
            "borrowed" => new ParameterModifier(false, false, OwnershipKind.Borrowed),
            "frozen" => new ParameterModifier(false, false, OwnershipKind.Frozen),
            "readonly ref" => new ParameterModifier(true, true, OwnershipKind.Unrestricted),
            _ => default,
        };
        var keep = Static("Keep", new Parameter("value", box, taken));
        var origins = Survey(Made(a), Run(Call(keep, Ref(a))));

        Assert.Equal(escapes, origins.Escapes(a));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AnOperandOfADeclaredOperatorIsHandedToIt(bool intrinsic, bool escapes)
    {
        var a = new LocalVariable("a", box);
        var plus = new Operator(OperatorKind.Plus, box, [new Parameter("left", box), new Parameter("right", box)],
            new MemberModifiers { IsStatic = true, IsIntrinsic = intrinsic })
        { DeclaringType = box };
        var sum = new BinaryExpression(HandBuiltModel.Node(), Ref(a), BinaryOperatorKind.Add, Ref(a), box) { Operator = plus };
        var origins = Survey(Made(a), new LocalDeclarationStatement(new LocalVariable("sum", box), sum));

        Assert.Equal(escapes, origins.Escapes(a));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AnOperandOfADeclaredCompoundOperatorIsHandedToIt(bool intrinsic, bool escapes)
    {
        var a = new LocalVariable("a", box);
        var total = new LocalVariable("total", box);
        var plus = Declared(OperatorKind.Plus, intrinsic, new Parameter("left", box), new Parameter("right", box));
        var add = new CompoundAssignmentExpression(HandBuiltModel.Node(), Ref(total), BinaryOperatorKind.Add, Ref(a), box, plus, IncrementForm.None);
        var origins = Survey(Made(a), Made(total), Run(add));

        Assert.Equal(escapes, origins.Escapes(a));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AnOperandOfADeclaredUnaryOperatorIsHandedToIt(bool intrinsic, bool escapes)
    {
        var a = new LocalVariable("a", box);
        var minus = Declared(OperatorKind.Minus, intrinsic, new Parameter("value", box));
        var negated = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, Ref(a), box) { Operator = minus };
        var origins = Survey(Made(a), new LocalDeclarationStatement(new LocalVariable("negated", box), negated));

        Assert.Equal(escapes, origins.Escapes(a));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnIndexIsHandedToTheIndexer_AndTheReceiverEscapesOnlyWhenAnAccessorLeaksIt(bool getterLeaks)
    {
        var a = new LocalVariable("a", box);
        var holder = new LocalVariable("holder", box);
        var indexer = new Indexer(box, [new Parameter("at", box)], default) { DeclaringType = box, Getter = Accessor(getterLeaks) };
        var element = new IndexExpression(HandBuiltModel.Node(), Ref(holder), Ref(a), box) { Indexer = indexer };
        var origins = Survey(Made(a), Made(holder), Run(element));

        Assert.True(origins.Escapes(a));
        Assert.Equal(getterLeaks, origins.Escapes(holder));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReceiverEscapesWhenItsPropertysAccessorLeaksIt(bool getterLeaks)
    {
        var a = new LocalVariable("a", box);
        var shown = new Property("Shown", box, default) { DeclaringType = box, Getter = Accessor(getterLeaks) };
        var read = new MemberAccessExpression(HandBuiltModel.Node(), Ref(a), shown.Name, box, member: new PropertyResult(shown, box, []));
        var origins = Survey(Made(a), Run(read));

        Assert.Equal(getterLeaks, origins.Escapes(a));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void AConversionOperandIsHandedToItOnlyWhenTheCloneItRunsThroughRetainsIt(bool isImplicit, bool cloneLeaks)
    {
        var a = new LocalVariable("a", box);
        var clone = new Method("Clone", box, [], default)
        {
            DeclaringType = box,
            Body = cloneLeaks ? HandBuiltModel.Block(Run(new ThisExpression(HandBuiltModel.Node(), box))) : HandBuiltModel.Block(),
        };
        var conversion = new CastOperator(box, new Parameter("value", box), isImplicit, new MemberModifiers { IsStatic = true }) { DeclaringType = box, ClonesThrough = clone };
        ConversionFunction[] chosen = [new ConversionFunction(conversion, box, box)];
        Expression converted = isImplicit
            ? new ImplicitConversionExpression(HandBuiltModel.Node(), Ref(a), box, chosen)
            : new CastExpression(HandBuiltModel.Node(), Ref(a), box, chosen, box);
        var origins = Survey(Made(a), new LocalDeclarationStatement(new LocalVariable("copy", box), converted));

        Assert.Equal(cloneLeaks, origins.Escapes(a));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void AValueStoredThroughARefParameterEscapes(bool isRef, bool escapes)
    {
        var a = new LocalVariable("a", box);
        var slot = new LocalVariable("slot", box) { Parameter = new Parameter("slot", box, new ParameterModifier(false, isRef, OwnershipKind.Unrestricted)) };
        var origins = Survey(Made(a), Run(new AssignmentExpression(HandBuiltModel.Node(), Ref(slot), Ref(a), box)));

        Assert.Equal(escapes, origins.Escapes(a));
    }

    [Theory]
    [InlineData("Box", true)]
    [InlineData("Token", false)]
    public void ACopyThatEscapesTakesItsSourceWith_WhenTheCopySharesState(string type, bool escapes)
    {
        IMistType held = type == "Box" ? box : token;
        var a = new LocalVariable("a", held);
        var b = new LocalVariable("b", held);
        var keep = Static("Keep", new Parameter("value", held));
        var origins = Survey(
            new LocalDeclarationStatement(a, new NewExpression(HandBuiltModel.Node(), held, [], null, [], [])),
            new LocalDeclarationStatement(b, Ref(a)),
            Run(Call(keep, Ref(b))));

        Assert.True(origins.Escapes(b));
        Assert.Equal(escapes, origins.Escapes(a));
    }

    [Fact]
    public void AnEscapingCopySharesTheNarrowedLocalButStopsAtANonRetainingOperator()
    {
        var child = HandBuiltModel.Class("Child", box);
        var left = new LocalVariable("left", box);
        var right = new LocalVariable("right", box);
        var copy = new LocalVariable("copy", child);
        var view = new AsExpression(HandBuiltModel.Node(), Ref(left), child, AsConversionKind.Narrowing, null, new UnionType([child, HandBuiltModel.Struct("Void")]));
        var op = HandBuiltModel.Conversion(child, box, child, isIntrinsic: true);
        var call = new ImplicitConversionExpression(HandBuiltModel.Node(), Ref(right), child, [new ConversionFunction(op, box, child)]);
        var selected = new CoalesceExpression(HandBuiltModel.Node(), view, call, child);
        var keep = Static("Keep", new Parameter("value", child));
        var origins = Survey(Made(left), Made(right), new LocalDeclarationStatement(copy, selected), Run(Call(keep, Ref(copy))));

        Assert.True(origins.Escapes(left));
        Assert.False(origins.Escapes(right));
    }

    [Fact]
    public void AnExplicitViewCanExposeChangeableStateThroughAnImplicitConversion()
    {
        var value = HandBuiltModel.Literal(token);
        var view = new CastExpression(HandBuiltModel.Node(), value, box, [], box);
        var result = new ImplicitConversionExpression(HandBuiltModel.Node(), view, box, []);
        var origins = Survey(Run(result));

        Assert.Equal(Origin.Own, origins.Of(value));
        Assert.Equal(Origin.External, origins.Of(result));
    }

    [Fact]
    public void AValueStoredThroughARefLocalEscapes()
    {
        var a = new LocalVariable("a", box);
        var target = new LocalVariable("target", box);
        var alias = new LocalVariable("alias", box) { IsRef = true };
        var origins = Survey(
            Made(a),
            Made(target),
            new LocalDeclarationStatement(alias, Ref(target)),
            Run(new AssignmentExpression(HandBuiltModel.Node(), Ref(alias), Ref(a), box)));

        Assert.True(origins.Escapes(a));
    }

    [Fact]
    public void AnErrorExpressionIsNotTheScopesOwn()
    {
        var failed = new ErrorExpression(HandBuiltModel.Node());

        Assert.Equal(Origin.External, Survey(Run(failed)).Of(failed));
    }

    private Origins Survey(params Statement[] statements)
    {
        return new Origins(new FlowGraphs(), HandBuiltModel.Block(statements), null, ScopeKind.Pure, keepsReceiver: member => ReferenceEquals(member, box));
    }

    private Method Static(string name, Parameter parameter)
    {
        var method = new Method(name, box, [parameter], new MemberModifiers { IsStatic = true }) { DeclaringType = probe };
        probe.MethodsList.Add(method);
        return method;
    }

    private Operator Declared(OperatorKind kind, bool intrinsic, params Parameter[] parameters)
    {
        return new Operator(kind, box, [.. parameters], new MemberModifiers { IsStatic = true, IsIntrinsic = intrinsic }) { DeclaringType = box };
    }

    private PropertyAccessor Accessor(bool leaks)
    {
        return leaks
            ? new PropertyAccessor { Body = HandBuiltModel.Block(Run(new ThisExpression(HandBuiltModel.Node(), box))) }
            : new PropertyAccessor { IsAuto = true };
    }

    private static InvocationExpression Call(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method, null);
    }

    private LocalDeclarationStatement Made(LocalVariable local)
    {
        return new LocalDeclarationStatement(local, new NewExpression(HandBuiltModel.Node(), box, [], null, [], []));
    }

    private static ExpressionStatement Run(Expression expression)
    {
        return new ExpressionStatement(expression);
    }

    private static LocalReferenceExpression Ref(LocalVariable local)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }
}