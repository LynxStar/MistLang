using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class SlotFillerPreferenceDecisionTests
{
    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AClosedSlotPrefersTheKnownAnswerOverAnUnresolvedInheritedOverload(bool fallbackFirst)
    {
        var integer = built.Type("Int32");
        var contract = new AbstractType("IApply<>", "Probe", new Scope(null), null, null);
        var t = new TypeParameter("T", 0, contract.Scope, contract);
        contract.TypeParametersList.Add(t);
        var slot = new Method("Apply", integer, [new Parameter("value", t)], DeclarationFragments.Public) { DeclaringType = contract };
        var slotClosing = TypeSubstitution.ForParameters([t], [integer]);

        var owner = HandBuiltModel.Class("Base<,>");
        var u = new TypeParameter("U", 0, owner.Scope, owner);
        var v = new TypeParameter("V", 1, owner.Scope, owner);
        owner.TypeParametersList.AddRange([u, v]);
        var sourceClosing = TypeSubstitution.ForParameters([u, v], [integer, ErrorType.Instance]);
        var exact = new ConformanceAnalyzer.Filler(
            new Method("Apply", integer, [new Parameter("value", u)], DeclarationFragments.Public) { DeclaringType = owner }, null, null, sourceClosing);
        var fallback = new ConformanceAnalyzer.Filler(
            new Method("Apply", integer, [new Parameter("value", v)], DeclarationFragments.Public) { DeclaringType = owner }, null, null, sourceClosing);

        Assert.Collection(
            SlotSignatures.ExactFirst(fallbackFirst ? [fallback, exact] : [exact, fallback], slot, slotClosing, built.Interner),
            candidate => Assert.Same(exact, candidate),
            candidate => Assert.Same(fallback, candidate));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnExpandedSlotPrefersAnAnswerKnownAtEveryPackPosition(bool fallbackFirst)
    {
        var integer = built.Type("Int32");
        var text = built.Type("String");
        var contract = new AbstractType("IApply<>", "Probe", new Scope(null), null, null);
        var pack = new TypeParameter("TArgs", 0, contract.Scope, contract) { PackKind = TypePackKind.Unbracketed };
        contract.TypeParametersList.Add(pack);
        var slot = new Method(
            "Apply", integer,
            [new Parameter("args", new TupleType([new SpreadType(pack)])) { IsFlattened = true }],
            DeclarationFragments.Public)
        {
            DeclaringType = contract
        };
        var slotClosing = TypeSubstitution.ForParameters([pack], [built.Interner.LiftPack(built.Type("Type"), new TypePackValue([integer, text]))]);

        var owner = HandBuiltModel.Class("Applier");
        var exact = new ConformanceAnalyzer.Filler(
            new Method("Apply", integer, [new Parameter("first", integer), new Parameter("second", text)], DeclarationFragments.Public) { DeclaringType = owner },
            null, null, TypeSubstitution.Empty);
        var fallback = new ConformanceAnalyzer.Filler(
            new Method("Apply", integer, [new Parameter("first", integer), new Parameter("second", ErrorType.Instance)], DeclarationFragments.Public) { DeclaringType = owner },
            null, null, TypeSubstitution.Empty);

        Assert.Collection(
            SlotSignatures.ExactFirst(fallbackFirst ? [fallback, exact] : [exact, fallback], slot, slotClosing, built.Interner),
            candidate => Assert.Same(exact, candidate),
            candidate => Assert.Same(fallback, candidate));
    }
}