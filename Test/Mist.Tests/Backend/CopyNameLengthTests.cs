using System.Text;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class CopyNameLengthTests
{
    private readonly HandBuiltModel built = new();
    private readonly ClassType box = HandBuiltModel.Class("Box<>");
    private readonly ClassType wrapper = HandBuiltModel.Class("Wrap<>");
    private readonly TypeParameter parameter;

    public CopyNameLengthTests()
    {
        parameter = new TypeParameter("T", 0, box.Scope, box);
        box.TypeParametersList.Add(parameter);
        wrapper.TypeParametersList.Add(new TypeParameter("K", 0, wrapper.Scope, wrapper));
    }

    [Theory]
    [InlineData("parameter")]
    [InlineData("construction")]
    [InlineData("enclosing")]
    [InlineData("nested in the box")]
    [InlineData("tuple")]
    [InlineData("function")]
    [InlineData("pack")]
    [InlineData("spread")]
    public void AShapeThatClosesOnlyOneWay_IsMeasuredExactly(string shape)
    {
        var written = Shape(shape);
        var closing = Closing(shape == "spread" ? Pack(built.Type("Int32"), built.Type("String")) : Wrap(built.Type("Int32")));

        var length = CopyNameLength.Of("Box", box.TypeParametersList, [written], closing);

        var actual = NameOf(closing.Apply(written, interner: null));
        Assert.Equal(new CopyNameLength(actual, actual), length);
    }

    [Theory]
    [InlineData("union")]
    [InlineData("named tuple")]
    [InlineData("refined")]
    [InlineData("anonymous")]
    [InlineData("qualified")]
    public void AShapeWhoseNameCanShrink_IsMeasuredBetweenBounds(string shape)
    {
        var written = Shape(shape);
        var closing = Closing(Wrap(built.Type("Int32")));

        var length = CopyNameLength.Of("Box", box.TypeParametersList, [written], closing);

        Assert.InRange(NameOf(closing.Apply(written, interner: null)), length.Least, length.Most);
        Assert.True(length.Least > "Box__Int32".Length);
    }

    [Fact]
    public void AUnionWhoseConstituentsMerge_CountsOneOfThemAtLeast()
    {
        var number = built.Type("Int32");
        var written = built.Interner.GetOrCreateUnionType([Wrap(parameter), Wrap(number)]);
        var closing = Closing(number);

        var length = CopyNameLength.Of("Box", box.TypeParametersList, [written], closing);

        Assert.Equal(NameOf(Wrap(number)), length.Least);
        Assert.True(length.Most > length.Least);
    }

    [Fact]
    public void ARepeatedArgument_IsCountedEachTime()
    {
        IMistType written = parameter;
        for(var level = 0; level < 4; level++)
        {
            written = built.Interner.GetOrCreateTupleType([.. Enumerable.Repeat(written, 8)]);
        }

        var length = CopyNameLength.Of("Box", box.TypeParametersList, [written], Closing(built.Type("Int32")));

        Assert.True(length.Least > 8 * 8 * 8 * 8 * "Int32".Length);
    }

    [Theory]
    [InlineData('a', 1023, true)]
    [InlineData('a', 1024, false)]
    [InlineData('\u03bb', 511, true)]
    [InlineData('\u03bb', 512, false)]
    public void ANameFits_ByItsBytes(char letter, int count, bool fits)
    {
        Assert.Equal(fits, CopyNameLength.Fits(new string(letter, count)));
    }

    private static int NameOf(IMistType argument)
    {
        return Encoding.UTF8.GetByteCount(UnionSpecialization.Name("Box", [argument]));
    }

    private TypeSubstitution Closing(IMistType argument)
    {
        return TypeSubstitution.ForParameters(box.TypeParametersList, [argument]);
    }

    private IMistType Shape(string shape)
    {
        var number = built.Type("Int32");
        return shape switch
        {
            "parameter" => parameter,
            "construction" => Wrap(Wrap(parameter)),
            "enclosing" => new ConstructedType(new ClassType("Inner", "Probe", wrapper.Scope, wrapper, null), [], Wrap(parameter)),
            "nested in the box" => new ClassType("Node", "Probe", box.Scope, box, null),
            "tuple" => built.Interner.GetOrCreateTupleType([parameter, number]),
            "function" => built.Interner.GetOrCreateFunctionType([parameter], number),
            "pack" => Pack(parameter, number),
            "spread" => Pack(number, new SpreadType(parameter)),
            "union" => built.Interner.GetOrCreateUnionType([parameter, number]),
            "named tuple" => new NamedTupleType(built.Interner.GetOrCreateTupleType([parameter, number]), ["first", null]),
            "refined" => HandBuiltModel.Refined(parameter),
            "anonymous" => new AnonymousType(["Item"], [parameter]),
            "qualified" => QualifiedType.Create(parameter, OwnershipKind.Owned),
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