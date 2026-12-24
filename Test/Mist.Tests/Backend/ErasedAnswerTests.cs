using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ErasedAnswerTests
{
    private readonly DeclarationFragments fragment = new();
    private readonly AbstractType contract;
    private readonly Method slot;

    public ErasedAnswerTests()
    {
        contract = fragment.Abstract("IDef");
        slot = QualifiedFixture.Default(contract, "Go", Integer);
        slot.ParametersList.Add(new Parameter("v", Sized(2)));
    }

    private MistType Integer => fragment.Built.Type("Int32");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMemberApartOnlyInArrayLength_LeavesTheDefaultToAnswerItsOwnClosing(bool structure)
    {
        var type = Concrete("Own", structure);
        type.BaseAbstractTypes.Add(contract);
        _ = DeclarationFragments.Method(type, "Go", Integer, Sized(3));

        AssertAnswers(type, structure);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnInheritedMemberApartOnlyInArrayLength_LeavesTheDefaultToAnswerItsOwnClosing(bool structure)
    {
        var root = Concrete("Root", structure);
        _ = DeclarationFragments.Method(root, "Go", Integer, Sized(3));
        var type = Concrete("Leaf", structure);
        type.BaseType = root;
        type.BaseAbstractTypes.Add(contract);

        AssertAnswers(type, structure);
        Assert.Equal(structure ? null : contract, QualifiedCall.Through(type, slot));
    }

    [Fact]
    public void AMemberOfADerivedStructApartOnlyInArrayLength_LeavesTheBasesDefaultToAnswer()
    {
        var root = Concrete("Root", structure: true);
        root.BaseAbstractTypes.Add(contract);
        var type = Concrete("Leaf", structure: true);
        type.BaseType = root;
        _ = DeclarationFragments.Method(type, "Go", Integer, Sized(3));

        AssertAnswers(type, structure: true);
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(null, false)]
    public void ACallByNameOnAClassWhoseWithBlockMapsTheDefault_ReachesTheBasesCopyPastAnOverloadCSharpTakesForIt(int? length, bool hidden)
    {
        var root = Concrete("Root", structure: false);
        root.BaseAbstractTypes.Add(contract);
        var type = Concrete("Leaf", structure: false);
        type.BaseType = root;
        _ = DeclarationFragments.Method(type, "Go", Integer, length is { } own ? Sized(own) : Integer);
        var mapped = DeclarationFragments.Method(type, "Own", Integer, Sized(2));
        type.ConformancesList.Add(new ConformanceDeclaration(type, contract, "Probe", [new MethodMapping(mapped, slot, contract)], [], HandBuiltModel.Node()));

        Assert.Same(hidden ? root : null, HiddenBaseCall.ReceiverType(type, slot));

        using var restated = DefaultMemberDuplication.Writing(type, new RestatedDefault(slot, [], contract));
        Assert.Null(HiddenBaseCall.ReceiverType(type, slot));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DefaultsOfTwoAbstractsApartOnlyInArrayLength_EachAnswerTheirOwn(bool structure)
    {
        var other = fragment.Abstract("IOther");
        QualifiedFixture.Default(other, "Go", Integer).ParametersList.Add(new Parameter("v", Sized(3)));
        var type = Concrete("Both", structure);
        type.BaseAbstractTypes.AddRange([contract, other]);

        Assert.Equal(1, Emit(type).Split("IDef.Go(int[] v)").Length + Emit(type).Split("IOther.Go(int[] v)").Length - 2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DefaultsOfTwoAbstractsApartOnlyInANestedAnnotation_EachAnswerTheirOwn(bool structure)
    {
        AssertEachAnswers(structure, new Parameter("v", Sequence(fragment.Built.Type("String"))), new Parameter("v", Sequence(Optional("String"))));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DefaultsOfTwoAbstractsApartOnlyInTheKindOfRef_EachAnswerTheirOwn(bool structure)
    {
        var modifier = new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted, ByRefDirection.In);

        AssertEachAnswers(structure, new Parameter("v", Integer, modifier),
            new Parameter("v", Integer, modifier with { IsReadonly = false, Direction = ByRefDirection.Ref }));
    }

    [Fact]
    public void AMemberApartOnlyInANestedAnnotation_LeavesTheDefaultToAnswerItsOwnClosing()
    {
        var type = Concrete("Own", structure: false);
        var listed = Listed(type, "IListed", new Parameter("v", Sequence(fragment.Built.Type("String"))));
        _ = DeclarationFragments.Method(type, "Take", Integer, Sequence(Optional("String")));

        Assert.Same(listed, Assert.Single(DefaultMemberDuplication.For(type, type.MethodsList), entry => entry.Explicit).Method);
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(null, false)]
    public void AClassListingAnInheritedAbstractAgain_KeepsItsDefaultFromACopyCSharpTakesForIt(int? length, bool restated)
    {
        var root = Concrete("Root", structure: false);
        root.BaseAbstractTypes.Add(contract);
        var type = (ClassType)Concrete("Leaf", structure: false);
        type.BaseType = root;
        var other = fragment.Abstract("IOther");
        QualifiedFixture.Default(other, "Go", Integer).ParametersList.Add(new Parameter("v", length is { } own ? Sized(own) : Integer));
        type.BaseAbstractTypes.Add(other);

        Assert.Equal(restated ? [slot] : [], DefaultMemberDuplication.Reimplemented(type, [contract]).Select(entry => entry.Method));
    }

    [Fact]
    public void AStructsOverloadBesideAnAbstractsOverloadedDefaults_LeavesEachItsCopy()
    {
        QualifiedFixture.Default(contract, "Go", Integer).ParametersList.Add(new Parameter("v", Sized(3)));
        var type = Concrete("Own", structure: true);
        type.BaseAbstractTypes.Add(contract);
        _ = DeclarationFragments.Method(type, "Go", Integer, Sized(4));

        using var names = OverloadNames.Enter([contract.MethodsList], [contract, type]);

        Assert.Equal(contract.MethodsList, DefaultMemberDuplication.For(type, type.MethodsList).Select(entry => entry.Method));
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(null, false)]
    public void AGenericStructsDefaultBesideAnOverloadCSharpTakesAtSomeClosing_IsCalledByANameOfItsOwn(int? length, bool named)
    {
        var generic = fragment.Abstract("IGeneric");
        var element = DeclarationFragments.Parameter(generic, generic.Scope, "T");
        var written = QualifiedFixture.Default(generic, "Go", Integer);
        written.ParametersList.Add(new Parameter("v", element));
        var type = (StructType)Concrete("Own", structure: true);
        type.BaseAbstractTypes.Add(new ConstructedType(generic, [DeclarationFragments.Parameter(type, type.Scope, "T")]));
        _ = DeclarationFragments.Method(type, "Go", Integer, length is { } own ? Sized(own) : Integer);

        var copy = Assert.Single(DefaultMemberDuplication.For(type, type.MethodsList));

        Assert.Equal((named, named), (copy.GeneratedName is not null, copy.AnswersClosing));
        Assert.Equal(copy.GeneratedName, QualifiedCall.Name(new ConstructedType(type, [Sized(2)]), written));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMemberWhoseCSharpSignatureDiffers_LeavesTheDefaultToTheInterface(bool structure)
    {
        var type = Concrete("Own", structure);
        type.BaseAbstractTypes.Add(contract);
        _ = DeclarationFragments.Method(type, "Go", Integer, Integer);

        Assert.DoesNotContain(DefaultMemberDuplication.For(type, type.MethodsList), entry => entry.Explicit || entry.AnswersClosing);
    }

    private void AssertAnswers(ConcreteType type, bool structure)
    {
        var answer = Assert.Single(DefaultMemberDuplication.For(type, type.MethodsList));

        Assert.Same(slot, answer.Method);
        Assert.Equal(structure ? (false, true) : (true, false), (answer.Explicit, answer.AnswersClosing));
        Assert.Contains("IDef.Go(int[] v)", Emit(type), StringComparison.Ordinal);
        Assert.Equal(answer.GeneratedName, QualifiedCall.Name(type, slot));
    }

    private void AssertEachAnswers(bool structure, Parameter first, Parameter second)
    {
        var type = Concrete("Both", structure);
        var one = Listed(type, "IOne", first);
        var two = Listed(type, "ITwo", second);

        var copies = DefaultMemberDuplication.For(type, type.MethodsList);

        Assert.Equal([one, two], copies.Select(copy => copy.Method));
        Assert.True(KeptDefaults.IsPublic(copies[0]));
        Assert.Equal(structure ? (false, true) : (true, false), (copies[1].Explicit, copies[1].AnswersClosing));
        Assert.Contains("ITwo.Take(", Emit(type), StringComparison.Ordinal);
    }

    private Method Listed(ConcreteType type, string name, Parameter parameter)
    {
        var listed = fragment.Abstract(name);
        type.BaseAbstractTypes.Add(listed);
        var method = QualifiedFixture.Default(listed, "Take", Integer);
        method.ParametersList.Add(parameter);
        return method;
    }

    private ConstructedType Sequence(IMistType element)
    {
        var sequence = fragment.Class("Sequence");
        _ = DeclarationFragments.Parameter(sequence, sequence.Scope, "T");
        return new ConstructedType(sequence, [element]);
    }

    private IMistType Optional(string name)
    {
        return fragment.Built.Interner.GetOrCreateUnionType([fragment.Built.Type(name), fragment.Built.Type("Void")]);
    }

    private static string Emit(ConcreteType type)
    {
        var writer = new CSharpWriter();
        TypeEmitter.EmitTypeBody(type, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, new DiagnosticBag());
        return writer.ToString();
    }

    private ConcreteType Concrete(string name, bool structure)
    {
        return structure ? fragment.Struct(name) : fragment.Class(name);
    }

    private IMistType Sized(long length)
    {
        return SizedSequenceTypes.ArrayOf(Integer, length);
    }
}