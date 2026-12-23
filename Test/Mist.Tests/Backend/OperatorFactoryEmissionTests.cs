using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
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

namespace Mist.Tests.Backend;

/// <summary>
/// Where an operator or a conversion of a generic type finds the factory that builds <c>T</c> (generic-constraints
/// Requirement 6.5): C# gives a static body no instance to read it from.
/// </summary>
[Trait("Tier", "2")]
public sealed class OperatorFactoryEmissionTests
{
    private static readonly MemberModifiers Static = new() { Accessibility = Accessibility.Public, IsStatic = true };

    private readonly GenericDefaultShapes shapes = new();

    [Theory]
    [InlineData("new T()", false, "return a.__construct_T_0();")]
    [InlineData("new T()", true, "return a.__construct_T_0();")]
    [InlineData("new T(7)", false, "return a.__construct_T_1(7);")]
    [InlineData("new T(7)", true, "return a.__construct_T_1(7);")]
    [InlineData("new V<T>()", false, "return new Probe.V<T>(a.__construct_T_0, a.__construct_T_1);")]
    [InlineData("new V<T>()", true, "return new Probe.V<T>(a.__construct_T_0, a.__construct_T_1);")]
    [InlineData("default", false, "return Probe.V<T>.__CreateDefault(a.__construct_T_0, a.__construct_T_1);")]
    [InlineData("default", true, "return Probe.V<T>.__CreateDefault(a.__construct_T_0, a.__construct_T_1);")]
    public void AnOperatorAndAConversionOutOfTheType_BuildThroughTheirOperandsFactory(string built, bool isStruct, string expected)
    {
        var (owner, parameter) = Generic(isStruct);
        var self = Construct(owner, parameter);
        Expression body = built switch
        {
            "new T()" => New(parameter),
            "new T(7)" => New(parameter, HandBuiltModel.Literal(shapes.Integer, 7L)),
            "new V<T>()" => New(self),
            _ => new DefaultExpression(HandBuiltModel.Node(), self),
        };

        var declared = Emit(Negation(owner, body, self));
        var converted = Emit(Conversion(owner, self, shapes.Integer, body));

        Assert.Contains("operator -(Probe.V<T> a)", declared, StringComparison.Ordinal);
        Assert.Contains(expected, declared, StringComparison.Ordinal);
        Assert.Contains("explicit operator int(Probe.V<T> a)", converted, StringComparison.Ordinal);
        Assert.Contains(expected, converted, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOperandThatMayBeAbsent_LeavesTheConstraintToBuild()
    {
        var (owner, parameter) = Generic(isStruct: false);
        var optional = new UnionType([Construct(owner, parameter), new StructType("Void", "Standard", new Scope(null), null, null)]);

        Assert.Contains(
            "return (a?.__construct_T_0 ?? (() => new T()))();",
            Emit(Conversion(owner, optional, shapes.Integer, New(parameter))), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConversionIntoTheType_TakesTheFactoriesOfTheClosingEachUseNames(bool isStruct)
    {
        var (owner, parameter) = Generic(isStruct);
        var self = Construct(owner, parameter);
        var conversion = Conversion(owner, shapes.Integer, self, New(self));
        var pen = shapes.Type("Pen");

        var declared = Emit(conversion);

        Assert.Contains("__Explicit(System.Func<T> __construct_T_0, System.Func<int, T> __construct_T_1, int a)", declared, StringComparison.Ordinal);
        Assert.Contains("return new Probe.V<T>(__construct_T_0, __construct_T_1);", declared, StringComparison.Ordinal);
        Assert.Equal(
            "Probe.V<Pen>.__Explicit(() => new Pen(), (__arg0_0) => new Pen(__arg0_0), 7)",
            BodyEmitter.Render(Converted(conversion, Construct(owner, pen)), new DiagnosticBag()));
    }

    [Fact]
    public void AnOperatorCSharpRefuses_IsPassedTheFactoriesItsMethodTakes()
    {
        var (owner, parameter) = Generic(isStruct: true);
        var closed = Construct(owner, shapes.Integer);
        var operation = Negation(owner, New(parameter), closed);
        var use = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, Local("value", closed), shapes.Integer)
        {
            Operator = operation,
            OperatorClosing = TypeSubstitution.ForParameters([parameter], [shapes.Type("Pen")]),
            ParameterTypes = [closed],
        };

        Assert.Contains(
            "__op_Subtraction(System.Func<T> __construct_T_0, System.Func<int, T> __construct_T_1, Probe.V<int> a)", Emit(operation), StringComparison.Ordinal);
        Assert.EndsWith(
            ".__op_Subtraction(() => new Pen(), (__arg0_0) => new Pen(__arg0_0), value)",
            BodyEmitter.Render(use, new DiagnosticBag()), StringComparison.Ordinal);
    }

    [Fact]
    public void AClosureOfAStructMember_CapturesTheFactoriesItsConversionPasses()
    {
        var (owner, parameter) = Generic(isStruct: true);
        var self = Construct(owner, parameter);
        var conversion = Conversion(owner, shapes.Integer, self, New(self));
        var function = new Method("Made", self, [], Static) { Body = HandBuiltModel.Block(Return(Converted(conversion, self))) };
        var body = HandBuiltModel.Block(new LocalFunctionStatement(function, []));

        Assert.Equal(
            ["__construct_T_0", "__construct_T_1"], ConstructorWitnesses.Names(BodyEmitter.StructFactoryCaptures(body, (StructType)owner)));
    }

    private (ConcreteType Owner, TypeParameter Parameter) Generic(bool isStruct)
    {
        var owner = shapes.Type("V", isStruct);
        var parameter = Parameter(owner);
        parameter.ConstraintsList.Add(new ConstructorConstraint([]));
        parameter.ConstraintsList.Add(new ConstructorConstraint([shapes.Integer]));
        return (owner, parameter);
    }

    private static NewExpression New(IMistType type, params Expression[] arguments)
    {
        return new NewExpression(HandBuiltModel.Node(), type, arguments, null, [], [.. arguments.Select(argument => argument.Type)]);
    }

    private static ReturnStatement Return(Expression value)
    {
        return new ReturnStatement(value, value.Type);
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }

    private static Operator Negation(ConcreteType owner, Expression result, IMistType operand)
    {
        return new Operator(OperatorKind.Minus, result.Type, [new Parameter("a", operand)], Static)
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(Return(result)),
        };
    }

    private static CastOperator Conversion(ConcreteType owner, IMistType from, IMistType to, Expression result)
    {
        return new CastOperator(to, new Parameter("a", from), false, Static)
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(Return(result)),
        };
    }

    private CastExpression Converted(CastOperator conversion, IMistType target)
    {
        return new CastExpression(
            HandBuiltModel.Node(), HandBuiltModel.Literal(shapes.Integer, 7L), target, [new ConversionFunction(conversion, shapes.Integer, target)], target);
    }

    private static string Emit(Method operation)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        if(operation is CastOperator conversion)
        {
            CastOperatorEmitter.Emit(conversion, writer, diagnostics);
        }
        else
        {
            OperatorEmitter.Emit((Operator)operation, writer, diagnostics);
        }

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}