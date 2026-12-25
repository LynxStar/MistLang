using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class RestatedCallTests
{
    private readonly DeclarationFragments fragment = new();
    private readonly ClassType integer;
    private readonly ClassType wide;

    public RestatedCallTests()
    {
        integer = fragment.Built.Type("Int32");
        wide = fragment.Built.Type("Int64");
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, true)]
    [InlineData(true, true, true)]
    [InlineData(true, null, false)]
    public void ACallInARestatedDefaultGivesItsArgumentTheSlotsTypeBesideAnOverloadTheAbstractDoesNotShow(bool structure, bool? inherited, bool pins)
    {
        var contract = Contract("IA");
        ConcreteType type = structure ? fragment.Struct("S") : fragment.Class("S");
        type.BaseAbstractTypes.Add(contract);
        _ = Add(type, wide);
        if(inherited is { } above)
        {
            var owner = above ? fragment.Struct("Base") : type;
            type.BaseType = above ? owner : null;
            _ = Add(owner, integer);
        }

        Assert.Contains(pins ? "return Add(((long)(1)));" : "return Add(1);", Emit(type));
    }

    [Fact]
    public void AnOverloadTheAbstractInheritsIsNoRivalOfTheOneItsDefaultSelects()
    {
        var parent = fragment.Abstract("IP");
        _ = Add(parent, integer, answered: false);
        var contract = Contract("IA");
        contract.BaseAbstractTypes.Add(parent);
        var type = fragment.Struct("S");
        type.BaseAbstractTypes.Add(contract);
        _ = Add(type, wide);
        _ = Add(type, integer);

        Assert.Contains("return Add(1);", Emit(type));
    }

    [Fact]
    public void ACallInARestatedDefaultReadsThisAsTheBaseClassWhoseMemberAnswersTheSlot()
    {
        var parent = fragment.Class("Parent");
        _ = Add(parent, wide);
        var type = fragment.Class("S");
        type.BaseType = parent;
        type.BaseAbstractTypes.Add(Contract("IA"));
        _ = Add(type, integer);

        Assert.Contains("return ((Parent)this).Add(((long)(1)));", Emit(type));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACallInARestatedDefaultNamesTheMemberThatAnswersARenamedSlot(bool structure)
    {
        var contract = Contract("IA");
        _ = Label(contract, contract.MethodsList[0], onThis: true, HandBuiltModel.Literal(integer, 1L));
        ConcreteType type = structure ? fragment.Struct("S") : fragment.Class("S");
        type.BaseAbstractTypes.Add(contract);
        _ = Add(type, wide);

        using var names = OverloadNames.Enter([], rechosen: [contract.MethodsList[0]]);
        var lines = Emit(type);

        Assert.Contains("return Add(1);", lines);
        Assert.Contains("return this.Add(1);", lines);
        Assert.Contains($"int IA.{OverloadNames.Of(contract.MethodsList[0])}(long value) => this.Add(value);", lines);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACallInARestatedDefaultNamesTheBaseClasssMemberThatAnswersARenamedSlot(bool onThis)
    {
        var parent = fragment.Class("Parent");
        _ = Add(parent, wide);
        var contract = fragment.Abstract("IA");
        var slot = Add(contract, wide, answered: false);
        _ = Label(contract, slot, onThis, HandBuiltModel.Literal(integer, 1L));
        var type = fragment.Class("S");
        type.BaseType = parent;
        type.BaseAbstractTypes.Add(contract);
        _ = Add(type, integer);

        using var names = OverloadNames.Enter([], rechosen: [slot]);

        Assert.Contains("return ((Parent)this).Add(((long)(1)));", Emit(type));
    }

    [Fact]
    public void ABareCallOfADefaultInARestatedOneNamesTheRenamedSlotOfTheAbstractItGoesThrough()
    {
        var contract = fragment.Abstract("IA");
        var slot = Add(contract, wide);
        _ = Label(contract, slot, HandBuiltModel.Literal(integer, 1L));
        var type = fragment.Class("S");
        type.BaseAbstractTypes.Add(contract);
        _ = Add(type, wide);

        using var names = OverloadNames.Enter([], rechosen: [slot]);

        Assert.Contains($"return ((IA)this).{OverloadNames.Of(slot)}(1);", Emit(type));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnInterfaceListedAgainForCSharpHasItsRenamedSlotAnsweredByTheClasssOwnMemberOnly(bool declares)
    {
        var contract = fragment.Abstract("IA");
        var slot = Add(contract, wide);
        var parent = fragment.Class("Parent");
        parent.BaseAbstractTypes.Add(contract);
        var type = fragment.Class("S");
        type.BaseType = parent;
        _ = Add(declares ? type : parent, wide);

        using var names = OverloadNames.Enter([], rechosen: [slot]);
        var writer = new CSharpWriter();
        var anyEmitted = false;
        DistinctAnswerEmitter.Emit(type, writer, new DiagnosticBag(), ref anyEmitted, [contract]);

        Assert.Equal(declares ? $"int IA.{OverloadNames.Of(slot)}(long value) => this.Add(value);" : "", writer.ToString().Trim());
    }

    [Fact]
    public void ACallThatPacksItsArgumentsHandsTheCollectionBesideAnOverloadThatTakesThemOneByOne()
    {
        var contract = fragment.Abstract("IA");
        var packed = SizedSequenceTypes.ArrayOf(wide, null);
        var slot = Declare(contract, answered: false, new Parameter("values", packed) { IsFlattened = true });
        _ = Label(contract, slot, HandBuiltModel.Literal(integer, 1L), HandBuiltModel.Literal(integer, 2L));
        var type = fragment.Struct("S");
        type.BaseAbstractTypes.Add(contract);
        _ = Declare(type, answered: true, new Parameter("values", packed) { IsFlattened = true });
        _ = Declare(type, answered: true, new Parameter("left", integer), new Parameter("right", integer));

        Assert.Contains(Emit(type), line => line.StartsWith("return Add((long[])[", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnIndexOfThisInARestatedDefaultIsGivenTheSlotsTypeBesideAnIndexerTheAbstractDoesNotShow(bool rivalled)
    {
        var contract = fragment.Abstract("IA");
        var slot = Item(contract, wide);
        var read = new IndexExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), contract), HandBuiltModel.Literal(integer, 1L), integer)
        {
            Indexer = slot,
            ParameterType = wide,
        };
        contract.MethodsList.Add(new Method("Label", integer, [], DeclarationFragments.Public) { DeclaringType = contract, Body = DeclarationFragments.Returning(read) });
        var type = fragment.Struct("S");
        type.BaseAbstractTypes.Add(contract);
        _ = Item(type, wide);
        if(rivalled)
        {
            _ = Item(type, integer);
        }

        Assert.Contains(rivalled ? "return this[((long)1)];" : "return this[1];", Emit(type));
    }

    [Fact]
    public void AnArgumentWhoseTypeHasNoNameIsGivenTheSlotsType()
    {
        var unnamed = new LocalVariable("held", new AnonymousType(["A"], [integer]));
        var contract = fragment.Abstract("IA");
        var slot = Declare(contract, answered: false, new Parameter("value", UnknownType.Instance));
        _ = Label(contract, slot, new LocalReferenceExpression(HandBuiltModel.Node(), unnamed));
        var type = fragment.Struct("S");
        type.BaseAbstractTypes.Add(contract);
        _ = Declare(type, answered: true, new Parameter("value", UnknownType.Instance));
        _ = Add(type, integer);

        Assert.Contains("return Add(((object)(held)));", Emit(type));
    }

    [Fact]
    public void DefaultsOnlyAConstraintSeparatesEachGiveTheirCallsArgumentTheSlotsType()
    {
        var type = fragment.Struct("S");
        foreach(var (name, bound) in new[] { ("IA", "First"), ("IB", "Second") })
        {
            var contract = Contract(name);
            var label = contract.MethodsList[^1];
            var parameter = new TypeParameter("T", 0, label.Scope, null);
            parameter.ConstraintsList.Add(new TypeConstraint(fragment.Class(bound)));
            label.TypeParametersList.Add(parameter);
            label.ParametersList.Add(new Parameter("value", parameter));
            type.BaseAbstractTypes.Add(contract);
        }

        _ = Add(type, wide);
        _ = Add(type, integer);

        Assert.Equal(2, Emit(type).Count(line => line == "return Add(((long)(1)));"));
    }

    private AbstractType Contract(string name)
    {
        var contract = fragment.Abstract(name);
        _ = Label(contract, Add(contract, wide, answered: false), HandBuiltModel.Literal(integer, 1L));
        return contract;
    }

    private Method Label(AbstractType contract, Method slot, params Expression[] arguments)
    {
        return Label(contract, slot, onThis: false, arguments);
    }

    private Method Label(AbstractType contract, Method slot, bool onThis, params Expression[] arguments)
    {
        var receiver = onThis ? new ThisExpression(HandBuiltModel.Node(), contract) : null;
        var label = new Method(onThis ? "LabelThis" : "Label", integer, [], DeclarationFragments.Public)
        {
            DeclaringType = contract,
            Body = DeclarationFragments.Returning(CloneFragments.Call(slot, receiver, 30, arguments)),
        };
        contract.MethodsList.Add(label);
        return label;
    }

    private Method Add(MemberType owner, ClassType parameter, bool answered = true)
    {
        return Declare(owner, answered, new Parameter("value", parameter));
    }

    private Method Declare(MemberType owner, bool answered, params Parameter[] parameters)
    {
        var method = new Method("Add", integer, [.. parameters], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Body = answered ? DeclarationFragments.Returning(HandBuiltModel.Literal(integer, 4L)) : null,
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private Indexer Item(MemberType owner, ClassType parameter)
    {
        var indexer = new Indexer(integer, [new Parameter("index", parameter)], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor
            {
                Accessibility = Accessibility.Public,
                Body = owner is AbstractType ? null : DeclarationFragments.Returning(HandBuiltModel.Literal(integer, 5L)),
            },
        };
        owner.IndexersList.Add(indexer);
        return indexer;
    }

    private List<string> Emit(MemberType type)
    {
        var (writer, diagnostics, anyEmitted) = (new CSharpWriter(), new DiagnosticBag(), false);
        TypeEmitter.Emit(type, ConstraintClosureMap.Build(fragment.Built.Model, diagnostics), fragment.Built.Model.VariadicUses, writer, diagnostics, ref anyEmitted);
        Assert.Empty(diagnostics.ToImmutableArray());
        return [.. writer.ToString().Split('\n').Select(line => line.Trim())];
    }
}