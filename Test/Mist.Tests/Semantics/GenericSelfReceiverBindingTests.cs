using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class GenericSelfReceiverBindingTests
{
    private readonly BindingFragments binding = new();

    private ClassType Integer => binding.Built.Type("Int32");

    [Theory]
    [InlineData("new R<V, K>().Many([v], [k])", "V[1], K[1]")]
    [InlineData("new R<K[], V>().Many([[k, k]], [v])", "K[][1], V[1]")]
    [InlineData("R<V, K>.Apply(x => k, v)", "func<V, K>, V")]
    [InlineData("R<K[], V>.Apply(Last, [k])", "func<K[], V>, K[1]")]
    [InlineData("R<K[], V>.Pick([k], \"a\")", "K[1], string")]
    public void AnArgumentOfACallOnAClosingOverTheBodysOwnParametersIsBoundToEachParameterClosedOnce(string call, string expected)
    {
        var array = binding.Built.Type("Array<,>");
        _ = CallFragments.Parameter(array, "Element");
        array.TypeParametersList.Add(new TypeParameter("Length", 1, array.Scope, array) { IsDependent = true, Domain = Integer });
        binding.Register(array);
        var owner = NewClass("R<,>");
        var k = CallFragments.Parameter(owner, "K");
        var v = CallFragments.Parameter(owner, "V");
        var resolver = binding.Builder.Resolver;
        var kArray = resolver.ConstructArray(k, null);
        var function = binding.Built.Interner.GetOrCreateFunctionType([k], v);
        _ = StaticMethod(owner, "Apply", Integer, function, k);
        _ = StaticMethod(owner, "Pick", Integer, k, Integer);
        _ = StaticMethod(owner, "Pick", Integer, k, binding.Built.Type("String"));
        _ = StaticMethod(owner, "Last", v, kArray);
        _ = BindingFragments.Member(owner, "Many", Integer, kArray, resolver.ConstructArray(v, null));
        var scope = new MethodScope(owner.Scope) { IsStatic = true };
        var reach = new Method("Reach", Integer, [new Parameter("k", k), new Parameter("v", v)],
            DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = owner,
            Scope = scope,
            Body = new Block(ParsedSyntax.Block($"{{ return {call}; }}")),
        };

        var body = BindBody(reach);
        var invocation = Assert.IsType<InvocationExpression>(Assert.IsType<ReturnStatement>(Assert.Single(body.Statements)).Value);

        Assert.Empty(binding.Errors());
        Assert.Equal(expected, string.Join(", ", invocation.Arguments.Select(argument => TypeDisplay.Mist(argument.Type))));
    }

    [Fact]
    public void ThisInAPackOwnerIsItsSymbolicConstruction()
    {
        var bundle = NewClass("Bundle<>");
        var domain = binding.Built.Type("TypeArray");
        var pack = new TypeParameter("Ts", 0, bundle.Scope, bundle) { PackKind = TypePackKind.Unbracketed, Domain = domain };
        bundle.TypeParametersList.Add(pack);
        var written = Close(bundle, binding.Built.Interner.LiftPack(domain, new TypePackValue([new SpreadType(pack)])));
        _ = StaticMethod(bundle, "Same", written, written);

        var call = Assert.IsType<InvocationExpression>(BindPostfix(bundle, "Same(this)"));

        Assert.Empty(binding.Errors());
        Assert.Same(Assert.Single(call.ParameterTypes!), Assert.IsType<ThisExpression>(Assert.Single(call.Arguments)).Type);
        Assert.Equal("Probe.Bundle<[Ts...]>", Assert.Single(call.Arguments).Type.FullyQualifiedName);
    }

    [Fact]
    public void ThisInANonGenericNestedTypeIsItsDefinition()
    {
        var outer = NewClass("Outer<>");
        _ = CallFragments.Parameter(outer, "T");
        var plain = new ClassType("Plain", "Probe", outer.Scope, outer, null);
        outer.NestedTypes.Add(plain);

        Assert.Same(plain, Assert.IsType<ThisExpression>(BindPostfix(plain, "this")).Type);
        Assert.Empty(binding.Errors());
    }

    [Fact]
    public void ThisInADeriverReachesAnInheritedMethodThroughItsConstructedBase()
    {
        var parent = NewClass("Base<>");
        var t = CallFragments.Parameter(parent, "T");
        var openBase = Close(parent, t);
        var same = StaticMethod(parent, "Same", openBase, openBase);
        var child = NewClass("Child<>");
        var childT = CallFragments.Parameter(child, "T");
        child.BaseType = Close(parent, binding.Built.Interner.GetOrCreateTupleType([childT, Integer]));

        var call = Assert.IsType<InvocationExpression>(BindPostfix(child, "Same(this)"));

        Assert.Empty(binding.Errors());
        Assert.Same(same, call.Method);
        Assert.Equal("Probe.Base<(T, Int32)>", Assert.Single(call.ParameterTypes!).FullyQualifiedName);
        Assert.Equal("Probe.Child<T>", Assert.Single(call.Arguments).Type.FullyQualifiedName);
    }

    [Fact]
    public void ThisInAGenericStructIsItsStructConstruction()
    {
        var pair = new StructType("Pair<>", "Probe", binding.Types, null, null);
        _ = CallFragments.Parameter(pair, "T");

        var self = Assert.IsType<ConstructedType>(Assert.IsType<ThisExpression>(BindPostfix(pair, "this")).Type);

        Assert.Empty(binding.Errors());
        Assert.Same(pair, self.Definition);
    }

    [Fact]
    public void ThisInAnAbstractDefaultBodyInfersThroughItsOwnConstruction()
    {
        var holder = new AbstractType("Holder<>", "Probe", binding.Types, null, null);
        var item = CallFragments.Parameter(holder, "T");
        binding.Register(holder);
        _ = BindingFragments.Member(holder, "Item", item);
        var holders = NewClass("Holders");
        var same = CallFragments.Generic(holders, "Same", isStatic: true, ["T"],
            arguments => Close(holder, arguments), arguments => [Close(holder, arguments)]);
        var through = InstanceMethod(holder, "Through", item, "{ return Holders.Same(this).Item(); }");

        var body = BindBody(through);
        var call = BodyWalker.DescendantsAndSelf(body).OfType<InvocationExpression>().Single(call => call.Method?.Name == "Same");

        Assert.Empty(binding.Errors());
        Assert.Same(same, call.Method);
        Assert.Equal("Probe.Holder<T>", Assert.IsType<ThisExpression>(Assert.Single(call.Arguments)).Type.FullyQualifiedName);
        Assert.Equal("Probe.Holder<T>", Assert.Single(call.ParameterTypes!).FullyQualifiedName);
    }

    [Theory]
    [InlineData("{ return this.Same(); }")]
    [InlineData("{ return Same(); }")]
    [InlineData("{ func<int> run = () => this.Same(); return run(); }")]
    public void ACallMeetsASiblingsConditionThroughTheConditionOfItsOwnMember(string bodyText)
    {
        var (required, caller) = ConditionedCall(Integer, "Same", TypeParameterConstraintKind.Struct, bodyText);

        var body = BindBody(caller);
        var call = BodyWalker.DescendantsAndSelf(body).OfType<InvocationExpression>().Single(call => call.Method?.Name == "Same");

        Assert.Empty(binding.Errors());
        Assert.Same(required, call.Method);
    }

    [Theory]
    [InlineData("{ return this.Same; }")]
    [InlineData("{ return Same; }")]
    public void AMethodGroupMeetsASiblingsConditionThroughTheConditionOfItsOwnMember(string bodyText)
    {
        var function = binding.Built.Interner.GetOrCreateFunctionType([], Integer);
        var (required, caller) = ConditionedCall(function, "Same", TypeParameterConstraintKind.Struct, bodyText);

        var body = BindBody(caller);
        var returned = Assert.IsType<ReturnStatement>(Assert.Single(body.Statements));

        Assert.Empty(binding.Errors());
        Assert.Same(required, Assert.IsType<FunctionReferenceExpression>(returned.Value).Method);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(TypeParameterConstraintKind.Class)]
    public void ACallerThatDoesNotPromiseASiblingsConditionIsRefused(TypeParameterConstraintKind? condition)
    {
        var (_, caller) = ConditionedCall(binding.Built.Type("Void"), "Two", condition, "{ this.Two(); }");

        _ = BindBody(caller);

        _ = Assert.Single(binding.Errors(ProgramModelDiagnostics.UnresolvableOverload.Number.Value));
    }

    private (Method Required, Method Caller) ConditionedCall(IMistType result, string memberName, TypeParameterConstraintKind? callerCondition, string body)
    {
        MemberType owner = memberName == "Same"
            ? new AbstractType("Conditioned<>", "Probe", binding.Types, null, null)
            : NewClass("Loose<>");
        var t = CallFragments.Parameter(owner, "T");
        var required = memberName == "Same"
            ? InstanceMethod(owner, "Same", Integer, "{ return 1; }")
            : InstanceMethod(owner, "Two", result, "{ }");
        var caller = InstanceMethod(owner, "Caller", result, body);
        AddCondition(required, t, TypeParameterConstraintKind.Struct);
        AddCondition(caller, t, callerCondition);
        return (required, caller);
    }

    private static void AddCondition(Method member, TypeParameter target, TypeParameterConstraintKind? kind)
    {
        if(kind is { } keyword)
        {
            var scope = Assert.IsType<MethodScope>(member.Scope);
            var assumption = new TypeParameter(target.Name, target.Ordinal, scope, member.DeclaringType) { EnclosingParameter = target };
            assumption.ConstraintsList.Add(new KeywordConstraint(keyword));
            scope.DeclareType(assumption.Name, assumption);
            scope.Conditions.Add(assumption);
            member.EnclosingConditions.Add(assumption);
        }
    }

    private ClassType NewClass(string name)
    {
        var type = new ClassType(name, "Probe", binding.Types, null, null);
        binding.Register(type);
        return type;
    }

    private static Method InstanceMethod(MemberType owner, string name, IMistType result, string body)
    {
        var method = new Method(name, result, [], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope),
            DeclarationNode = ParsedSyntax.Parse($"{TypeDisplay.Mist(result)} {name}() {body}", MistParser.WithPositions.ParseMethodDeclaration),
            Body = new Block(ParsedSyntax.Block(body)),
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private static Method StaticMethod(MemberType owner, string name, IMistType result, params IMistType[] parameters)
    {
        var members = parameters.Select((type, index) => new Parameter($"p{index}", type)).ToList();
        var method = new Method(name, result, members, DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope) { IsStatic = true },
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private ConstructedType Close(MemberType owner, params IMistType[] arguments)
    {
        return binding.Built.Interner.GetOrCreateConstructedType(owner, arguments);
    }

    private Expression BindPostfix(MemberType owner, string text)
    {
        var scope = new BodyScope(new MethodScope(owner.Scope));
        return PostfixBinder.BindPostfix(ParsedSyntax.Postfix(text),
            new BindingContext(scope, null), binding.Builder);
    }

    private Block BindBody(Method method)
    {
        BodyBinder.BindDelegate(method, binding.Builder);
        return method.Body!;
    }
}