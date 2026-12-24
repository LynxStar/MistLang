using Mist.Backends.CSharpTranspiler.Lowering;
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
public sealed class ErasedAnswerClosingTests
{
    private readonly HandBuiltSlots slots = new();
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);

    [Fact]
    public void ACallOfADefaultItsClassKeepsOnlyForItsClosingIsWrittenThroughThatClosing()
    {
        var first = Default("IA", slots.ArrayOf(slots.Literal(2)));
        var second = Default("IB", slots.ArrayOf(slots.Literal(3)));
        var listing = new ClassType("Listing", "Probe", new Scope(null), null, null) { Assembly = Source };
        listing.BaseAbstractTypes.AddRange([first, second]);
        var derived = new ClassType("Derived", "Probe", new Scope(null), null, null) { Assembly = Source, BaseType = listing };
        derived.MethodsList.Add(new Method("Go", slots.Int, [new Parameter("a", slots.ArrayOf(slots.Literal(2)))], Public) { DeclaringType = derived, Scope = derived.Scope });

        Assert.Same(second, ErasedAnswers.Closing(derived, second.MethodsList[0]));
        Assert.Null(ErasedAnswers.Closing(derived, first.MethodsList[0]));
    }

    private AbstractType Default(string name, IMistType taken)
    {
        var contract = new AbstractType(name, "Probe", new Scope(null), null, null) { Assembly = Source };
        contract.MethodsList.Add(new Method("Go", slots.Int, [new Parameter("a", taken)], Public)
        {
            DeclaringType = contract,
            Scope = contract.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(slots.Int, 2L), slots.Int)),
        });
        return contract;
    }
}