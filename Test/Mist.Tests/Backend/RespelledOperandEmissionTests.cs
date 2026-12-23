using Mist.Backends.CSharpTranspiler.Emitter;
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
public sealed class RespelledOperandEmissionTests
{
    private readonly HandBuiltModel model = new();

    private readonly ClassType tag = HandBuiltModel.Class("Tag<>");

    public RespelledOperandEmissionTests()
    {
        tag.TypeParametersList.Add(new TypeParameter("T", 0, tag.Scope, tag));
    }

    [Theory]
    [InlineData("x", "p", "c + ((Probe.Tag<(int x, int y)>)d)")]
    [InlineData("x", "x", "c + d")]
    public void AnOperandSpellingItsTupleNamesAnotherWay_TakesTheLeftOperandsSpelling(string left, string right, string expected)
    {
        var (first, second) = (Closed(left), Closed(right));

        Assert.Equal(expected, Emit(first, second, [first, first]));
    }

    [Fact]
    public void AnOperandReachingTheOperatorThroughItsBase_TakesTheLeftOperandsSpelling()
    {
        var held = Closed("x");

        Assert.Equal("c + ((Probe.Tag<(int x, int y)>)d)", Emit(held, HandBuiltModel.Class("Sub", Closed("p")), [held, held]));
        Assert.Equal("c + d", Emit(held, HandBuiltModel.Class("Sub", Closed("x")), [held, held]));
    }

    [Fact]
    public void AnOperandOfAnotherConstruction_StaysBare()
    {
        var held = Closed("x");
        var other = model.Interner.GetOrCreateConstructedType(tag, [model.Type("Int32")]);

        Assert.Equal("c + d", Emit(held, other, [held, other]));
    }

    [Theory]
    [InlineData("x", "c + d")]
    [InlineData("p", "c + ((Probe.Tag<(int x, int y)>)d)")]
    [InlineData("a", "c + ((Probe.Tag<(int x, int y)>)d)")]
    public void AParameterNamingItsOwnElements_LeavesTheSpellingToTheOperands(string right, string expected)
    {
        var held = Closed("x");

        Assert.Equal(expected, Emit(held, Closed(right), [held, Closed("a")]));
    }

    [Fact]
    public void AnOperandItsParameterNeedsAsDerived_LendsItsSpellingToTheOther()
    {
        var held = Closed("x");
        var sub = HandBuiltModel.Class("Sub", Closed("p"));

        Assert.Equal("((Probe.Tag<(int p, int q)>)c) + d", Emit(held, sub, [held, sub]));
    }

    [Fact]
    public void AnOperandTypedByAConstrainedParameter_IsSpelledAsItsConstraint()
    {
        var held = Closed("x");

        Assert.Equal("c + ((Probe.Tag<(int x, int y)>)d)", Emit(held, Constrained("p"), [held, held]));
        Assert.Equal("c + d", Emit(held, Constrained("x"), [held, held]));
    }

    private TypeParameter Constrained(string first)
    {
        var parameter = new TypeParameter("U", 0, tag.Scope, tag);
        parameter.ConstraintsList.Add(new TypeConstraint(Closed(first)));

        return parameter;
    }

    private ConstructedType Closed(string first)
    {
        var pair = model.Interner.GetOrCreateTupleType([model.Type("Int32"), model.Type("Int32")]);

        return model.Interner.GetOrCreateConstructedType(tag, [new NamedTupleType(pair, [first, first == "x" ? "y" : first == "a" ? "b" : "q"])]);
    }

    private string Emit(IMistType left, IMistType right, IReadOnlyList<IMistType> parameters)
    {
        var open = model.Interner.GetOrCreateConstructedType(tag, tag.TypeParametersList);
        var plus = new Operator(OperatorKind.Plus, model.Type("String"), [new Parameter("l", open), new Parameter("r", open)],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = tag };
        var sum = new BinaryExpression(HandBuiltModel.Node(), Read("c", left), BinaryOperatorKind.Add, Read("d", right), model.Type("String"))
        {
            Operator = plus,
            ParameterTypes = parameters,
        };

        return BodyEmitter.Render(sum, new DiagnosticBag());
    }

    private static LocalReferenceExpression Read(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }
}