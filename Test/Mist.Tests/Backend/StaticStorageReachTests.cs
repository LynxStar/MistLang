using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.GenericDefaultShapes;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class StaticStorageReachTests
{
    private readonly GenericDefaultShapes shapes = new();

    private readonly ProgramModelClass model = new();

    private readonly ConcreteType registry;

    private readonly Field shared;

    private readonly ConstructedType named;

    private readonly ConstructedType other;

    public StaticStorageReachTests()
    {
        registry = shapes.Type("Registry");
        _ = Parameter(registry);
        shared = new Field("Shared", shapes.Integer, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = registry };
        named = Construct(registry, shapes.String);
        other = Construct(registry, shapes.Integer);
        Declare(shapes.Type("Program"), isStatic: true, Naming(named));
    }

    [Fact]
    public void OnlyTheClosingABodyNamesIsRead()
    {
        AssertReads(others: false);
    }

    [Fact]
    public void ABaseClosingIsReadThroughTheTypeDerivingFromIt()
    {
        var derived = shapes.Type("Derived");
        derived.BaseType = other;
        Declare(shapes.Type("Caller"), isStatic: true, Naming(derived));

        AssertReads(others: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStaticMethodsOwnReadServesOnlyTheClosingsNamed(bool throughParameters)
    {
        Declare(registry, isStatic: true, Own(throughParameters));

        AssertReads(others: false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInstanceMethodsOwnReadServesEveryClosing(bool throughParameters)
    {
        Declare(registry, isStatic: false, Own(throughParameters));

        AssertReads(others: true);
    }

    [Fact]
    public void AnOperatorsOwnReadServesEveryClosing()
    {
        registry.OperatorsList.Add(new Operator(OperatorKind.Plus, shapes.Integer, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = registry,
            Body = HandBuiltModel.Block(new ExpressionStatement(Own(throughParameters: false))),
        });

        AssertReads(others: true);
    }

    private void AssertReads(bool others)
    {
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.AddRange(shapes.Types.OfType<DeclaredType>());
        model.AddSelfAssembly("Probe").CompilationUnits.Add(unit);
        var reach = StaticStorageReach.Of(model, [registry]);

        Assert.True(reach.Reads(named));
        Assert.Equal(others, reach.Reads(other));
    }

    private Expression Own(bool throughParameters)
    {
        return throughParameters ? Naming(Construct(registry, registry.TypeParametersList[0])) : new FieldReferenceExpression(HandBuiltModel.Node(), shared);
    }

    private static TypeReferenceExpression Naming(IMistType type)
    {
        return new TypeReferenceExpression(HandBuiltModel.Node(), type);
    }

    private void Declare(ConcreteType owner, bool isStatic, Expression read)
    {
        owner.MethodsList.Add(new Method("Run", shapes.Integer, [], new MemberModifiers { IsStatic = isStatic })
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(new ExpressionStatement(read)),
        });
    }
}