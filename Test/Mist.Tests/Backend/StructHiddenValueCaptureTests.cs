using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.GenericDefaultShapes;

namespace Mist.Tests.Backend;

/// <summary>
/// Generic-constraints Requirement 6.5: a struct member hands a product's factory over in a lambda, which C# lets
/// read the struct's own hidden fields only through a copy.
/// </summary>
[Trait("Tier", "2")]
public sealed class StructHiddenValueCaptureTests
{
    private readonly GenericDefaultShapes shapes = new();

    [Theory]
    [InlineData("default", "Probe.Maker<Probe.Kept<T>>.__CreateDefault(() => new Probe.Kept<T>(ǀ__construct_T_0))")]
    [InlineData("new", "new Probe.Maker<Probe.Kept<T>>(() => new Probe.Kept<T>(ǀ__construct_T_0))")]
    [InlineData("call", "Make<Probe.Kept<T>>(() => new Probe.Kept<T>(ǀ__construct_T_0))")]
    [InlineData("method group", "Make<T>(ǀ__construct_T_0)")]
    [InlineData("defaulted call", "Make<Probe.Kept<T>>(() => Probe.Kept<T>.__CreateDefault(ǀ__construct_T_0))")]
    [InlineData("defaulted method group", "Make<Probe.Kept<T>>(() => Probe.Kept<T>.__CreateDefault(ǀ__construct_T_0))")]
    public void AFactoryReadInsideAWrittenLambda_IsCopiedOutOfTheStruct(string form, string expected)
    {
        var (owner, parameter) = Constructed("Owner");
        var kept = Construct(Constructed("Kept", isStruct: false).Owner, parameter);
        var maker = Constructed("Maker").Owner;
        var emitted = Emit(owner, form switch
        {
            "default" => new DefaultExpression(HandBuiltModel.Node(), Construct(maker, kept)),
            "new" => New(Construct(maker, kept)),
            "call" => Call(new ConstructorConstraint([]), kept),
            "defaulted call" => Call(new KeywordConstraint(TypeParameterConstraintKind.Default), kept),
            "defaulted method group" => Group(new KeywordConstraint(TypeParameterConstraintKind.Default), kept),
            _ => Group(new ConstructorConstraint([]), parameter),
        });

        Assert.Contains("var ǀ__construct_T_0 = this.__construct_T_0;", emitted, StringComparison.Ordinal);
        Assert.Contains(expected, emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("default", "Probe.Maker<Probe.Kept<T>>.__CreateDefault(() => new Probe.Kept<T>(ǀ__default_T))")]
    [InlineData("nested default", "Probe.Kept<Probe.Kept<T>>.__CreateDefault(() => Probe.Kept<T>.__CreateDefault(ǀ__default_T))")]
    [InlineData("call", "Make<T>(() => ǀ__default_T())")]
    public void ADefaultWitnessReadInsideAWrittenLambda_IsCopiedOutOfTheStruct(string form, string expected)
    {
        var (owner, parameter) = Defaulted("Owner");
        var kept = Defaulted("Kept", isStruct: false).Owner;
        var emitted = Emit(owner, form switch
        {
            "default" => new DefaultExpression(HandBuiltModel.Node(), Construct(Constructed("Maker").Owner, Construct(kept, parameter))),
            "nested default" => new DefaultExpression(HandBuiltModel.Node(), Construct(kept, Construct(kept, parameter))),
            _ => Call(new KeywordConstraint(TypeParameterConstraintKind.Default), parameter),
        });

        Assert.Contains("var ǀ__default_T = this.__default_T;", emitted, StringComparison.Ordinal);
        Assert.Contains(expected, emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AValuePassedAsItIs_IsReadFromTheStruct(bool constructed)
    {
        var (owner, parameter) = constructed ? Constructed("Owner") : Defaulted("Owner");
        var other = constructed ? Constructed("Other").Owner : Defaulted("Other").Owner;

        var emitted = Emit(owner, new DefaultExpression(HandBuiltModel.Node(), Construct(other, parameter)));

        Assert.DoesNotContain("ǀ", emitted, StringComparison.Ordinal);
        Assert.Contains(constructed ? "__CreateDefault(__construct_T_0)" : "__CreateDefault(__default_T)", emitted, StringComparison.Ordinal);
    }

    private (ConcreteType Owner, TypeParameter Parameter) Constructed(string name, bool isStruct = true)
    {
        var owner = shapes.Type(name, isStruct);
        var parameter = Parameter(owner);
        parameter.ConstraintsList.Add(new ConstructorConstraint([]));
        return (owner, parameter);
    }

    private (ConcreteType Owner, TypeParameter Parameter) Defaulted(string name, bool isStruct = true)
    {
        var owner = shapes.Type(name, isStruct);
        return (owner, Parameter(owner, defaultConstrained: true));
    }

    private static NewExpression New(IMistType type)
    {
        return new NewExpression(HandBuiltModel.Node(), type, [], null, [], []);
    }

    private Method Generic(TypeParameterConstraint constraint)
    {
        var declaring = shapes.Type("Factory");
        var method = new Method("Make", shapes.Integer, [], new MemberModifiers { IsStatic = true }) { DeclaringType = declaring };
        var made = new TypeParameter("U", 0, declaring.Scope, declaring) { DeclaringMethod = method };
        made.ConstraintsList.Add(constraint);
        method.TypeParametersList.Add(made);
        return method;
    }

    private InvocationExpression Call(TypeParameterConstraint constraint, IMistType argument)
    {
        var method = Generic(constraint);
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method, [argument]), [], shapes.Integer, method, null);
    }

    private FunctionReferenceExpression Group(TypeParameterConstraint constraint, IMistType argument)
    {
        return new FunctionReferenceExpression(HandBuiltModel.Node(), null, Generic(constraint), new FunctionType([], shapes.Integer)) { TypeArguments = [argument] };
    }

    private static string Emit(ConcreteType owner, Expression result)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var body = HandBuiltModel.Block(new ReturnStatement(result, result.Type));
        var method = new Method("Go", result.Type, [], new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = owner, Body = body };

        BodyEmitter.EmitMethodBody(method, body, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}