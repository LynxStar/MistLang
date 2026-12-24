using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class ErasedSlotBaseDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType box;
    private readonly ClassType pair;
    private readonly AbstractType shape;

    public ErasedSlotBaseDecisionTests()
    {
        box = Generic(HandBuiltModel.Class("Box<>"), "T");
        pair = Generic(HandBuiltModel.Class("Pair<,>"), "A", "B");
        shape = Generic(new AbstractType("IShape<>", "Probe", new Scope(null), null, null), "T");
    }

    [Fact]
    public void AClosingWithUnknownAtEveryTypeParameterIsAskedOfAClassAndAnAbstract()
    {
        Assert.NotNull(SlotBases.Asked(slots.Closed(box, UnknownType.Instance)));
        Assert.NotNull(SlotBases.Asked(slots.Closed(pair, UnknownType.Instance, UnknownType.Instance)));
        Assert.NotNull(SlotBases.Asked(slots.Closed(shape, UnknownType.Instance)));
    }

    [Fact]
    public void AClosingThatKeepsAnArgumentOrHoldsUnknownDeeperIsNotAsked()
    {
        Assert.Null(SlotBases.Asked(slots.Closed(box, slots.Int)));
        Assert.Null(SlotBases.Asked(slots.Closed(pair, slots.Int, UnknownType.Instance)));
        Assert.Null(SlotBases.Asked(slots.Closed(box, slots.Closed(box, UnknownType.Instance))));
    }

    [Fact]
    public void ADeclarationAnotherAssemblySuppliesIsNotAsked()
    {
        var supplied = Generic(HandBuiltModel.Class("List<>"), "T");
        supplied.Assembly = new MistAssembly("System", MistAssemblyKind.Ambient);

        Assert.Null(SlotBases.Asked(slots.Closed(supplied, UnknownType.Instance)));
    }

    [Fact]
    public void ADeclarationCopiedPerClosingIsNotAskedWhileItIsWithheld()
    {
        var view = slots.Closed(box, UnknownType.Instance);

        using(SlotBases.Withholding([box]))
        {
            Assert.Null(SlotBases.Asked(view));
            Assert.NotNull(SlotBases.Asked(slots.Closed(shape, UnknownType.Instance)));
        }

        Assert.NotNull(SlotBases.Asked(view));
    }

    [Fact]
    public void AViewEntersAnAbstractViewThatKeepsItsOwnSpellingThroughACast()
    {
        var view = slots.Closed(box, UnknownType.Instance);
        var shown = slots.Closed(shape, UnknownType.Instance);

        using(SlotBases.Enter([box], []))
        {
            Assert.Equal("Probe.IShape<object>", BodyEmitter.BaseEntering(view, shown));
        }
    }

    [Fact]
    public void TheBaseOfADeclarationWithoutDependentSlotsTakesNoTypeArguments()
    {
        using(SlotBases.Enter([box, pair], []))
        {
            Assert.Equal("Boxǀ1ǀAny", SlotBases.Declared(box));
            Assert.Equal("Pairǀ2ǀAny", SlotBases.Declared(pair));
            Assert.Equal("Probe.Pairǀ2ǀAny", SlotBases.Spelled(slots.Closed(pair, UnknownType.Instance, UnknownType.Instance)));
        }
    }

    [Fact]
    public void TheBaseReadsEveryTypeParameterAsUnknown()
    {
        var read = BaseMembers.Unknown(pair).Apply(slots.Closed(pair, pair.TypeParametersList[0], pair.TypeParametersList[1]), interner: null);

        Assert.Equal([UnknownType.Instance, UnknownType.Instance], Assert.IsType<ConstructedType>(read).TypeArguments);
        Assert.True(BaseMembers.IsSlotted(box, box.TypeParametersList[0], path: null));
        Assert.False(BaseMembers.IsSlotted(box, slots.Int, path: null));
    }

    [Fact]
    public void AViewIsSpelledAsTheBaseAndTheClassIsNamedWhereCSharpNeedsOne()
    {
        var view = slots.Closed(box, UnknownType.Instance);
        var over = slots.Closed(pair, view, slots.Int);

        using(SlotBases.Enter([box], []))
        {
            Assert.Equal("Probe.Boxǀ1ǀAny", TypeNameEmitter.Emit(view));
            Assert.Equal("Probe.Box<object>", TypeNameEmitter.EmitNamed(view));
            Assert.Equal("Probe.Box<object>", TypeNameEmitter.EmitBase(view));
            Assert.Equal("Probe.Pair<Probe.Boxǀ1ǀAny, int>", TypeNameEmitter.EmitBase(over));
            Assert.Equal(TypeNameEmitter.Dynamic, TypeNameEmitter.Emit(over));
        }

        Assert.Equal(TypeNameEmitter.Dynamic, TypeNameEmitter.Emit(view));
    }

    [Fact]
    public void AClassReachingAnErasedAbstractAtTwoClosingsAnswersItOnce()
    {
        var both = HandBuiltModel.Class("Both");
        both.BaseAbstractTypes.Add(slots.Closed(shape, slots.Int));
        both.BaseAbstractTypes.Add(slots.Closed(shape, slots.Refinements.String));
        var asked = new HashSet<MemberType>([shape], ReferenceEqualityComparer.Instance);

        Assert.Equal(2, Assert.Single(SlotBases.AnsweredTwice(both, asked, null)).Closings.Count);
    }

    [Fact]
    public void AViewEntersATypeParameterItFillsWithoutACast()
    {
        var view = slots.Closed(box, UnknownType.Instance);

        using(SlotBases.Enter([box], []))
        {
            Assert.Null(BodyEmitter.BaseEntering(view, new TypeParameter("U", 0, new Scope(null), null!)));
            Assert.Equal("Probe.Box<int>", BodyEmitter.BaseEntering(view, slots.Closed(box, slots.Int)));
        }
    }

    [Fact]
    public void AFunctionReadThroughAViewIsAValueCSharpBindsAtRunTimeAndANumberIsNot()
    {
        var view = slots.Closed(box, UnknownType.Instance);

        using(SlotBases.Enter([box], []))
        {
            Assert.True(DynamicOperands.Is(Call(view, "Fn", new FunctionType([], box.TypeParametersList[0]), new FunctionType([], UnknownType.Instance))));
            Assert.False(DynamicOperands.Is(Call(view, "Size", slots.Int, slots.Int)));
        }
    }

    private InvocationExpression Call(ConstructedType view, string name, IMistType declared, IMistType read)
    {
        var method = new Method(name, declared, [], default) { DeclaringType = box };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(view, "b"), name, read);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [], read, method, parameterTypes: null);
    }

    private static TDeclared Generic<TDeclared>(TDeclared declared, params string[] parameters)
        where TDeclared : MemberType
    {
        foreach(var name in parameters)
        {
            declared.TypeParametersList.Add(new TypeParameter(name, declared.TypeParametersList.Count, declared.Scope, declared));
        }

        return declared;
    }
}