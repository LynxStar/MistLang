using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Storm.Runtime;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class DerivedConformanceDemandTests
{
    private readonly CloneFragments fragments = new();
    private readonly SyntaxNode node = HandBuiltModel.Node();
    private readonly StructType integer = new("Int32", "Standard", new Scope(null), null, null);

    [Theory]
    [InlineData("argument")]
    [InlineData("optional")]
    [InlineData("tuple")]
    [InlineData("operand")]
    [InlineData("compound")]
    [InlineData("cast")]
    [InlineData("as")]
    [InlineData("test")]
    public void AValueReachingItsOwnClosingNeedsTheConformance(string site)
    {
        var point = HandBuiltModel.Struct("Point");
        var other = HandBuiltModel.Struct("Other");
        var closing = Closing(point);
        var value = Value("value", point);
        using var demand = Demand(Site(site, value, closing), point, other);

        Assert.True(DerivedCloneEmitter.IsEmitted(point));
        Assert.False(DerivedCloneEmitter.IsEmitted(other));
    }

    [Fact]
    public void AGenericTypeAndASubclassReachTheClosingOfTheTypeThatDerivesIt()
    {
        var box = HandBuiltModel.Class("Box");
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        var closed = new ConstructedType(box, [integer]);
        var animal = HandBuiltModel.Class("Animal");
        var dog = HandBuiltModel.Class("Dog", animal);
        using var demand = Demand(
            [.. Site("argument", Value("box", closed), Closing(closed)), .. Site("argument", Value("dog", dog), Closing(animal))], box, animal, dog);

        Assert.True(DerivedCloneEmitter.IsEmitted(box));
        Assert.True(DerivedCloneEmitter.IsEmitted(animal));
        Assert.True(DerivedCloneEmitter.IsEmitted(dog));
    }

    [Fact]
    public void AValueAlreadyHeldAsTheClosingOrConvertedToAnotherTypeNeedsNothing()
    {
        var point = HandBuiltModel.Class("Point");
        var shape = new AbstractType("Shape", "Probe", new Scope(null), null, null);
        point.BaseAbstractTypes.Add(shape);
        using var demand = Demand(
            [.. Site("argument", Value("held", Closing(point)), Closing(point)), .. Site("argument", Value("point", point), shape)], point);

        Assert.False(DerivedCloneEmitter.IsEmitted(point));
    }

    [Fact]
    public void AClosingOfAnotherTypeTheSourceDeclaresDoesNotReachThatTypesClone()
    {
        var target = HandBuiltModel.Class("Target");
        var maker = HandBuiltModel.Class("Maker");
        maker.BaseAbstractTypes.Add(Closing(target));
        using var demand = Demand(Site("argument", Value("maker", maker), Closing(target)), target);

        Assert.False(DerivedCloneEmitter.IsEmitted(target));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADeclaredAbstractThatExtendsTheClosingNeedsTheConformance(bool onItself)
    {
        var part = new AbstractType("Part", "Probe", new Scope(null), null, null);
        var parameter = new TypeParameter("T", 0, part.Scope, part);
        part.TypeParametersList.Add(parameter);
        part.BaseAbstractTypes.Add(Closing(parameter));
        var wheel = HandBuiltModel.Class("Wheel");
        wheel.BaseAbstractTypes.Add(new ConstructedType(part, [onItself ? wheel : integer]));
        using var demand = Demand([], wheel);

        Assert.Equal(onItself, DerivedCloneEmitter.IsEmitted(wheel));
    }

    [Fact]
    public void AStoredInitializerReachingTheClosingNeedsTheConformance()
    {
        var point = HandBuiltModel.Class("Point");
        var holder = HandBuiltModel.Class("Holder");
        holder.FieldsList.Add(new Field("Held", Closing(point), OwnershipKind.Unrestricted, CloneFragments.Public) { DeclaringType = holder, Initializer = Value("value", point) });
        using var demand = Demand([], [point], holder);

        Assert.True(DerivedCloneEmitter.IsEmitted(point));
    }

    private Statement[] Site(string site, Expression value, IMistType closing)
    {
        var none = fragments.Model.Type("Void");
        Expression expression = site switch
        {
            "argument" => Call(value, closing),
            "optional" => Call(value, new UnionType([closing, none])),
            "tuple" => Call(Value("pair", new TupleType([value.Type, integer])), new TupleType([closing, integer])),
            "operand" => new BinaryExpression(node, Value("left", integer), BinaryOperatorKind.Add, value, integer) { ParameterTypes = [integer, closing] },
            "compound" => new CompoundAssignmentExpression(node, Value("left", integer), BinaryOperatorKind.Add, value, integer, null, IncrementForm.None) { ParameterTypes = [integer, closing] },
            "cast" => new CastExpression(node, value, closing, [], closing),
            "as" => new AsExpression(node, value, closing, AsConversionKind.Widening, null, closing),
            "test" => new IsPatternExpression(node, value, new TypeTestPattern(node, closing, null), integer),
            _ => throw new ArgumentOutOfRangeException(nameof(site)),
        };
        return [new ExpressionStatement(expression)];
    }

    private InvocationExpression Call(Expression argument, IMistType target)
    {
        return new InvocationExpression(node, Value("take", integer), [argument], integer, null, [target]);
    }

    private LocalReferenceExpression Value(string name, IMistType type)
    {
        return new LocalReferenceExpression(node, new LocalVariable(name, type));
    }

    private ConstructedType Closing(IMistType self)
    {
        return fragments.ClonableOf(self);
    }

    private IDisposable Demand(Statement[] body, params ConcreteType[] deriving)
    {
        return Demand(body, deriving, []);
    }

    private IDisposable Demand(Statement[] body, ConcreteType[] deriving, params ConcreteType[] declared)
    {
        var model = fragments.Model.Model;
        _ = model.RegisterType(fragments.Clonable);
        foreach(var type in deriving)
        {
            IMistType itself = type.TypeParametersList.Count == 0 ? type : new ConstructedType(type, type.TypeParametersList);
            type.DerivedClone = new Method("Clone", itself, [], CloneFragments.Public) { DeclaringType = type, IsDerivedClone = true };
            var conformance = Closing(itself);
            type.DerivedCloneConformance = conformance;
            type.BaseAbstractTypes.Add(conformance);
        }

        var unit = new CompilationUnit
        {
            SourcePath = "hand-built.mist",
            HasTopLevelStatements = true,
            TopLevelMethod = new Method("Run", fragments.Model.Type("Void"), [], CloneFragments.Public) { Body = new Block(new BlockNode()) { Statements = body } },
        };
        unit.Types.AddRange([.. deriving, .. declared]);
        model.AddSelfAssembly("Probe").CompilationUnits.Add(unit);
        model.Clones = new CloneDerivation([.. deriving, .. declared]);
        return CloneDemand.Enter(model, _ => null);
    }
}