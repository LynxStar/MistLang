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
/// Where an operator or a conversion of a generic type finds the factory that builds <c>T</c> or the witness of its
/// default (generic-constraints Requirement 6.5): C# gives a static body no instance to read either from.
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConversionThatBuildsNothing_AsksNothingOfAStaticInitializer(bool isStruct)
    {
        var (owner, parameter) = Generic(isStruct);
        var self = Construct(owner, parameter);
        var conversion = Conversion(owner, shapes.Integer, self, Local("kept", self));
        var holder = shapes.Type("G");
        var field = new Field("Held", Construct(owner, Constructed(holder)), OwnershipKind.Unrestricted, Static)
        {
            DeclaringType = holder,
            Initializer = Converted(conversion, Construct(owner, holder.TypeParametersList[0])),
        };
        var writer = new CSharpWriter();

        FieldEmitter.Emit(field, inReadonlyType: false, writer, new DiagnosticBag());

        Assert.Contains("explicit operator Probe.V<T>(int a)", Emit(conversion), StringComparison.Ordinal);
        Assert.Contains("Held = ((Probe.V<T>)(7));", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AConversionThatBuildsNothing_AsksNothingOfAnAbsorbedStaticMethod()
    {
        var (owner, parameter) = Generic(isStruct: false);
        var source = new AbstractType("Src", "Probe", new Scope(null), null, null);
        var conversion = Conversion(owner, source, Construct(owner, parameter), Local("kept", Construct(owner, parameter)));
        var (absorbed, absorbing) = (Constructed(shapes.Type("S", isStruct: true)), Constructed(shapes.Type("D", isStruct: true), "U"));
        using var restated = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([absorbed], [absorbing]));

        Assert.Contains("__Explicit(Src a)", Emit(conversion), StringComparison.Ordinal);
        Assert.Equal("Probe.V<U>.__Explicit(7)", BodyEmitter.Render(Converted(conversion, Construct(owner, absorbed)), new DiagnosticBag()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConversionThroughOthers_TakesFactoriesOnlyWhenOneOfThemBuilds(bool builds)
    {
        var (owner, parameter) = Generic(isStruct: false);
        var self = Construct(owner, parameter);
        var body = HandBuiltModel.Block();
        var first = Conversion(owner, shapes.Integer, self, body);
        var second = Conversion(owner, shapes.String, self, HandBuiltModel.Block(Return(Converted(first, self)), Return(builds ? New(self) : Local("kept", self))));
        body.Statements = [Return(Converted(first, self)), Return(Converted(second, self))];

        foreach(var conversion in new[] { first, second })
        {
            Assert.Equal(builds, Emit(conversion).Contains("__Explicit(System.Func<T> __construct_T_0", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void AStaticInitializer_CallsTheMethodAConversionThatBuildsIsDeclaredAs()
    {
        var (owner, parameter) = Generic(isStruct: false);
        var conversion = Conversion(owner, shapes.Integer, Construct(owner, parameter), New(Construct(owner, parameter)));
        using var initializer = ConstructorWitnesses.NativeScope();

        Assert.Equal(
            "Probe.V<Pen>.__Explicit(() => new Pen(), (__arg0_0) => new Pen(__arg0_0), 7)",
            BodyEmitter.Render(Converted(conversion, Construct(owner, shapes.Type("Pen"))), new DiagnosticBag()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOperatorAndAConversionOutOfTheType_ReadTheDefaultFromTheirOperand(bool isStruct)
    {
        var (owner, parameter) = Defaulted(isStruct);
        var self = Construct(owner, parameter);

        Assert.Contains("return a.__default_T();", Emit(Negation(owner, Default(parameter), self)), StringComparison.Ordinal);
        Assert.Contains("return Probe.V<T>.__CreateDefault(a.__default_T);", Emit(Conversion(owner, self, shapes.Integer, Default(self))), StringComparison.Ordinal);
    }

    [Fact]
    public void AnOperandThatMayBeAbsent_LeavesTheClrDefaultToAnswer()
    {
        var (owner, parameter) = Defaulted(isStruct: false);
        var optional = new UnionType([Construct(owner, parameter), new StructType("Void", "Standard", new Scope(null), null, null)]);

        Assert.Contains(
            "return (a?.__default_T ?? (() => default(T) ?? throw ",
            Emit(Conversion(owner, optional, shapes.Integer, Default(parameter))), StringComparison.Ordinal);
    }

    [Fact]
    public void AnOperatorCSharpRefuses_IsPassedTheDefaultItsMethodTakes()
    {
        var (owner, parameter) = Defaulted(isStruct: true);
        var closed = Construct(owner, shapes.Integer);
        var operation = Negation(owner, Default(parameter), closed);
        var use = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, Local("value", closed), shapes.Integer)
        {
            Operator = operation,
            OperatorClosing = TypeSubstitution.ForParameters([parameter], [shapes.String]),
            ParameterTypes = [closed],
        };

        Assert.Contains("__op_Subtraction(System.Func<T> __default_T, Probe.V<int> a)", Emit(operation), StringComparison.Ordinal);
        Assert.EndsWith(".__op_Subtraction(() => \"\", value)", BodyEmitter.Render(use, new DiagnosticBag()), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AConversionIntoTheType_TakesTheDefaultOnlyWhenItsBodyReadsOne(bool reads)
    {
        var (owner, parameter) = Defaulted(isStruct: false);
        var self = Construct(owner, parameter);
        var plain = shapes.Type("Plain");
        _ = Parameter(plain);
        var conversion = Conversion(owner, shapes.Integer, self, HandBuiltModel.Block(
            new ExpressionStatement(Default(reads ? parameter : Construct(plain, parameter))), Return(Local("kept", self))));

        Assert.Equal(reads, Emit(conversion).Contains("__Explicit(System.Func<T> __default_T, int a)", StringComparison.Ordinal));
        Assert.Equal(
            reads ? "Probe.V<string>.__Explicit(() => \"\", 7)" : "((Probe.V<string>)(7))",
            BodyEmitter.Render(Converted(conversion, Construct(owner, shapes.String)), new DiagnosticBag()));
    }

    [Fact]
    public void AConversionThroughOneThatReadsTheDefault_TakesItToPassItOn()
    {
        var (owner, parameter) = Defaulted(isStruct: false);
        var self = Construct(owner, parameter);
        var reading = Conversion(owner, shapes.Integer, self, Default(self));
        var through = Conversion(owner, shapes.String, self, Converted(reading, self));

        Assert.Contains("__Explicit(System.Func<T> __default_T, string a)", Emit(through), StringComparison.Ordinal);
        Assert.Contains("return Probe.V<T>.__Explicit(__default_T, 7);", Emit(through), StringComparison.Ordinal);
    }

    private (ConcreteType Owner, TypeParameter Parameter) Defaulted(bool isStruct)
    {
        var owner = shapes.Type("V", isStruct);
        return (owner, Parameter(owner, defaultConstrained: true));
    }

    private static DefaultExpression Default(IMistType type)
    {
        return new DefaultExpression(HandBuiltModel.Node(), type);
    }

    private TypeParameter Constructed(ConcreteType owner, string name = "T")
    {
        var parameter = Parameter(owner, name);
        parameter.ConstraintsList.Add(new ConstructorConstraint([]));
        parameter.ConstraintsList.Add(new ConstructorConstraint([shapes.Integer]));
        return parameter;
    }

    private (ConcreteType Owner, TypeParameter Parameter) Generic(bool isStruct)
    {
        var owner = shapes.Type("V", isStruct);
        return (owner, Constructed(owner));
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
        return Conversion(owner, from, to, HandBuiltModel.Block(Return(result)));
    }

    private static CastOperator Conversion(ConcreteType owner, IMistType from, IMistType to, Block body)
    {
        return new CastOperator(to, new Parameter("a", from), false, Static)
        {
            DeclaringType = owner,
            Body = body,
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