using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class GenericMethodGroupEmissionTests
{
    private readonly HandBuiltModel built = new();
    private readonly ClassType api = HandBuiltModel.Class("Api");
    private readonly Storm.Runtime.SyntaxNode node = HandBuiltModel.Node();

    public GenericMethodGroupEmissionTests()
    {
        api.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
    }

    [Theory]
    [InlineData("Int32", "int")]
    [InlineData("String", "string")]
    [InlineData("Int64", "long")]
    [InlineData("K", "K")]
    public void AStaticMethodValueSpellsItsBoundTypeArgument(string name, string spelling)
    {
        var type = name == "K" ? (IMistType)new TypeParameter("K", 0, api.Scope, api) : built.Type(name);
        var same = Generic("Same", isStatic: true);

        Assert.Equal($"global::Probe.Api.Same<{spelling}>", Emit(Group(same, type, type)));
    }

    [Fact]
    public void AnInstanceMethodValueKeepsItsReceiverAndSpellsItsBoundTypeArgument()
    {
        var show = Generic("Show", isStatic: false);
        var receiver = new LocalReferenceExpression(node, new LocalVariable("box", api));

        Assert.Equal("box.Show<bool>", Emit(Group(show, built.Type("Boolean"), built.Type("String"), receiver)));
    }

    [Theory]
    [InlineData("Int32")]
    [InlineData("String")]
    public void AMethodValueNamesTheSpecializedDeclarationForItsBoundTypeArgument(string name)
    {
        var type = built.Type(name);
        var text = built.Type("String");
        var lift = Generic("Lift", isStatic: true);
        var optional = built.Interner.GetOrCreateUnionType([lift.TypeParametersList[0], built.Type("Void")]);
        lift.ParametersList.Add(new Parameter("value", optional));
        _ = built.Model.RegisterType(api);
        built.Model.GenericCalls.Record(lift, [type]);
        var diagnostics = new DiagnosticBag();
        using var specializing = UnionSpecialization.Enter(built.Model, diagnostics);
        var reference = new FunctionReferenceExpression(node, new TypeReferenceExpression(node, api), lift,
            new FunctionType([new UnionType([type, built.Type("Void")])], text))
        {
            TypeArguments = [type],
        };

        Assert.Equal($"global::Probe.Api.Lift__Standard_{name}", BodyEmitter.Render(reference, diagnostics));
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false, "global::Probe.Api.Apply(global::Probe.Api.Same<int>, 3)")]
    [InlineData(true, "global::Probe.Api.Twice<int>(3, global::Probe.Api.Same<int>)")]
    public void AMethodValueKeptInAnArgumentRetainsItsQualificationAndTypeArgument(bool generic, string expected)
    {
        var integer = built.Type("Int32");
        var group = Group(Generic("Same", isStatic: true), integer, integer);
        var value = HandBuiltModel.Literal(integer, 3);
        var method = new Method(generic ? "Twice" : "Apply", integer, [], new MemberModifiers { IsStatic = true }) { DeclaringType = api };
        IMistType[] types = generic ? [integer] : [];
        Expression[] arguments = generic ? [value, group] : [group, value];

        Assert.Equal(expected, Emit(Call(method, arguments, types)));
    }

    [Fact]
    public void ACallStatesItsBoundTypeArgumentsWhenOneArgumentIsALambda()
    {
        var integer = built.Type("Int32");
        var boolean = built.Type("Boolean");
        var argument = new LocalVariable("x", integer);
        var predicate = new BinaryExpression(node, new LocalReferenceExpression(node, argument), BinaryOperatorKind.GreaterThan,
            HandBuiltModel.Literal(integer, 1), boolean);
        var lambda = new LambdaExpression(node, [argument], predicate, null, false, new FunctionType([integer], boolean));
        var method = new Method("Pass", boolean, [], new MemberModifiers { IsStatic = true }) { DeclaringType = api };

        Assert.Equal("global::Probe.Api.Pass<int, bool>(3, (int x) => x > 1)",
            Emit(Call(method, [HandBuiltModel.Literal(integer, 3), lambda], [integer, boolean])));
    }

    private Method Generic(string name, bool isStatic)
    {
        var parameter = new TypeParameter("T", 0, api.Scope, null);
        var method = new Method(name, name == "Same" ? parameter : built.Type("String"), [],
            new MemberModifiers { IsStatic = isStatic, Accessibility = Accessibility.Public })
        {
            DeclaringType = api,
        };
        method.TypeParametersList.Add(parameter);
        api.MethodsList.Add(method);
        return method;
    }

    private FunctionReferenceExpression Group(Method method, IMistType argument, IMistType result, Expression? receiver = null)
    {
        return new FunctionReferenceExpression(node, receiver ?? new TypeReferenceExpression(node, api), method,
            new FunctionType([argument], result))
        {
            TypeArguments = [argument],
        };
    }

    private InvocationExpression Call(Method method, Expression[] arguments, IMistType[] types)
    {
        var reference = new MemberAccessExpression(node, new TypeReferenceExpression(node, api), method.Name, method.ReturnType, types);
        return new InvocationExpression(node, reference, arguments, method.ReturnType, method, arguments.Select(argument => argument.Type).ToArray());
    }

    private static string Emit(Expression expression)
    {
        var diagnostics = new DiagnosticBag();
        var emitted = BodyEmitter.Render(expression, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return emitted;
    }
}