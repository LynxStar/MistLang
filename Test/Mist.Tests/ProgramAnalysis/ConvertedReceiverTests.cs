using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ConvertedReceiverTests
{
    private readonly HandBuiltModel model = new();
    private readonly StructType integer = new("Int32", "Standard", new Scope(null), null, null);

    [Theory]
    [InlineData("byte", "int", true)]
    [InlineData("int", "double", true)]
    [InlineData("int", "int", false)]
    [InlineData("int", "int?", true)]
    [InlineData("byte", "int?", true)]
    [InlineData("int?", "int?", false)]
    [InlineData("text", "text?", false)]
    [InlineData("(byte, int)", "(int, int)", true)]
    [InlineData("(int, int)", "(int, int)", false)]
    [InlineData("int", "object", false)]
    [InlineData("text", "object", false)]
    public void OnlyAConversionCSharpDoesNotMakeOnAReceiverIsNamed(string given, string declared, bool converted)
    {
        var taken = Type(declared);

        Assert.Same(converted ? taken : null, ConvertedReceivers.Of(Extension(taken), Type(given)));
    }

    [Fact]
    public void AMistExtensionTakesItsReceiverAsAnArgument()
    {
        var block = new ExtensionBlock("x", "Probe", new Scope(null), null) { ResolvedReceiverType = Type("int") };

        Assert.Null(ConvertedReceivers.Of(new Method("Twice", Type("int"), [], default) { DeclaringBlock = block }, Type("byte")));
    }

    [Fact]
    public void AGenericBlockTakesTheTypeItIsClosedOver()
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var method = Extension(parameter, TypeSubstitution.ForParameters([parameter], [Type("int")]));

        Assert.Null(ConvertedReceivers.Of(method, Type("int")));
        Assert.Same(Type("int"), ConvertedReceivers.Of(method, Type("byte")));
    }

    private static Method Extension(IMistType declared, TypeSubstitution? closing = null)
    {
        return new Method("Twice", declared, [], new MemberModifiers { IsClrProjected = true })
        {
            ClrReceiver = new ParameterModifier(false, false, OwnershipKind.Unrestricted),
            BlockClosing = closing ?? TypeSubstitution.Empty,
            ProjectedBlock = new ExtensionBlock("x", "Probe", new Scope(null), null) { ResolvedReceiverType = declared },
        };
    }

    private IMistType Type(string name)
    {
        return name switch
        {
            "byte" => model.Type("Byte"),
            "int" => integer,
            "double" => model.Type("Double"),
            "text" => model.Type("String"),
            "object" => model.Type("Object"),
            "(byte, int)" => model.Interner.GetOrCreateTupleType([Type("byte"), Type("int")]),
            "(int, int)" => model.Interner.GetOrCreateTupleType([Type("int"), Type("int")]),
            _ => model.Interner.GetOrCreateUnionType([Type(name[..^1]), model.Type("Void")]),
        };
    }
}