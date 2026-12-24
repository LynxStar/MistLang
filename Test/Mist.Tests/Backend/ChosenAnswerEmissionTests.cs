using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ChosenAnswerEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);

    [Fact]
    public void ADerivedClassAnswersWithItsPromotedMemberWhereCSharpWouldKeepTheBasesCopyOfTheDefault()
    {
        var contract = Contract("IReader");
        Default(contract, "Read", slots.Int);
        var leaf = Class("Leaf", contract);
        var kid = Class("Kid");
        kid.BaseType = leaf;
        slots.Refinements.Built.Model.TaskDrops.RecordDrop(Member(kid, "Read", slots.Int));

        Assert.Equal("int Probe.IReader.Read() => this.Read().GetAwaiter().GetResult();", Emit(kid, [contract]));
    }

    [Fact]
    public void ASlotIsForwardedToTheInheritedMemberPastANearerOneCSharpSpellsAlike()
    {
        var two = slots.ArrayOf(slots.Literal(2));
        var contract = Contract("IDef");
        Member(contract, "Go", slots.Int).ParametersList.Add(new Parameter("v", two));
        var parent = Class("Parent");
        Member(parent, "Go", slots.Int).ParametersList.Add(new Parameter("v", two));
        var derived = Class("Derived", contract);
        derived.BaseType = parent;
        Member(derived, "Go", slots.Int).ParametersList.Add(new Parameter("v", slots.ArrayOf(slots.Literal(3))));

        Assert.Equal("int Probe.IDef.Go(int[] v) => ((Probe.Parent)this).Go(v);", Emit(derived, []));
    }

    [Fact]
    public void ADerivedClassAnswersASlotThatCarriesItsAbstractsValueAsAHiddenParameter()
    {
        var contract = (AbstractType)HandBuiltSlots.Generic(Contract("IV<>"), "N", slots.Int);
        TypeParameterDomainResolver.ProjectValues(contract);
        Default(contract, "A", slots.Int);
        var closing = slots.Closed(contract, slots.Literal(2));
        var leaf = Class("Leaf");
        leaf.BaseAbstractTypes.Add(closing);
        var kid = Class("Kid");
        kid.BaseType = leaf;
        _ = Member(kid, "A", slots.Int);
        using var routes = SlotRoutes.Enter([contract.TypeParametersList[0]]);
        using var store = SlotPredicates.Enter(new SlotRefinements());

        Assert.Equal("int Probe.IV.A(int __N) => this.A();", Emit(kid, [closing]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMemberCSharpTakesByItselfIsNotForwarded(bool inherited)
    {
        var contract = Contract("IReader");
        _ = Member(contract, "Read", slots.Int);
        var parent = Class("Parent");
        var reader = Class("Reader", contract);
        reader.BaseType = parent;
        _ = Member(inherited ? parent : reader, "Read", slots.Int);

        Assert.Empty(Emit(reader, []));
    }

    [Fact]
    public void ASlotADispatcherAlreadyAnswersIsNotForwardedAgain()
    {
        var contract = Contract("IReader");
        Default(contract, "Read", slots.Int);
        var leaf = Class("Leaf", contract);
        var kid = Class("Kid");
        kid.BaseType = leaf;
        slots.Refinements.Built.Model.TaskDrops.RecordDrop(Member(kid, "Read", slots.Int));

        Assert.Empty(Emit(kid, [contract], [(contract.MethodsList[0], "")]));
    }

    [Fact]
    public void ASlotOfAnAbstractTheProgramDidNotWriteIsLeftToItsOwnEmitter()
    {
        var contract = new AbstractType("IReader", "Probe", new Scope(null), null, null) { Assembly = new MistAssembly("Clr", MistAssemblyKind.Ambient) };
        Default(contract, "Read", slots.Int);
        var leaf = Class("Leaf", contract);
        var kid = Class("Kid");
        kid.BaseType = leaf;
        slots.Refinements.Built.Model.TaskDrops.RecordDrop(Member(kid, "Read", slots.Int));

        Assert.Empty(Emit(kid, [contract]));
    }

    private string Emit(ClassType type, IReadOnlyList<IMistType> reimplemented, IReadOnlyCollection<(Method Slot, string Signature)>? dispatchers = null)
    {
        var writer = new CSharpWriter();
        var any = false;
        using(AsyncPromotion.Enter(slots.Refinements.Built.Model))
        {
            ChosenAnswerEmitter.Emit(type, 0, writer, new DiagnosticBag(), ref any, dispatchers ?? [], reimplemented, uses: null);
        }

        return writer.ToString().Trim();
    }

    private static AbstractType Contract(string name)
    {
        return new AbstractType(name, "Probe", new Scope(null), null, null) { Assembly = Source };
    }

    private static ClassType Class(string name, AbstractType? contract = null)
    {
        var type = HandBuiltModel.Class(name);
        type.Assembly = Source;
        if(contract is not null)
        {
            type.BaseAbstractTypes.Add(contract);
        }

        return type;
    }

    private static void Default(AbstractType contract, string name, IMistType result)
    {
        contract.MethodsList.Add(new Method(name, result, [], Public)
        {
            DeclaringType = contract,
            Scope = contract.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(result, 2L), result)),
        });
    }

    private static Method Member(MemberType owner, string name, IMistType result)
    {
        var method = new Method(name, result, [], Public) { DeclaringType = owner, Scope = owner.Scope };
        owner.MethodsList.Add(method);
        return method;
    }
}