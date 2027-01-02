using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class MemberResolutionBindingTests
{
    private readonly BindingFragments f = new();

    private readonly ClassType token = HandBuiltModel.Class("Token");

    private IMistType Text => f.Built.Type("String");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnUnreachableProtectedMethodGivesWayToAnExtensionOnly(bool extended)
    {
        var hidden = new Method("Say", Text, [], new MemberModifiers { Accessibility = Accessibility.Protected }) { DeclaringType = token };
        token.MethodsList.Add(hidden);
        var expected = extended ? Extension("Say") : hidden;
        var site = HandBuiltModel.Class("Forger", token).Scope;

        var answer = MemberResolution.Resolve(token, "Say", MemberVisibility.InstanceOnly, HandBuiltModel.Node(), f.Builder, site);

        Assert.Same(expected, Assert.Single(Assert.IsType<MethodGroupResult>(answer.Found).Methods));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void StorageDoesNotWidenToAnExtension()
    {
        _ = Extension("Say");

        var storage = MemberResolution.ResolveStorage(token, "Say", HandBuiltModel.Node(), f.Scope, f.Builder);

        _ = Assert.IsType<NotFoundResult>(storage.Found);
        Assert.Null(storage.Type);
        Assert.True(storage.Reported);
        Assert.Equal("MIST0301", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData(true, "string | void")]
    [InlineData(false, "string")]
    public void ClrStorageIsLiftedOverAbsence(bool isProjected, string expected)
    {
        token.PropertiesList.Add(new Property("Label", Text, DeclarationFragments.Public with { IsClrProjected = isProjected }) { DeclaringType = token });

        var storage = MemberResolution.ResolveStorage(token, "Label", HandBuiltModel.Node(), f.Scope, f.Builder);

        Assert.Equal(expected, TypeDisplay.Mist(storage.Type!));
        Assert.False(storage.Reported);
    }

    [Theory]
    [InlineData("InstanceOnly", false)]
    [InlineData("StaticOnly", true)]
    [InlineData("InstanceAndStatic", true)]
    [InlineData("None", true)]
    public void AMissingCloneIsSilentOnlyForAnInstanceOfAMistType(string visibility, bool reported)
    {
        var declared = f.BuildClass("Sheep", "class Sheep { }");

        var answer = MemberResolution.Resolve(declared, "Clone", Enum.Parse<MemberVisibility>(visibility), HandBuiltModel.Node(), f.Builder);

        _ = Assert.IsType<NotFoundResult>(answer.Found);
        Assert.Equal(reported, answer.Reported);
        Assert.Equal(reported ? 1 : 0, f.Diagnostics.ToImmutableArray().Length);
    }

    [Fact]
    public void AnAmbiguityNamesEveryCandidateInOrder()
    {
        var colour = HandBuiltModel.Enum("Colour", f.Built.Type("Int32"));
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = token, CarrierName = "Carrier" };
        var ambiguous = new AmbiguousResult(
        [
            new PropertyResult(new Property("Say", Text, default), token, []),
            new MethodGroupResult(
            [
                new Method("Say", Text, [], default) { DeclaringType = token },
                new Method("Say", Text, [], default),
            ]),
            new FieldResult(new Field("Say", Text, OwnershipKind.Unrestricted, default), token, []),
            new TypeResult(token),
            new EnumMemberResult(new EnumMember("Red", false, null), colour),
            new ExtensionPropertyResult(new Property("Say", Text, default), block),
            new NotFoundResult(),
        ], 0);

        var symbols = MemberResolution.Describe(ambiguous).Items.Cast<SymbolValue>().ToArray();

        var tokenIdentity = DiagnosticSnapshot.Type(token).Identity;
        Assert.Equal(
        [
            new SymbolValue($"{tokenIdentity}.Say", "property 'Probe.Token.Say'"),
            new SymbolValue($"{tokenIdentity}.Say`0()", "method 'Probe.Token.Say'"),
            new SymbolValue("<local>.Say`0()", "method 'Say'"),
            new SymbolValue($"{tokenIdentity}.Say", "field 'Probe.Token.Say'"),
            new SymbolValue(tokenIdentity, "type 'Probe.Token'"),
            new SymbolValue($"{DiagnosticSnapshot.Type(colour).Identity}.Red", "variant 'Probe.Colour.Red'"),
            new SymbolValue("Carrier.Say", "property 'Probe.Say'"),
            new SymbolValue("NotFoundResult", typeof(NotFoundResult).FullName!),
        ], symbols);
    }

    private Method Extension(string name)
    {
        var block = new ExtensionBlock("self", "", new Scope(null), null) { ResolvedReceiverType = token };
        var method = new Method(name, Text, [], DeclarationFragments.Public) { DeclaringBlock = block };
        block.MethodsList.Add(method);
        f.Built.Model.GetOrAddNamespace("").Extensions[token] = [block];
        return method;
    }
}