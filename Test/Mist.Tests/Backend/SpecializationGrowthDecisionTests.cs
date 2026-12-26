using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class SpecializationGrowthDecisionTests
{
    private readonly HandBuiltModel built = new();
    private readonly ClassType wrapper = HandBuiltModel.Class("Wrap<>");
    private readonly ClassType inner = HandBuiltModel.Class("Inner<>");
    private readonly DiagnosticBag diagnostics = new(PipelineStage.Backend);
    private readonly SpecializationGrowth growth;

    public SpecializationGrowthDecisionTests()
    {
        wrapper.TypeParametersList.Add(new TypeParameter("T", 0, wrapper.Scope, wrapper));
        inner.TypeParametersList.Add(new TypeParameter("U", 0, inner.Scope, inner));
        growth = new SpecializationGrowth(built.Model, diagnostics, new());
    }

    [Fact]
    public void AUseWithSeveralGrowingPositions_ReportsOnceAndStaysUnbounded()
    {
        var grow = Declaration("Grow<,>", Plain("T"), Plain("U"));
        var (t, u) = (grow.TypeParametersList[0], grow.TypeParametersList[1]);
        var unit = Unit(grow, built.Type("Int32"), built.Type("String"));

        Assert.True(Reach(grow, unit, grow, [Wrap(t), Wrap(u)], [Wrap(built.Type("Int32")), Wrap(built.Type("String"))]));

        Assert.Equal(BackendDiagnostics.UnboundedSpecialization.Number, Assert.Single(diagnostics.Admitted).Number);
        Assert.True(growth.Unbounded);
        Assert.True(Reach(grow, unit, grow, [built.Type("Int32"), built.Type("String")], [built.Type("Int32"), built.Type("String")]));
        _ = Assert.Single(diagnostics.Admitted);
    }

    [Fact]
    public void ARefinementOfTheParameter_DoesNotAddDepth()
    {
        var grow = Declaration("Grow<>", Plain("T"));
        var t = grow.TypeParametersList[0];
        var unit = Unit(grow, built.Type("Int32"));

        Assert.False(Reach(grow, unit, grow, [HandBuiltModel.Refined(t)], [HandBuiltModel.Refined(built.Type("Int32"))]));

        Assert.Empty(diagnostics.Admitted);
        Assert.False(growth.Unbounded);
    }

    [Theory]
    [InlineData("enclosing")]
    [InlineData("tuple")]
    [InlineData("named tuple")]
    [InlineData("function parameter")]
    [InlineData("function return")]
    [InlineData("refined constructor")]
    public void AParameterNestedInAConstructorThatSurvivesNormalization_Grows(string shape)
    {
        var grow = Declaration("Grow<>", Plain("T"));
        var t = grow.TypeParametersList[0];
        var unit = Unit(grow, built.Type("Int32"));

        Assert.True(Reach(grow, unit, grow, [Nest(shape, t)], [Nest(shape, built.Type("Int32"))]));

        Assert.Equal(BackendDiagnostics.UnboundedSpecialization.Number, Assert.Single(diagnostics.Admitted).Number);
    }

    [Fact]
    public void ATypeNestedInTheGrowingGenericCarriesItsParameters()
    {
        var grow = Declaration("Grow<>", Plain("T"));
        var nested = new ClassType("Node", "Probe", grow.Scope, grow, null);
        var closed = new ConstructedType(nested, [], new ConstructedType(grow, [built.Type("Int32")]));

        Assert.True(Reach(grow, Unit(grow, built.Type("Int32")), grow, [nested], [closed]));

        Assert.Equal(BackendDiagnostics.UnboundedSpecialization.Number, Assert.Single(diagnostics.Admitted).Number);
    }

    [Fact]
    public void ASpreadRoutesEachElementPastTheElementsBeforeIt()
    {
        var first = Declaration("First<>", OpenPack("Ts"));
        var second = Declaration("Second<>", OpenPack("Ps"));
        var (ts, ps) = (first.TypeParametersList[0], second.TypeParametersList[0]);
        var (integer, a) = (built.Type("Int32"), built.Type("A"));

        Assert.False(Reach(
            first, Unit(first, Pack(a)), second, [Pack(integer, new SpreadType(ts))], [Pack(integer, a)]));
        Assert.True(Reach(
            second, Unit(second, Pack(integer, a)), first, [Pack(Wrap(ps.ElementAt(1)))], [Pack(Wrap(a))]));

        var error = Assert.Single(diagnostics.Admitted);
        Assert.Contains("First<[Wrap<Ps[1]>]>", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSameParameterAtAnotherPackWidth_IsAnotherSlot()
    {
        var grow = Declaration("Grow<,>", Plain("T"), OpenPack("Ts"));
        var t = grow.TypeParametersList[0];
        var (integer, a, b) = (built.Type("Int32"), built.Type("A"), built.Type("B"));
        IReadOnlyList<IMistType> use = [Wrap(t), Pack(a, b)];

        Assert.False(Reach(grow, Unit(grow, integer, Pack(a)), grow, use, [Wrap(integer), Pack(a, b)]));
        Assert.Empty(diagnostics.Admitted);

        Assert.True(Reach(grow, Unit(grow, Wrap(integer), Pack(a, b)), grow, use, [Wrap(Wrap(integer)), Pack(a, b)]));
        _ = Assert.Single(diagnostics.Admitted);
    }

    private bool Reach(
        ClassType owner, TypeSubstitution unit, ClassType declaration, IReadOnlyList<IMistType> arguments, IReadOnlyList<IMistType> closed)
    {
        var state = growth.State(owner, owner.TypeParametersList, unit);
        var sourceStates = owner.TypeParametersList.ToDictionary(parameter => parameter, _ => state);
        return growth.Reaches(declaration, arguments, TypeSubstitution.ForParameters(declaration.TypeParametersList, closed), unit, sourceStates);
    }

    private static TypeSubstitution Unit(ClassType owner, params IMistType[] arguments)
    {
        return TypeSubstitution.ForParameters(owner.TypeParametersList, arguments);
    }

    private ClassType Declaration(string name, params Func<ClassType, int, TypeParameter>[] parameters)
    {
        var type = HandBuiltModel.Class(name);
        type.TypeParametersList.AddRange(parameters.Select((parameter, ordinal) => parameter(type, ordinal)));
        _ = built.Model.RegisterType(type);
        return type;
    }

    private static Func<ClassType, int, TypeParameter> Plain(string name)
    {
        return (owner, ordinal) => new TypeParameter(name, ordinal, owner.Scope, owner);
    }

    private static Func<ClassType, int, TypeParameter> OpenPack(string name)
    {
        return (owner, ordinal) => new TypeParameter(name, ordinal, owner.Scope, owner)
        {
            PackKind = TypePackKind.Unbracketed,
            IsDependent = true,
        };
    }

    private IMistType Nest(string shape, IMistType type)
    {
        var integer = built.Type("Int32");
        return shape switch
        {
            "enclosing" => built.Interner.GetOrCreateConstructedType(inner, [integer], enclosing: Wrap(type)),
            "tuple" => built.Interner.GetOrCreateTupleType([type, integer]),
            "named tuple" => new NamedTupleType(built.Interner.GetOrCreateTupleType([type, integer]), ["x", "y"]),
            "function parameter" => built.Interner.GetOrCreateFunctionType([type], integer),
            "function return" => built.Interner.GetOrCreateFunctionType([], type),
            "refined constructor" => HandBuiltModel.Refined(Wrap(type)),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
    }

    private IMistType Pack(params IMistType[] elements)
    {
        return built.Interner.LiftPack(built.Type("Type"), new TypePackValue(elements));
    }

    private ConstructedType Wrap(IMistType type)
    {
        return built.Interner.GetOrCreateConstructedType(wrapper, [type]);
    }
}