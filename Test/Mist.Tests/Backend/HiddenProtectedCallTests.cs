using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class HiddenProtectedCallTests
{
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);
    private static readonly MemberModifiers Inherited = new() { Accessibility = Accessibility.Protected };

    private readonly HandBuiltModel built = new();
    private readonly ClassType native = HandBuiltModel.Class("Native");
    private readonly ClassType bag;

    public HiddenProtectedCallTests()
    {
        native.Assembly = new MistAssembly("Native", MistAssemblyKind.Ambient);
        bag = new ClassType("Bag", "Probe", native.Scope, null, null) { BaseType = native, Assembly = Source };
    }

    [Theory]
    [InlineData("Int64", true)]
    [InlineData("String", false)]
    [InlineData("", false)]
    public void AProjectedMemberIsHiddenOnlyWhereTheClassDeclaresOneThatCouldTakeTheArguments(string own, bool hidden)
    {
        var selected = Method(native, "Int32", Inherited with { IsClrProjected = true });
        if(own.Length > 0)
        {
            _ = Method(bag, own, new MemberModifiers());
        }

        Assert.Equal(hidden, HiddenSlot.IsProtected(bag, selected, [new HiddenSlot.Argument(built.Type("Int32"), MayNarrow: false)]));
    }

    [Fact]
    public void AnOverrideIsHiddenByAnOverloadOfItsOwnClass()
    {
        var slot = Method(native, "Int32", Inherited with { IsClrProjected = true }, NativeSlotKind.Defaulted);
        var selected = Method(bag, "Int32", Inherited);
        _ = Method(bag, "Int64", new MemberModifiers());
        using var filling = NativeSlotFills.Enter([native, bag], built.Interner);

        Assert.True(NativeSlotFills.Fills(selected));
        Assert.True(HiddenSlot.IsProtected(bag, selected, [new HiddenSlot.Argument(built.Type("Int32"), MayNarrow: false)]));
        Assert.False(HiddenSlot.IsProtected(native, slot, [new HiddenSlot.Argument(built.Type("Int32"), MayNarrow: false)]));
    }

    [Theory]
    [InlineData(Accessibility.Public, false)]
    [InlineData(Accessibility.Protected, true)]
    public void AMemberOfAMistBaseIsReachedByAccessorOnlyWhereACastIsRefused(Accessibility accessibility, bool hidden)
    {
        var selected = Method(native, "Int32", new MemberModifiers { Accessibility = accessibility });
        _ = Method(bag, "Int64", new MemberModifiers());

        Assert.Equal(hidden, HiddenSlot.IsProtected(bag, selected, [new HiddenSlot.Argument(built.Type("Int32"), MayNarrow: false)]));
    }

    [Fact]
    public void AHiddenCallAndMethodGroupGoThroughAnAccessorOfTheDeclaringClass()
    {
        var selected = Method(native, "Int32", Inherited with { IsClrProjected = true });
        _ = Method(bag, "Int64", new MemberModifiers());
        using var writing = UnsafeReach.Absorbing(bag, new DiagnosticBag());
        var function = new FunctionType([built.Type("Int32")], built.Type("Int32"));

        Assert.Equal("__Hidden_Probe_Native_Put(this, 1)", BodyEmitter.Render(Call(selected, new MethodReferenceExpression(HandBuiltModel.Node(), selected)), new DiagnosticBag()));
        Assert.Equal("__Hidden_Probe_Native_Put(held, 1)", BodyEmitter.Render(Call(selected, new MemberAccessExpression(
            HandBuiltModel.Node(), Held(), selected.Name, selected.ReturnType)), new DiagnosticBag()));
        Assert.Contains("__Hidden_Probe_Native_Put(__t, __p0)",
            BodyEmitter.Render(new FunctionReferenceExpression(HandBuiltModel.Node(), Held(), selected, function), new DiagnosticBag()), StringComparison.Ordinal);

        var writer = new CSharpWriter();
        UnsafeReach.EmitAbsorbed(writer);
        Assert.Contains("Name = \"Put\")]", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("private static extern int __Hidden_Probe_Native_Put(Probe.Native __target, int value);", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ACallNothingHidesIsWrittenAsItIs()
    {
        var selected = Method(native, "Int32", Inherited with { IsClrProjected = true });
        using var writing = UnsafeReach.Absorbing(bag, new DiagnosticBag());

        Assert.Equal("Put(1)", BodyEmitter.Render(Call(selected, new MethodReferenceExpression(HandBuiltModel.Node(), selected)), new DiagnosticBag()));
        var writer = new CSharpWriter();
        UnsafeReach.EmitAbsorbed(writer);
        Assert.Equal("", writer.ToString());
    }

    [Fact]
    public void AHiddenProtectedIndexerIsReadAndWrittenByAccessor()
    {
        var selected = Indexer(native, "Int32", Inherited);
        _ = Indexer(bag, "Int64", new MemberModifiers());
        using var writing = UnsafeReach.Absorbing(bag, new DiagnosticBag());
        var element = new IndexExpression(HandBuiltModel.Node(), Held(), Literal(1), selected.Type) { Indexer = selected };

        Assert.Equal("__Hidden_Probe_Native_get_Item(held, 1)", BodyEmitter.Render(element, new DiagnosticBag()));
        Assert.Contains("__Hidden_Probe_Native_set_Item(__t, __k, __v)", BodyEmitter.Render(
            new AssignmentExpression(HandBuiltModel.Node(), element, Literal(5), selected.Type), new DiagnosticBag()), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AChangeToAHiddenIndexerKeepsItsOperandOutOfEveryLambda(bool isCoalescing)
    {
        var selected = Indexer(native, "Int32", Inherited);
        _ = Indexer(bag, "Int64", new MemberModifiers());
        var later = new Method("Later", selected.Type, [], new MemberModifiers { IsStatic = true }) { DeclaringType = HandBuiltModel.Class("Program") };
        built.Model.TaskDrops.RecordDrop(later);
        var awaited = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), later), [], selected.Type, later, null);
        using var writing = UnsafeReach.Absorbing(bag, new DiagnosticBag());
        using var promoting = AsyncPromotion.Enter(built.Model);
        var element = new IndexExpression(HandBuiltModel.Node(), Held(), Literal(1), selected.Type) { Indexer = selected };

        var written = BodyEmitter.Render(isCoalescing
            ? new AssignmentExpression(HandBuiltModel.Node(), element, awaited, selected.Type, isCoalescing: true)
            : new CompoundAssignmentExpression(HandBuiltModel.Node(), element, BinaryOperatorKind.Add, awaited, selected.Type, null, IncrementForm.None), new DiagnosticBag());

        Assert.Matches(@"\(in __t, __k, __v\) => __Hidden_Probe_Native_set_Item\(__t, __k, __v\), .*await Later\(\)", written);
        _ = Assert.Single(Regex.Matches(written, "=>"));
    }

    [Fact]
    public void AHiddenIndexerReturningAReferenceIsWrittenThroughIt()
    {
        var selected = Indexer(native, "Int32", Inherited with { IsRef = true });
        _ = Indexer(bag, "Int64", new MemberModifiers());
        using var writing = UnsafeReach.Absorbing(bag, new DiagnosticBag());
        var element = new IndexExpression(HandBuiltModel.Node(), Held(), Literal(1), selected.Type) { Indexer = selected };

        Assert.Equal("__Hidden_Probe_Native_get_Item(held, 1) = 5", BodyEmitter.Render(
            new AssignmentExpression(HandBuiltModel.Node(), element, Literal(5), selected.Type), new DiagnosticBag()));
        var writer = new CSharpWriter();
        UnsafeReach.EmitAbsorbed(writer);
        Assert.Contains("private static extern ref int __Hidden_Probe_Native_get_Item(", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Void", true)]
    [InlineData("Int32", false)]
    public void AConditionalCallThatReturnsNothingTakesABranchSoItsArgumentsStayOutOfALambda(string returned, bool branches)
    {
        var selected = new Method("Put", built.Type(returned), [new Parameter("value", built.Type("Int32"))], Inherited with { IsClrProjected = true })
        {
            DeclaringType = native,
            DeclarationNode = HandBuiltModel.Node(),
        };
        native.MethodsList.Add(selected);
        _ = Method(bag, "Int64", new MemberModifiers());
        using var writing = UnsafeReach.Absorbing(bag, new DiagnosticBag());
        var held = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", new UnionType([bag, built.Type("Void")])));

        Assert.Equal(branches, UnsafeReach.RefusesConditional(
            Call(selected, new MemberAccessExpression(HandBuiltModel.Node(), held, selected.Name, selected.ReturnType, isConditional: true))));
    }

    [Fact]
    public void AHiddenGenericMethodIsHandedTheWitnessItsParameterNeeds()
    {
        var selected = Method(native, "Int32", new MemberModifiers { Accessibility = Accessibility.Protected });
        var made = new TypeParameter("Q", 0, native.Scope, declaringType: null);
        made.ConstraintsList.Add(new ConstructorConstraint([]));
        selected.TypeParametersList.Add(made);
        _ = Method(bag, "Int64", new MemberModifiers());
        using var writing = UnsafeReach.Absorbing(bag, new DiagnosticBag());
        var call = Call(selected, new MethodReferenceExpression(HandBuiltModel.Node(), selected, [HandBuiltModel.Class("Made")]));

        Assert.True(UnsafeReach.PassesWitnesses(call));
        _ = BodyEmitter.Render(call, new DiagnosticBag());
        var writer = new CSharpWriter();
        UnsafeReach.EmitAbsorbed(writer);
        Assert.Matches(@"__Hidden_Probe_Native_Put<Q>\(Probe\.Native __target, System\.Func<Q> \S+, int value\)", writer.ToString());
    }

    private LiteralExpression Literal(long value)
    {
        return HandBuiltModel.Literal(built.Type("Int32"), value);
    }

    private LocalReferenceExpression Held()
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", bag));
    }

    private InvocationExpression Call(Method selected, Expression receiver)
    {
        return new InvocationExpression(HandBuiltModel.Node(), receiver, [Literal(1)], selected.ReturnType, selected, null);
    }

    private Method Method(ClassType owner, string parameter, MemberModifiers modifiers, NativeSlotKind slot = NativeSlotKind.None)
    {
        var method = new Method("Put", built.Type("Int32"), [new Parameter("value", built.Type(parameter))], modifiers)
        {
            DeclaringType = owner,
            SlotKind = slot,
            DeclarationNode = HandBuiltModel.Node(),
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private Indexer Indexer(ClassType owner, string parameter, MemberModifiers modifiers)
    {
        var indexer = new Indexer(built.Type("Int32"), [new Parameter("at", built.Type(parameter))], modifiers)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { Accessibility = modifiers.Accessibility },
            Setter = new PropertyAccessor { Accessibility = modifiers.Accessibility },
        };
        owner.IndexersList.Add(indexer);
        return indexer;
    }
}