using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.GenericDefaultShapes;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Backend;

/// <summary>
/// Generic-constraints Requirement 6.5 through a static method called by its bare name from a derived type: the hidden
/// values it takes are those of the closing the caller inherits, not of the open type declaring it.
/// </summary>
[Trait("Tier", "2")]
public sealed class InheritedStaticCallFactoryTests
{
    private readonly GenericDefaultShapes shapes = new();

    [Theory]
    [InlineData(false, false, "return Mk(__construct_U_0);")]
    [InlineData(false, true, "return Mk(__default_U);")]
    [InlineData(true, false, "return Mk(__construct_U_0);")]
    [InlineData(true, true, "return Mk(ǀ__default_U);")]
    public void ABareCall_PassesTheCallersOwnHiddenValue(bool isStruct, bool defaulted, string expected)
    {
        var (source, method) = Source(isStruct, defaulted);
        var derived = shapes.Type("D", isStruct);
        derived.BaseType = Construct(source, Constrained(derived, "U", defaulted));

        Assert.Contains(expected, EmitCaller(derived, derived, Call(method)), StringComparison.Ordinal);
    }

    [Fact]
    public void ABareCallFromAClosedDerivedClass_BuildsTheArgumentItInherits()
    {
        var (source, method) = Source(isStruct: false, defaulted: false);
        var derived = shapes.Type("D");
        derived.BaseType = Construct(source, shapes.Type("Pen"));

        Assert.Contains("return Mk(() => new Pen());", EmitCaller(derived, derived, Call(method)), StringComparison.Ordinal);
    }

    [Fact]
    public void ABareCallFromATypeNestedInTheDerivedClass_PassesTheEnclosingHiddenValue()
    {
        var (source, method) = Source(isStruct: false, defaulted: false);
        var derived = shapes.Type("D");
        derived.BaseType = Construct(source, Constrained(derived, "U", defaulted: false));
        var nested = new ClassType("N", "Probe", new Scope(null), derived, DeclarationFragments.At<BodyTypeTypeDeclarationNode>());
        derived.NestedTypes.Add(nested);

        Assert.Contains("return Mk(__construct_U_0);", EmitCaller(derived, nested, Call(method)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "Probe.S<U>.Mk(__construct_U_0)")]
    [InlineData(true, "=> Mk(ǀ__construct_U_0)")]
    public void ABareGroup_NamesTheStaticTheDerivedTypeInherits(bool isStruct, string expected)
    {
        var (source, method) = Source(isStruct, defaulted: false);
        var derived = shapes.Type("D", isStruct);
        derived.BaseType = Construct(source, Constrained(derived, "U", defaulted: false));
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(), null, method, new FunctionType([], shapes.Integer));

        Assert.Contains(expected, EmitCaller(derived, derived, group), StringComparison.Ordinal);
    }

    private (ConcreteType Source, Method Method) Source(bool isStruct, bool defaulted)
    {
        var source = shapes.Type("S", isStruct);
        _ = Constrained(source, "T", defaulted);
        return (source, Declare(source, "Mk", HandBuiltModel.Literal(shapes.Integer, 1L), isStatic: true));
    }

    private static TypeParameter Constrained(ConcreteType owner, string name, bool defaulted)
    {
        var parameter = Parameter(owner, name, defaulted);

        if(!defaulted)
        {
            parameter.ConstraintsList.Add(new ConstructorConstraint([]));
        }

        return parameter;
    }

    private static Method Declare(ConcreteType owner, string name, Expression value, bool isStatic)
    {
        var method = new Method(name, value.Type, [], new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = isStatic })
        {
            DeclaringType = owner,
            Scope = owner.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(value, value.Type)),
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private static InvocationExpression Call(Method method)
    {
        var callee = new MethodReferenceExpression(HandBuiltModel.Node(), method);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [], method.ReturnType, method, []);
    }

    private static string EmitCaller(ConcreteType emitted, ConcreteType caller, Expression value)
    {
        _ = Declare(caller, "I", value, isStatic: false);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var model = new ProgramModelClass();

        TypeEmitter.EmitTypeBody(emitted, ConstraintClosureMap.Build(model, diagnostics), model.VariadicUses, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}