using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationFragments;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class ReceiverDefaultsTests
{
    private readonly IMistType integer = new HandBuiltModel().Type("Int32");
    private readonly ClassType outer = Class("Outer");
    private readonly AbstractType contract;
    private readonly Method next;
    private readonly Method take;

    public ReceiverDefaultsTests()
    {
        contract = new AbstractType("ICount", "Probe", outer.Scope, outer, null) { Modifiers = Public };
        next = Declare(contract, "Next", Public);
        take = Declare(outer, "Take", Public with { IsStatic = true }, contract);
    }

    [Theory]
    [InlineData("Next()", true)]
    [InlineData("this.Next()", true)]
    [InlineData("a default calling Next()", true)]
    [InlineData("4", false)]
    [InlineData("Take(this)", false)]
    [InlineData("this.Extended()", false)]
    [InlineData("() => Next()", false)]
    [InlineData("a group of Next", false)]
    [InlineData("a default calling Take(this)", false)]
    public void ADefaultRunsOnTheStructOnlyWhereItUsesTheReceiverAndKeepsItToItself(string body, bool runs)
    {
        var self = new ThisExpression(Node(), contract);
        var function = new FunctionType([], integer);
        Expression value = body switch
        {
            "Next()" => Call(next),
            "this.Next()" => Call(next, self),
            "a default calling Next()" => Call(Default("Inner", Call(next))),
            "4" => Literal(integer, 4),
            "Take(this)" => Call(take, null, self),
            "this.Extended()" => Call(new Method("Extended", integer, [], Public) { DeclaringBlock = new ExtensionBlock("it", "Probe", new Scope(null), null) }, self),
            "() => Next()" => new LambdaExpression(Node(), [], Call(next), null, false, function),
            "a group of Next" => new FunctionReferenceExpression(Node(), null, next, function),
            _ => Call(Default("Inner", Call(take, null, self))),
        };

        Assert.Equal(runs, ReceiverDefaults.RunOn(Conformer(nested: false), Default("Label", value), contract));
    }

    [Theory]
    [InlineData("private method", false, false)]
    [InlineData("private method", true, true)]
    [InlineData("protected method", false, false)]
    [InlineData("internal method", false, true)]
    [InlineData("private field", false, false)]
    [InlineData("private setter", false, false)]
    [InlineData("private constructor", false, false)]
    [InlineData("private type", false, false)]
    [InlineData("private type", true, true)]
    [InlineData("public method of a private type", false, false)]
    [InlineData("a default calling a private method", false, false)]
    public void ADefaultRunsOnTheStructOnlyWhereTheStructReachesWhatItNames(string named, bool nested, bool runs)
    {
        var hidden = new ClassType("Hidden", "Probe", outer.Scope, outer, null) { Modifiers = Restricted(Accessibility.Private) };
        var secret = Declare(outer, "Secret", Restricted(Accessibility.Private) with { IsStatic = true });
        Expression value = named switch
        {
            "private method" => Call(secret),
            "protected method" => Call(Declare(outer, "Secret", Restricted(Accessibility.Protected) with { IsStatic = true })),
            "internal method" => Call(Declare(outer, "Secret", Restricted(Accessibility.Internal) with { IsStatic = true })),
            "private field" => new FieldReferenceExpression(Node(),
                new Field("secret", integer, OwnershipKind.Unrestricted, Restricted(Accessibility.Private) with { IsStatic = true }) { DeclaringType = outer }),
            "private setter" => new PropertyReferenceExpression(Node(), new Property("Count", integer, Public with { IsStatic = true })
            {
                DeclaringType = outer,
                Getter = new PropertyAccessor { IsAuto = true },
                Setter = new PropertyAccessor { IsAuto = true, OwnModifiers = Restricted(Accessibility.Private) },
            }),
            "private constructor" => new NewExpression(Node(), outer, [], new Constructor("Outer", outer, [], Restricted(Accessibility.Private)) { DeclaringType = outer }, [], []),
            "private type" => new DefaultExpression(Node(), hidden),
            "public method of a private type" => Call(Declare(hidden, "Shown", Public with { IsStatic = true })),
            _ => Call(Default("Inner", Call(secret))),
        };

        Assert.Equal(runs, ReceiverDefaults.RunOn(Conformer(nested), Default("Label", Call(next), value), contract));
    }

    [Theory]
    [InlineData("static method", true)]
    [InlineData("method", false)]
    [InlineData("field", false)]
    [InlineData("property", false)]
    public void AProtectedInstanceMemberIsOutOfReachOfAStructInADerivedClass(string named, bool runs)
    {
        var hidden = Restricted(Accessibility.Protected);
        var instance = new DefaultExpression(Node(), outer);
        Expression value = named switch
        {
            "static method" => Call(Declare(outer, "Secret", hidden with { IsStatic = true })),
            "method" => Call(Declare(outer, "Secret", hidden), instance),
            "field" => new MemberAccessExpression(Node(), instance, "secret", integer,
                member: new FieldResult(new Field("secret", integer, OwnershipKind.Unrestricted, hidden) { DeclaringType = outer }, outer, [])),
            _ => new MemberAccessExpression(Node(), instance, "Secret", integer,
                member: new PropertyResult(new Property("Secret", integer, hidden) { DeclaringType = outer, Getter = new PropertyAccessor { IsAuto = true } }, outer, [])),
        };
        var structure = new StructType("Taking", "Probe", new Scope(null), Class("Derived", outer), null) { Modifiers = Public };
        structure.BaseAbstractTypes.Add(contract);

        Assert.Equal(runs, ReceiverDefaults.RunOn(structure, Default("Label", Call(next), value), contract));
    }

    private static MemberModifiers Restricted(Accessibility access)
    {
        return Public with { Accessibility = access };
    }

    private StructType Conformer(bool nested)
    {
        var type = new StructType("Taking", "Probe", new Scope(null), nested ? outer : null, null) { Modifiers = Public };
        type.BaseAbstractTypes.Add(contract);
        return type;
    }

    private Method Declare(MemberType owner, string name, MemberModifiers modifiers, params IMistType[] parameters)
    {
        return new Method(name, integer, [.. parameters.Select(type => new Parameter("value", type))], modifiers) { DeclaringType = owner };
    }

    private Method Default(string name, params Expression[] values)
    {
        return new Method(name, integer, [], Public)
        {
            DeclaringType = contract,
            Body = Block([.. values.Select(value => new ExpressionStatement(value))]),
        };
    }

    private InvocationExpression Call(Method method, Expression? receiver = null, params Expression[] arguments)
    {
        Expression callee = receiver is null
            ? new MethodReferenceExpression(Node(), method)
            : new MemberAccessExpression(Node(), receiver, method.Name, integer, member: new MethodGroupResult([method]));
        return new InvocationExpression(Node(), callee, arguments, integer, method, [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}