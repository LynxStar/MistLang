using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class DistinctNamesTests : IDisposable
{
    private readonly HandBuiltModel built = new();

    private readonly ClassType sign = HandBuiltModel.Class("Sign<>");

    private readonly ClassType box = HandBuiltModel.Class("Box<>");

    private readonly IDisposable names = DistinctNames.Enter();

    public void Dispose()
    {
        names.Dispose();
    }

    [Theory]
    [InlineData("character")]
    [InlineData("namespace")]
    [InlineData("argument")]
    [InlineData("tuple")]
    [InlineData("function")]
    [InlineData("pack")]
    [InlineData("anonymous")]
    [InlineData("refinement")]
    public void ClosingsThatReadAlikeAreNamedApart(string shape)
    {
        var (first, second) = shape switch
        {
            "character" => (Closed(sign, Value('+')), Closed(sign, Value('-'))),
            "namespace" => (In("A_B", "C"), In("A", "B_C")),
            _ => (Holding(shape, In("X", "C")), Holding(shape, In("Y", "C"))),
        };

        var kept = UnionSpecialization.Name("Keep", [first]);
        var apart = UnionSpecialization.Name("Keep", [second]);

        Assert.Equal($"Keep__{DistinctNames.Letters(first.FullyQualifiedName)}", kept);
        Assert.Equal($"{kept}ǀ2", apart);
        Assert.Equal((kept, apart), (UnionSpecialization.Name("Keep", [first]), UnionSpecialization.Name("Keep", [second])));
    }

    [Fact]
    public void OneArgumentAndTwoThatReadAlikeAreNamedApart()
    {
        Assert.NotEqual(
            UnionSpecialization.Name("Keep", [In("", "A__B")]),
            UnionSpecialization.Name("Keep", [In("", "A"), In("", "B")]));
    }

    [Fact]
    public void OneClosingBuiltTwiceHasOneName()
    {
        var item = In("X", "C");

        Assert.Equal(
            UnionSpecialization.Name("Keep", [Closed(box, new TupleType([item, Value(5L)]))]),
            UnionSpecialization.Name("Keep", [Closed(box, new TupleType([item, new LiftedType(built.Type("Int64"), 5L)]))]));
    }

    [Fact]
    public void AnOrdinalNeverTakesANameThatIsHeld()
    {
        _ = DistinctNames.Of("Keepǀ2", "held");
        _ = DistinctNames.Of("Keep", "first");

        Assert.Equal("Keepǀ3", DistinctNames.Of("Keep", "second"));
    }

    [Fact]
    public void AProgramDoesNotReadTheNamesOfAnother()
    {
        _ = DistinctNames.Of("Keep", "first");

        using(DistinctNames.Enter())
        {
            Assert.Equal("Keep", DistinctNames.Of("Keep", "second"));
        }

        Assert.Equal("Keepǀ2", DistinctNames.Of("Keep", "second"));
    }

    [Fact]
    public void EveryRoutineThatNamesAClosingNamesItApart()
    {
        var (first, second) = (Closed(box, In("X", "C")), Closed(box, In("Y", "C")));

        Assert.NotEqual(AccessorHolder.Flat(first), AccessorHolder.Flat(second));
        Assert.NotEqual(RefinedConstituentNames.Of(Small("x.mist")), RefinedConstituentNames.Of(Small("y.mist")));
        Assert.NotEqual(QualifiedCall.HiddenName(Say(In("X", "C"))), QualifiedCall.HiddenName(Say(In("Y", "C"))));
        Assert.NotEqual(MonomorphSet.SpecializedName("Box", [0, 2]), MonomorphSet.SpecializedName("Box_0", [2]));
        Assert.NotEqual(
            ConstructorConstraintInterfaces.InterfaceName([In("", "A"), In("", "dB")]),
            ConstructorConstraintInterfaces.InterfaceName([In("A", "B")]));
    }

    private IMistType Holding(string shape, ClassType item)
    {
        return shape switch
        {
            "argument" => Closed(box, item),
            "tuple" => new TupleType([item, built.Type("Int32")]),
            "function" => new FunctionType([item], built.Type("Int32")),
            "pack" => Closed(box, new LiftedType(built.Type("Type"), new TypePackValue([Closed(box, item)]))),
            "anonymous" => new AnonymousType(["Held"], [Closed(box, item)]),
            _ => Small($"{item.NamespaceName}.mist"),
        };
    }

    private RefinedType Small(string path)
    {
        var integer = built.Type("Int32");
        return new RefinedType(integer, HandBuiltModel.Node(path: path), "Small")
        {
            Predicate = new ComparisonPattern(HandBuiltModel.Node(), integer, ComparisonKind.GreaterThan, HandBuiltModel.Literal(integer, 0)),
        };
    }

    private Method Say(ClassType owner)
    {
        return new Method("Say", built.Type("String"), [], new MemberModifiers()) { DeclaringType = owner };
    }

    private LiftedType Value(object value)
    {
        return new LiftedType(built.Type(value is char ? "Char" : "Int32"), value);
    }

    private static ConstructedType Closed(ClassType definition, params IMistType[] arguments)
    {
        return new ConstructedType(definition, arguments);
    }

    private static ClassType In(string space, string name)
    {
        return new ClassType(name, space, new Scope(null), declaringType: null, declarationNode: null);
    }
}