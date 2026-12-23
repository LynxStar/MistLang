using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class RefStructDefaultTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyARefStructAnswersEachClosingOfASplitDefaultItself(bool isRef)
    {
        var shape = new QualifiedFixture();
        _ = QualifiedFixture.Default(shape.Contract, "Twice", shape.Integer);
        _ = shape.Contract.MethodsList.Remove(shape.Slot);
        var structure = Structure(isRef, shape.OfInt, shape.OfText);

        var restated = DefaultMemberDuplication.For(structure, structure.MethodsList);

        Assert.Equal(isRef ? [shape.OfInt, shape.OfText] : [], restated.Select(entry => entry.Closing));
        Assert.All(restated, entry => Assert.True(entry is { GeneratedName: not null, AnswersClosing: true }));
    }

    [Fact]
    public void ADefaultThatCompetesWithAnotherIsAnsweredByARefStructItself()
    {
        var fragment = new DeclarationFragments();
        var integer = fragment.Built.Type("Int32");
        var first = fragment.Abstract("IFirst");
        var second = fragment.Abstract("ISecond");
        _ = QualifiedFixture.Default(first, "Read", integer);
        _ = QualifiedFixture.Default(second, "Read", integer);
        var structure = Structure(isRef: true, first, second);

        var restated = DefaultMemberDuplication.For(structure, structure.MethodsList);

        Assert.Equal([first, second], restated.Select(entry => entry.Closing));
        Assert.All(restated, entry => Assert.True(entry is { GeneratedName: not null, AnswersClosing: true }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAsyncDefaultHiddenByARefStructsOwnMemberIsCopiedOnlyWhereAnotherDefaultCallsIt(bool called)
    {
        var fragment = new DeclarationFragments();
        var integer = fragment.Built.Type("Int32");
        var contract = fragment.Abstract("IGo");
        var hidden = Hidden(fragment, contract);
        if(called)
        {
            var node = HandBuiltModel.Node();
            contract.MethodsList.Add(new Method("Again", integer, [], DeclarationFragments.Public)
            {
                DeclaringType = contract,
                Body = HandBuiltModel.Block(LifetimeFragments.Run(
                    new InvocationExpression(node, new MethodReferenceExpression(node, hidden), [], hidden.ReturnType, hidden, []))),
            });
        }

        var structure = Structure(isRef: true, contract);
        _ = DeclarationFragments.Method(structure, "Go", integer);

        var answer = Assert.Single(DefaultMemberDuplication.For(structure, structure.MethodsList), entry => ReferenceEquals(entry.Method, hidden));

        Assert.Equal(called, answer is { GeneratedName: not null, AnswersClosing: true });
        Assert.Equal(!called, answer.Unreached);
    }

    [Fact]
    public void AnAsyncDefaultHiddenByARefStructsOwnMemberIsAnsweredWithAThrow()
    {
        var fragment = new DeclarationFragments();
        var integer = fragment.Built.Type("Int32");
        var contract = fragment.Abstract("IGo");
        _ = Hidden(fragment, contract);
        var structure = Structure(isRef: true, contract);
        _ = DeclarationFragments.Method(structure, "Go", integer);
        var writer = new CSharpWriter();

        TypeEmitter.EmitTypeBody(structure, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, new DiagnosticBag());

        Assert.Matches(@"Task<int> \S*IGo\.Go\(\) => throw new System\.Diagnostics\.UnreachableException\(\);", writer.ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyARefStructAnswersADefaultTakenThroughAWithBlock(bool isRef)
    {
        var fragment = new DeclarationFragments();
        var contract = fragment.Abstract("INamed");
        var taken = QualifiedFixture.Default(contract, "Hi", fragment.Built.Type("Int32"));
        var structure = Structure(isRef);
        structure.ConformancesList.Add(new ConformanceDeclaration(structure, contract, "Fixture", [], [], HandBuiltModel.Node()));

        var restated = DefaultMemberDuplication.For(structure, structure.MethodsList);

        Assert.Equal(isRef ? [taken] : [], restated.Where(entry => entry is { Unreached: true, Explicit: true }).Select(entry => entry.Method));
        Assert.Equal(isRef ? 1 : 0, restated.Count);
    }

    [Fact]
    public void ARefStructAnswersADefaultOnceAtClosingsThatDifferOnlyInNullability()
    {
        var fragment = new DeclarationFragments();
        var contract = fragment.Abstract("INamed<>");
        contract.TypeParametersList.Add(new TypeParameter("T", 0, contract.Scope, contract));
        _ = QualifiedFixture.Default(contract, "Hi", fragment.Built.Type("Int32"));
        var text = fragment.Built.Type("String");
        var structure = Structure(isRef: true);
        structure.ConformancesList.AddRange(new IMistType[] { text, new UnionType([text, fragment.Built.Type("Void")]) }.Select(argument =>
            new ConformanceDeclaration(structure, new ConstructedType(contract, [argument]), "Fixture", [], [], HandBuiltModel.Node())));

        Assert.True(Assert.Single(DefaultMemberDuplication.For(structure, structure.MethodsList)).Unreached);
    }

    private static Method Hidden(DeclarationFragments fragment, AbstractType contract)
    {
        var integer = fragment.Built.Type("Int32");
        var returned = new ConstructedType(fragment.Built.Type("Task<>"), [integer]);
        var method = new Method("Go", returned, [], DeclarationFragments.Public with { IsAsync = true })
        {
            DeclaringType = contract,
            Body = DeclarationFragments.Returning(HandBuiltModel.Literal(integer)),
        };
        contract.MethodsList.Add(method);
        return method;
    }

    private static StructType Structure(bool isRef, params MistType[] contracts)
    {
        var structure = new StructType("Value", "Probe", null, null, null) { Modifiers = new MemberModifiers { IsRef = isRef } };
        structure.BaseAbstractTypes.AddRange(contracts);
        return structure;
    }
}