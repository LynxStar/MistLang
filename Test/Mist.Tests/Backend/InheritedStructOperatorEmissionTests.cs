using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class InheritedStructOperatorEmissionTests
{
    private readonly StructType point = HandBuiltModel.Struct("P");

    private readonly StructType derived;

    private readonly StructType grandchild;

    public InheritedStructOperatorEmissionTests()
    {
        derived = HandBuiltModel.Struct("Q");
        derived.BaseType = point;
        grandchild = HandBuiltModel.Struct("R");
        grandchild.BaseType = derived;
    }

    [Fact]
    public void DerivedOperands_AreConvertedToTheBaseOperatorsParameters()
    {
        var plus = Operator(OperatorKind.Plus, point, point);

        Assert.Equal("((P)a) + ((P)b)", Emit(Binary(plus, Read("a", derived), Read("b", grandchild))));
    }

    [Fact]
    public void AnOperandAlreadyOfTheParameterType_StaysBare()
    {
        var plus = Operator(OperatorKind.Plus, point, point);

        Assert.Equal("a + ((P)b)", Emit(Binary(plus, Read("a", point), Read("b", derived))));
        Assert.Equal("a + b", Emit(Binary(plus, Read("a", point), Read("b", point))));
    }

    [Fact]
    public void ADerivedOperandOfAUnaryBaseOperator_IsConverted()
    {
        var minus = Operator(OperatorKind.Minus, point);
        var negation = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, Read("a", derived), point)
        {
            Operator = minus,
            ParameterTypes = [point],
        };

        Assert.Equal("-((P)a)", Emit(negation));
    }

    [Theory]
    [InlineData(false, "return -((Probe.B<int>)this);")]
    [InlineData(true, "return ((string)((Probe.B<int>)(this)));")]
    public void AMethodAbsorbedFromAGenericStruct_KeepsTheOperatorItsStructDeclares(bool converts, string expected)
    {
        var model = new HandBuiltModel();
        var (integer, text) = (model.Type("Int32"), model.Type("String"));
        var source = HandBuiltModel.Struct("B<>");
        var parameter = new TypeParameter("T", 0, source.Scope, source);
        source.TypeParametersList.Add(parameter);
        var open = new ConstructedType(source, [parameter]);
        var absorbing = HandBuiltModel.Struct("D");
        absorbing.BaseType = new ConstructedType(source, [integer]);
        var self = new ThisExpression(HandBuiltModel.Node(), open);
        var modifiers = new MemberModifiers { IsStatic = true };
        Expression use = converts
            ? new CastExpression(HandBuiltModel.Node(), self, text,
                [new ConversionFunction(new CastOperator(text, new Parameter("a", open), isImplicit: false, modifiers) { DeclaringType = source }, open, text)], text)
            : new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, self, text)
            {
                Operator = new Operator(OperatorKind.Minus, text, [new Parameter("a", open)], modifiers) { DeclaringType = source },
                OperatorClosing = TypeSubstitution.ForParameters([parameter], [parameter]),
                ParameterTypes = [open],
            };
        var method = new Method("Self", text, [], default) { DeclaringType = source, Body = HandBuiltModel.Block(new ReturnStatement(use, text)) };
        var writer = new CSharpWriter();

        using(TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([parameter], [integer])))
        {
            BodyEmitter.EmitMethodBody(method, method.Body, writer, new DiagnosticBag(), owner: absorbing);
        }

        Assert.Equal(expected, writer.ToString().Trim());
    }

    private Operator Operator(OperatorKind kind, params StructType[] parameters)
    {
        var declared = new Operator(kind, point, [.. parameters.Select((parameter, i) => new Parameter($"p{i}", parameter))],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = point };
        point.MethodsList.Add(declared);
        return declared;
    }

    private BinaryExpression Binary(Operator declared, Expression left, Expression right)
    {
        return new BinaryExpression(HandBuiltModel.Node(), left, BinaryOperatorKind.Add, right, point)
        {
            Operator = declared,
            ParameterTypes = [point, point],
        };
    }

    private static LocalReferenceExpression Read(string name, StructType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }

    private static string Emit(Expression expression)
    {
        return BodyEmitter.Render(expression, new DiagnosticBag());
    }
}