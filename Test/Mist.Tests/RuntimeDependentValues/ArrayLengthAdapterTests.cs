using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "2")]
public sealed class ArrayLengthAdapterTests
{
    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData("Array<,>", true)]
    [InlineData("Span<,>", true)]
    [InlineData("ReadOnlySpan<,>", true)]
    [InlineData("Other<,>", false)]
    public void SupportedDefinitionsEraseIntoTheInternedDomainClosingAndKeepOptionalVoid(string name, bool erases)
    {
        var definition = built.Type(name);
        var integer = built.Type("Int32");
        var domain = HandBuiltModel.Refined(integer);
        var absent = built.Type("Void");
        definition.TypeParametersList.Add(new TypeParameter("T", 0, definition.Scope, definition));
        definition.TypeParametersList.Add(new TypeParameter("N", 1, definition.Scope, definition) { Domain = domain });
        var sized = built.Interner.GetOrCreateConstructedType(definition, [integer, built.Interner.LiftLiteral(integer, 3L)]);
        var optional = built.Interner.GetOrCreateUnionType([sized, absent]);
        var unsized = UnsizedArray.Of(optional, built.Interner);

        if(erases)
        {
            var expected = built.Interner.GetOrCreateConstructedType(definition, [integer, built.Interner.GetOrCreateUnknownValue(domain)]);
            Assert.Same(built.Interner.GetOrCreateUnionType([expected, absent]), unsized);
            Assert.Same(unsized, UnsizedArray.Of(optional, built.Interner));
            Assert.Null(UnsizedArray.Of(expected, built.Interner));
        }
        else
        {
            Assert.Null(unsized);
        }
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("unknown value")]
    [InlineData("refinement argument")]
    public void UnknownLengthsIncludingRefinementArgumentsCannotErase(string shape)
    {
        var integer = built.Type("Int32");
        var definition = built.Type("Array<,>");
        definition.TypeParametersList.Add(new TypeParameter("T", 0, new Scope(null), definition));
        definition.TypeParametersList.Add(new TypeParameter("N", 1, new Scope(null), definition) { Domain = integer });
        var length = shape switch
        {
            "unknown" => (IMistType)UnknownType.Instance,
            "unknown value" => new UnknownValueType(integer),
            _ => new RefinementArgument(integer, HandBuiltModel.Refined(integer), integer),
        };
        var array = new ConstructedType(definition, [integer, length]);

        Assert.Null(UnsizedArray.Of(array, built.Interner));
        Assert.False(LengthErasure.HasLength(array, new LengthBindingFacts(built.Interner)));
    }
}