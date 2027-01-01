using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Storage;

[Trait("Tier", "1")]
public sealed class TextCallDecisionTests
{
    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData("IndexOf", "char")]
    [InlineData("IndexOf", "char,start")]
    [InlineData("IndexOf", "char,comparison")]
    [InlineData("IndexOf", "string,comparison")]
    [InlineData("LastIndexOf", "char")]
    [InlineData("LastIndexOf", "string,comparison")]
    [InlineData("IndexOfAny", "chars")]
    [InlineData("IndexOfAny", "chars,start")]
    public void NullableSearchesAreSuppliedWithoutAClrReturnTypeMatch(string name, string shape)
    {
        var method = Search(name, shape);
        Assert.Equal(CallAdaptation.TextIndex, CapabilityAdapters.Choose(method));
    }

    [Theory]
    [InlineData("return")]
    [InlineData("parameter")]
    [InlineData("owner")]
    [InlineData("intrinsic")]
    public void ASearchAdapterDoesNotClaimAnUnrecognizedContract(string changed)
    {
        var method = Search("IndexOf", "char");
        var invalid = new Method(method.Name,
            changed == "return" ? built.Type("Int32") : method.ReturnType,
            changed == "parameter" ? [new Parameter("value", built.Type("Boolean"))] : method.ParametersList,
            new MemberModifiers { IsIntrinsic = changed != "intrinsic" })
        {
            DeclaringType = changed == "owner" ? HandBuiltModel.Class("Other") : method.DeclaringType,
        };

        Assert.Equal(CallAdaptation.Direct, CapabilityAdapters.Choose(invalid));
    }

    [Theory]
    [InlineData("StartsWith")]
    [InlineData("EndsWith")]
    public void DefaultTextComparisonsNameInvariantCulture(string name)
    {
        var method = Method(name, built.Type("Boolean"), [built.Type("String")]);

        Assert.Equal(CallAdaptation.TextComparison, CapabilityAdapters.Choose(method));
    }

    [Fact]
    public void AnExplicitComparisonPassesThroughWithoutAnAdapter()
    {
        var method = Method("StartsWith", built.Type("Boolean"), [built.Type("String"), Ambient("StringComparison")]);

        Assert.Equal(CallAdaptation.Direct, CapabilityAdapters.Choose(method));
    }

    [Fact]
    public void RuntimeFormattingSelectsTheProviderAdapter()
    {
        var provider = new UnionType([Ambient("IFormatProvider"), built.Type("Void")]);
        var method = Method("Format", built.Type("String"), [provider, built.Type("String"), ArrayOf(UnknownType.Instance)], isStatic: true);

        Assert.Equal(CallAdaptation.TextFormat, CapabilityAdapters.Choose(method));
    }

    [Theory]
    [InlineData("Join")]
    [InlineData("Concat")]
    public void GenericSequencesUseTheInvariantFormatter(string name)
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var sequence = new ConstructedType(built.Type("IEnumerable<>"), [parameter]);
        var method = Method(name, built.Type("String"), name == "Join" ? [built.Type("String"), sequence] : [sequence], isStatic: true);
        method.TypeParametersList.Add(parameter);
        Assert.Equal(CallAdaptation.TextSequence, CapabilityAdapters.Choose(method));
    }

    private Method Search(string name, string shape)
    {
        var types = shape.Split(',').Select<string, IMistType>(part => part switch
        {
            "char" => built.Type("Char"),
            "string" => built.Type("String"),
            "start" => built.Type("Int32"),
            "chars" => ArrayOf(built.Type("Char")),
            _ => Ambient("StringComparison"),
        }).ToArray();
        return Method(name, new UnionType([built.Type("Int32"), built.Type("Void")]), types);
    }

    private Method Method(string name, IMistType result, IReadOnlyList<IMistType> types, bool isStatic = false)
    {
        return new Method(name, result, types.Select((type, index) => new Parameter($"p{index}", type)).ToList(),
            new MemberModifiers { IsIntrinsic = true, IsStatic = isStatic })
        { DeclaringType = built.Type("String") };
    }

    private ConstructedType ArrayOf(IMistType element)
    {
        return new ConstructedType(built.Type("Array<,>"), [element, built.Type("Int32")]);
    }

    private static ClassType Ambient(string name)
    {
        return new ClassType(name, "System", new Scope(null), null, null);
    }
}