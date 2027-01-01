using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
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

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, true)]
    [InlineData(true, true, false, false)]
    [InlineData(false, false, true, true)]
    [InlineData(true, false, true, false)]
    public void AnOverloadApartInItsConstraintFillsTheSlotOnlyFromTheTypeThatListsTheAbstractAgain(
        bool constrained, bool relists, bool tailRelists, bool own)
    {
        var fragment = new DeclarationFragments();
        var (contract, first, second) = (fragment.Abstract("IShow"), fragment.Abstract("IFirst"), fragment.Abstract("ISecond"));
        var (root, leaf, tail) = (fragment.Struct("Root"), fragment.Struct("Leaf"), fragment.Struct("Tail"));
        (leaf.BaseType, tail.BaseType) = (root, leaf);
        root.BaseAbstractTypes.Add(contract);
        leaf.BaseAbstractTypes.AddRange(relists ? [contract] : []);
        tail.BaseAbstractTypes.AddRange(tailRelists ? [contract] : []);
        var slot = declare(contract, first);
        var (inherited, declared) = (declare(root, first), declare(leaf, constrained ? second : null));
        var fillers = ConformanceAnalyzer.Fillers(tail).ToList();

        var expected = own ? declared : inherited;
        Assert.Same(expected, ConformanceAnswers.Method(CloneDerivation.Empty, slot, TypeSubstitution.Empty, fillers, mappings: null, fragment.Built.Interner)?.Member);
        Assert.Same(expected, ConformanceAnswers.Forwarded(CloneDerivation.Empty, slot, TypeSubstitution.Empty, fillers)?.Method);

        Method declare(MemberType owner, AbstractType? bound)
        {
            var item = new TypeParameter("T", 0, owner.Scope, null);
            item.ConstraintsList.AddRange(bound is null ? [] : [new TypeConstraint(bound)]);
            var method = DeclarationFragments.Method(owner, "Show", fragment.Built.Type("String"), item);
            method.TypeParametersList.Add(item);
            return method;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ListingAnotherClosingLeavesTheInheritedOneItsAnswer(bool sameClosing)
    {
        var fragment = new DeclarationFragments();
        var (integer, text) = (fragment.Built.Type("Int32"), fragment.Built.Type("String"));
        var (contract, bound) = (fragment.Abstract("IShow"), fragment.Abstract("IFirst"));
        var u = DeclarationFragments.Parameter(contract, contract.Scope, "U");
        var (root, leaf) = (fragment.Struct("Root"), fragment.Struct("Leaf"));
        leaf.BaseType = root;
        root.BaseAbstractTypes.Add(new ConstructedType(contract, [integer]));
        leaf.BaseAbstractTypes.Add(new ConstructedType(contract, [sameClosing ? integer : text]));
        var (slot, inherited, own) = (declare(contract, true), declare(root, true), declare(leaf, false));

        var answer = ConformanceAnswers.Method(CloneDerivation.Empty,
            slot, TypeSubstitution.ForParameters([u], [integer]), ConformanceAnalyzer.Fillers(leaf).ToList(), mappings: null, fragment.Built.Interner);

        Assert.Same(sameClosing ? own : inherited, answer?.Member);

        Method declare(MemberType owner, bool constrained)
        {
            var item = new TypeParameter("T", 0, owner.Scope, null);
            item.ConstraintsList.AddRange(constrained ? [new TypeConstraint(bound)] : []);
            var method = DeclarationFragments.Method(owner, "Show", text, item);
            method.TypeParametersList.Add(item);
            return method;
        }
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void AQualifiedMemberKeepsTheSlotFromAnOverloadThatLeavesItToAnInheritedMethod(bool strengthened, bool hasInherited, bool kept)
    {
        var fragment = new DeclarationFragments();
        var (contract, first, second) = (fragment.Abstract("IShow"), fragment.Abstract("IFirst"), fragment.Abstract("ISecond"));
        var (root, leaf) = (fragment.Class("Root"), fragment.Class("Leaf"));
        leaf.BaseType = root;
        root.BaseAbstractTypes.Add(contract);
        leaf.BaseAbstractTypes.Add(contract);
        var slot = declare(contract, first);
        var qualified = declare(root, first, contract);
        _ = hasInherited ? declare(root, first) : null;
        _ = declare(leaf, strengthened ? second : null);

        var answer = QualifiedAnswers.Method(CloneDerivation.Empty, leaf, contract, slot, TypeSubstitution.Empty, fragment.Built.Interner);

        Assert.Same(kept ? qualified : null, answer);

        Method declare(MemberType owner, AbstractType? bound, AbstractType? closing = null)
        {
            var item = new TypeParameter("T", 0, owner.Scope, null);
            item.ConstraintsList.AddRange(bound is null ? [] : [new TypeConstraint(bound)]);
            var method = new Method("Show", fragment.Built.Type("String"), [new Parameter("value", item)], DeclarationFragments.Public)
            {
                DeclarationNode = HandBuiltModel.Node(20),
                DeclaringType = owner,
                ImplementedClosing = closing,
            };
            method.TypeParametersList.Add(item);
            owner.MethodsList.Add(method);
            return method;
        }
    }
}