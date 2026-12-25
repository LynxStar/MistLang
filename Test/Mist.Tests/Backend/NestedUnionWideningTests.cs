using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// A type is widened to assembly access by closing <c>Outer.Other</c> with <c>Root</c>'s private <c>Secret</c>: that
/// copy moves to <c>Root</c>, and its body creates the type.
/// </summary>
[Trait("Tier", "2")]
public sealed class NestedUnionWideningTests
{
    private const string InPlace = "Refusal.Root.Outer.Middle.Inner__";
    private const string Moved = "Refusal.Root.Outer.__MistUnion";

    private readonly DeclarationFragments source = new();
    private readonly ClassType root;
    private readonly ClassType outer;
    private ClassType middle;
    private readonly ClassType hidden;
    private readonly ClassType shown;
    private ClassType inner;

    public NestedUnionWideningTests()
    {
        root = Declare("Root");
        outer = Declare("Outer", root);
        middle = Declare("Middle", outer);
        hidden = Declare("Hidden", outer, Accessibility.Private);
        shown = Declare("Shown", outer, Accessibility.Protected);
        inner = Declare("Inner<,>", middle);
        var unit = new CompilationUnit { SourcePath = "root.mist" };
        unit.Types.Add(root);
        source.Built.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        Store(inner, Parameter(inner, "A"), Accessibility.Private);
        _ = Parameter(inner, "B");
    }

    [Theory]
    [InlineData(Accessibility.Public, Accessibility.Public, true, InPlace)]
    [InlineData(Accessibility.Public, Accessibility.Public, false, Moved)]
    [InlineData(Accessibility.Protected, Accessibility.Public, true, Moved)]
    [InlineData(Accessibility.Protected, Accessibility.Internal, true, InPlace)]
    public void AWidenedProtectedArgumentMovesOnlyACopyThatExposesItBeyondTheAssembly(
        Accessibility copyAccess, Accessibility memberAccess, bool widened, string prefix)
    {
        inner.Modifiers = Public with { Accessibility = copyAccess };
        AddMethod(inner, inner.TypeParametersList[1], memberAccess);
        Widen(widened ? shown : hidden);
        var copy = Close(inner, hidden, shown);

        using var specialization = UnionSpecialization.Enter(source.Built.Model, new DiagnosticBag());

        Assert.StartsWith(prefix, TypeNameEmitter.Emit(copy), StringComparison.Ordinal);
        Assert.Equal(widened, UnionSpecialization.GrantsAssemblyAccess(shown));
    }

    [Fact]
    public void AProtectedCopyInATypeOfTheAssemblysOwnStaysBesideAWidenedArgument()
    {
        root.Modifiers = Public with { Accessibility = Accessibility.Internal };
        inner.Modifiers = Public with { Accessibility = Accessibility.Protected };
        AddMethod(inner, inner.TypeParametersList[1], Accessibility.Public);
        Widen(shown);
        var copy = Close(inner, hidden, shown);

        using var specialization = UnionSpecialization.Enter(source.Built.Model, new DiagnosticBag());

        Assert.StartsWith(InPlace, TypeNameEmitter.Emit(copy), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, InPlace)]
    [InlineData(false, Moved)]
    public void AWidenedConstructorConstraintInputLeavesTheCopyInPlace(bool widened, string prefix)
    {
        ConstrainNestedToConstructorTaking(inner.TypeParametersList[0]);
        Widen(widened ? hidden : shown);
        var copy = Close(inner, hidden, shown);

        using var specialization = UnionSpecialization.Enter(source.Built.Model, new DiagnosticBag());

        Assert.StartsWith(prefix, TypeNameEmitter.Emit(copy), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Accessibility.Protected, Moved)]
    [InlineData(Accessibility.Internal, InPlace)]
    public void ACopyThatCouldStayStillMovesWhenAMemberReachableBeyondTheAssemblyExposesIt(Accessibility access, string prefix)
    {
        ConstrainNestedToConstructorTaking(inner.TypeParametersList[0]);
        Widen(shown);
        var copy = Close(inner, shown, source.Built.Type("Int32"));
        AddMethod(outer, copy, access);

        using var specialization = UnionSpecialization.Enter(source.Built.Model, new DiagnosticBag());

        Assert.StartsWith(prefix, TypeNameEmitter.Emit(copy), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "Refusal.Root.Outer.Middle.Leaf__")]
    [InlineData(false, Moved)]
    public void AHelperMovesOnlyWithACopyThatMoves(bool widened, string prefix)
    {
        AddMethod(inner, inner.TypeParametersList[1], Accessibility.Public);
        Widen(widened ? shown : hidden);
        var leaf = Declare("Leaf<>", middle, Accessibility.Private);
        Store(leaf, Parameter(leaf, "P"), Accessibility.Public);
        var helper = Close(leaf, source.Built.Type("Int32"));
        AddMethod(inner, source.Built.Type("Int32"), Accessibility.Public, creates: helper);
        _ = Close(inner, hidden, shown);

        using var specialization = UnionSpecialization.Enter(source.Built.Model, new DiagnosticBag());

        Assert.StartsWith(prefix, TypeNameEmitter.Emit(helper), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void AContainerThatConfinesTheExposedArgumentKeepsTheCopy(bool overPrivate, bool overProtected, bool stays)
    {
        StoreContainerParameter();
        AddMethod(inner, inner.TypeParametersList[1], Accessibility.Public);
        var container = Close(middle, overPrivate ? hidden : overProtected ? shown : source.Built.Type("Int32"));
        var copy = CloseWithin(container, hidden, shown);

        using var specialization = UnionSpecialization.Enter(source.Built.Model, new DiagnosticBag());

        AssertStays(stays, container, copy);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AContainerThatConfinesAConstructorConstraintInputKeepsTheCopy(bool confines)
    {
        StoreContainerParameter();
        ConstrainNestedToConstructorTaking(inner.TypeParametersList[0]);
        var container = Close(middle, confines ? hidden : source.Built.Type("Int32"));
        var copy = CloseWithin(container, hidden, source.Built.Type("Int32"));

        using var specialization = UnionSpecialization.Enter(source.Built.Model, new DiagnosticBag());

        AssertStays(confines, container, copy);
    }

    [Fact]
    public void AProtectedContainerInADerivedTypeConfinesTheInheritedArgument()
    {
        middle = Declare("Box<>", Declare("Derived", outer));
        ((ClassType)middle.DeclaringType!).BaseType = outer;
        inner = Declare("Inner<,>", middle);
        Store(inner, Parameter(inner, "A"), Accessibility.Private);
        _ = Parameter(inner, "B");
        Store(middle, Parameter(middle, "M"), Accessibility.Public);
        AddMethod(inner, inner.TypeParametersList[1], Accessibility.Public);
        var container = Close(middle, shown);
        var copy = CloseWithin(container, hidden, shown);

        using var specialization = UnionSpecialization.Enter(source.Built.Model, new DiagnosticBag());

        AssertStays(stays: true, container, copy);
    }

    [Fact]
    public void ACopyStaysInAContainerWhoseOwnMoveConfinesIt()
    {
        Store(middle, Parameter(middle, "M"), Accessibility.Private);
        AddMethod(middle, Parameter(middle, "K"), Accessibility.Public);
        AddMethod(inner, inner.TypeParametersList[1], Accessibility.Public);
        var container = Close(middle, hidden, shown);
        var copy = CloseWithin(container, hidden, shown);

        using var specialization = UnionSpecialization.Enter(source.Built.Model, new DiagnosticBag());

        AssertStays(stays: true, container, copy);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWidenedContainerNoLongerConfinesTheCopy(bool widened)
    {
        StoreContainerParameter(Accessibility.Private);
        AddMethod(inner, inner.TypeParametersList[1], Accessibility.Public);
        var container = Close(middle, hidden);
        var copy = CloseWithin(container, source.Built.Type("Int32"), shown);
        Widen(widened ? container : source.Built.Type("Int32"));

        using var specialization = UnionSpecialization.Enter(source.Built.Model, new DiagnosticBag());

        AssertStays(!widened, container, copy);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACopyInsideAWidenedDeclarationGrantsTheProtectedArgumentItExposes(bool widened)
    {
        var holder = Declare("Holder", outer, Accessibility.Protected);
        inner = Declare("Inner<,>", Declare("Within", holder));
        Store(inner, Parameter(inner, "A"), Accessibility.Private);
        AddMethod(inner, Parameter(inner, "B"), Accessibility.Public);
        Widen(widened ? holder : source.Built.Type("Int32"));
        _ = Close(inner, hidden, shown);

        using var specialization = UnionSpecialization.Enter(source.Built.Model, new DiagnosticBag());

        Assert.Equal(widened, UnionSpecialization.GrantsAssemblyAccess(shown));
    }

    [Theory]
    [InlineData(Accessibility.Public, "private protected ")]
    [InlineData(Accessibility.Internal, "protected ")]
    public void ACopyThatExposesProtectedTypesOfTwoOwnersIsReachableOnlyInTheAssembly(Accessibility access, string modifier)
    {
        root.Modifiers = Public with { Accessibility = access };
        var near = Declare("Near", middle, Accessibility.Protected);
        var union = source.Built.Interner.GetOrCreateUnionType([.. inner.TypeParametersList, source.Built.Type("String")]);
        inner.FieldsList.Add(new Field("Either", union, OwnershipKind.Unrestricted, Public) { DeclaringType = inner });
        _ = Close(inner, near, shown);

        using var specialization = UnionSpecialization.Enter(source.Built.Model, new DiagnosticBag());
        using var carriers = UnionCarriers.Enter(source.Built.Interner.UnionTypes.Where(candidate => !CSharpEmitterV2.IsOpen(candidate)).ToList());
        var emitted = Emit(outer);

        Assert.Contains($"    {modifier}class __MistUnion", emitted, StringComparison.Ordinal);
        Assert.Contains($"    {modifier}readonly struct Union_", emitted, StringComparison.Ordinal);
        Assert.Contains("protected internal class Near", emitted, StringComparison.Ordinal);
        Assert.Contains("    protected class Shown", emitted, StringComparison.Ordinal);
    }

    private static string Emit(ClassType type)
    {
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        var anyEmitted = false;
        TypeEmitter.Emit(type, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, diagnostics, ref anyEmitted);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private ClassType Declare(string name, ClassType? declaring = null, Accessibility access = Accessibility.Public)
    {
        var type = source.Class(name, declaring, access);
        _ = source.Built.Model.RegisterType(type);
        return type;
    }

    private void Widen(IMistType type)
    {
        var other = Declare("Other<>", outer);
        Store(other, Parameter(other, "Q"), Accessibility.Public);
        AddMethod(other, source.Built.Type("Int32"), Accessibility.Public, creates: type);
        _ = Close(other, Declare("Secret", root, Accessibility.Private));
    }

    private void ConstrainNestedToConstructorTaking(TypeParameter input)
    {
        Parameter(Declare("Nested<>", inner), "U").ConstraintsList.Add(new ConstructorConstraint([input]));
    }

    private ConstructedType Close(ClassType definition, params IMistType[] arguments)
    {
        return source.Built.Interner.GetOrCreateConstructedType(definition, arguments);
    }

    private void StoreContainerParameter(Accessibility access = Accessibility.Public)
    {
        Store(middle, Parameter(middle, "M"), access);
    }

    private ConstructedType CloseWithin(ConstructedType container, params IMistType[] arguments)
    {
        return source.Built.Interner.GetOrCreateConstructedType(inner, arguments, container);
    }

    private static void AssertStays(bool stays, ConstructedType container, ConstructedType copy)
    {
        var holder = TypeNameEmitter.Emit(container);
        Assert.Equal(stays, TypeNameEmitter.Emit(copy).StartsWith($"{holder}.Inner__", StringComparison.Ordinal));
    }

    private void AddMethod(ClassType owner, IMistType parameter, Accessibility access, IMistType? creates = null)
    {
        var integer = source.Built.Type("Int32");
        var result = new ReturnStatement(HandBuiltModel.Literal(integer, 1), integer);
        owner.MethodsList.Add(new Method($"Pick{owner.MethodsList.Count}", integer, [new Parameter("value", parameter)], Public with { Accessibility = access })
        {
            DeclarationNode = HandBuiltModel.Node(),
            DeclaringType = owner,
            Body = creates is null ? HandBuiltModel.Block(result)
                : HandBuiltModel.Block(new ExpressionStatement(new NewExpression(HandBuiltModel.Node(), creates, [], null, [], [])), result),
        });
    }

    private void Store(ClassType owner, TypeParameter parameter, Accessibility access)
    {
        var union = source.Built.Interner.GetOrCreateUnionType([parameter, source.Built.Type("String")]);
        owner.FieldsList.Add(new Field(parameter.Name, union, OwnershipKind.Unrestricted, Public with { Accessibility = access }) { DeclaringType = owner });
    }

    private static TypeParameter Parameter(MemberType owner, string name)
    {
        var parameter = new TypeParameter(name, owner.TypeParametersList.Count, owner.Scope, owner);
        owner.TypeParametersList.Add(parameter);
        return parameter;
    }
}