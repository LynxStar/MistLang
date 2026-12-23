using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ConformerOverloadLookupTests
{
    private readonly QualifiedFixture shape = new(withDefault: true);

    public ConformerOverloadLookupTests()
    {
        shape.Slot.ParametersList.Add(new("value", shape.Slot.ReturnType));
    }

    [Fact]
    public void ADefaultLeftAtOneClosingNamesItBesideTheOverloadThatFillsTheOther()
    {
        var own = DeclarationFragments.Method(shape.Concrete, "Pick", shape.Integer, shape.Integer);

        var group = Resolve(shape.Concrete, ([own], 0, []), ([shape.Slot], 1, [shape.OfInt]), ([shape.Slot], 1, [shape.OfText]));

        Assert.Same(own, group.Methods[0]);
        AssertNames(shape.OfText, group.Methods[1]);
        Assert.Equal(2, group.Methods.Count);
    }

    [Fact]
    public void ADefaultOfTheOnlyClosingNamesItBesideAnOverloadThatFillsNothing()
    {
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfInt);
        var own = DeclarationFragments.Method(shape.Concrete, "Pick", shape.Integer, shape.Integer);

        var group = Resolve(shape.Concrete, ([own], 0, []), ([shape.Slot], 1, [shape.OfText]));

        AssertNames(shape.OfText, group.Methods[1]);
    }

    [Fact]
    public void AnOverloadLookupDoesNotReachStillMakesTheDefaultNameItsClosing()
    {
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfInt);
        _ = DeclarationFragments.Method(shape.Concrete, "Pick", shape.Integer, shape.Integer);

        var group = Resolve(shape.Concrete, ([shape.Slot], 1, [shape.OfText]));

        AssertNames(shape.OfText, Assert.Single(group.Methods));
    }

    [Fact]
    public void ADerivedReceiverUsesTheOverloadsOfTheClassThatConforms()
    {
        var own = DeclarationFragments.Method(shape.Concrete, "Pick", shape.Integer, shape.Integer);
        var derived = shape.Fragment.Class("Derived");
        derived.BaseType = shape.Concrete;

        var group = Resolve(derived, ([own], 1, []), ([shape.Slot], 2, [shape.OfInt]), ([shape.Slot], 2, [shape.OfText]));

        AssertNames(shape.OfText, group.Methods[1]);
    }

    [Theory]
    [InlineData("arity")]
    [InlineData("inherited")]
    [InlineData("struct")]
    public void ADefaultTheConformerExposesUnderItsOwnNameNamesNoClosing(string form)
    {
        ConcreteType conformer = shape.Concrete;
        var owner = conformer;
        if(form == "struct")
        {
            owner = conformer = new StructType("Value", "Refusal", null, null, null);
            conformer.BaseAbstractTypes.AddRange([shape.OfInt, shape.OfText]);
        }
        else if(form == "inherited")
        {
            owner = shape.Fragment.Class("Parent");
            conformer.BaseType = (ClassType)owner;
        }

        _ = conformer.BaseAbstractTypes.Remove(shape.OfInt);
        IMistType[] parameters = form == "arity" ? [shape.Integer, shape.Integer] : [shape.Integer];
        var own = DeclarationFragments.Method(owner, "Pick", shape.Integer, parameters);

        var group = Resolve(conformer, ([own], ReferenceEquals(owner, conformer) ? 0 : 1, []), ([shape.Slot], 1, [shape.OfText]));

        Assert.Equal([own, shape.Slot], group.Methods);
        Assert.All(group.Methods, method => Assert.Null(method.DefaultClosing));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADefaultAStructAnswersAtItsOtherClosingNamesTheOneItIsLeftAtWhereTheClosingsDependOnValues(bool dependent)
    {
        shape.Contract.TypeParametersList[0].IsDependent = dependent;
        var structure = new StructType("Value", "Refusal", null, null, null);
        structure.BaseAbstractTypes.AddRange([shape.OfInt, shape.OfText]);
        var own = DeclarationFragments.Method(structure, "Pick", shape.Integer, shape.Integer);

        var group = Resolve(structure, ([own], 0, []), ([shape.Slot], 1, [shape.OfInt]), ([shape.Slot], 1, [shape.OfText]));

        Assert.Equal(dependent ? shape.OfText.FullyQualifiedName : null, group.Methods[^1].DefaultClosing?.FullyQualifiedName);
    }

    private void AssertNames(IMistType closing, Method selected)
    {
        Assert.Same(shape.Slot, selected.DefaultDeclaration);
        Assert.Equal(closing.FullyQualifiedName, selected.DefaultClosing?.FullyQualifiedName);
    }

    private static MethodGroupResult Resolve(IMistType receiver, params (Method[] Methods, int Depth, MistType[] Path)[] found)
    {
        var candidates = new CandidateSet();
        foreach(var (methods, depth, path) in found)
        {
            var paths = path.Length == 0 ? null : methods.ToDictionary(method => method, _ => (IReadOnlyList<ConstructedType>)[.. path.Cast<ConstructedType>()]);
            candidates.Add(new MethodGroupResult(methods, paths), depth);
        }

        return Assert.IsType<MethodGroupResult>(candidates.Resolve(receiver));
    }
}