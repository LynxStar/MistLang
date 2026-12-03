using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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

    private static Origins Survey(params Statement[] statements)
    {
        return new Origins(HandBuiltModel.Block(statements), null, ScopeKind.Pure);
    }

    private Method Static(string name, Parameter parameter)
    {
        var method = new Method(name, box, [parameter], new MemberModifiers { IsStatic = true }) { DeclaringType = probe };
        probe.MethodsList.Add(method);
        return method;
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