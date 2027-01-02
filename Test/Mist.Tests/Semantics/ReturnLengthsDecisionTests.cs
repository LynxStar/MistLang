using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ReturnLengthsDecisionTests
{
    private static readonly ParameterModifier Readonly = new(IsReadonly: true, IsRef: false, OwnershipKind.Unrestricted);

    private readonly BindingFragments f = new();
    private readonly ClassType array;
    private readonly IMistType int32;

    public ReturnLengthsDecisionTests()
    {
        int32 = f.Built.Type("Int32");
        array = f.Built.Type("Array<,>");
        array.TypeParametersList.Add(new TypeParameter("T", 0, array.Scope, array));
        array.TypeParametersList.Add(new TypeParameter("Length", 1, array.Scope, array) { IsDependent = true, Domain = (MistType)int32 });
        f.Register(array);
    }

    private TypeParameter LengthSlot => array.TypeParametersList[1];

    private IMistType ArrayOf(string element, IMistType length)
    {
        return f.Built.Interner.GetOrCreateConstructedType(array, [f.Built.Type(element), length]);
    }

    private ParameterValue Held(Parameter parameter)
    {
        return new ParameterValue(parameter, int32, HandBuiltModel.Node(4));
    }

    private static Method Sized(IMistType returned, params Parameter[] parameters)
    {
        return new Method("Sized", returned, [.. parameters], new MemberModifiers());
    }

    [Fact]
    public void AReturnTypeThatHoldsNoParameterIsKeptAndOwnsNoCapture()
    {
        var n = new Parameter("n", int32, Readonly);
        var literal = ArrayOf("Int32", f.Built.Interner.LiftLiteral(int32, 3L));
        var argument = f.Local("count", int32);

        var (closed, captures) = ReturnLengths.Close(literal, [argument], Sized(literal, n), [], f.Builder);

        Assert.Same(literal, closed);
        Assert.Empty(captures);
    }

    [Fact]
    public void TheLengthIsClosedWithACaptureOfTheArgumentBoundToTheNamedParameter()
    {
        // The parameter's type reaches the length's contract only through a declared implicit conversion, so an
        // initializer converted to the contract would be another expression than the argument the call passes.
        var counted = HandBuiltModel.Class("Counted");
        _ = HandBuiltModel.Conversion(counted, counted, int32);
        var first = new Parameter("first", int32);
        var n = new Parameter("n", counted, Readonly);
        var returned = ArrayOf("Int32", Held(n));
        var skipped = f.Local("other", int32);
        var passed = f.Local("count", counted);
        _ = Assert.IsType<ImplicitConversionExpression>(ImplicitConversions.At(passed, LengthSlot.ValueContract, f.Built.Interner));

        var (closed, captures) = ReturnLengths.Close(
            returned, [skipped, passed], Sized(returned, first, n),
            [ParsedSyntax.Expression("x"), ParsedSyntax.Expression("count + 1")], f.Builder);

        var capture = Assert.Single(captures);
        Assert.Same(passed, capture.Initializer);
        Assert.Equal("count + 1", capture.Name);
        Assert.Same(LengthSlot.ValueContract, capture.Type);
        Assert.Same(ArrayOf("Int32", capture.Value), closed);
    }

    [Fact]
    public void ACaptureWhoseArgumentWasNotWrittenIsNamedForTheParameter()
    {
        var n = new Parameter("n", int32, Readonly);
        var returned = ArrayOf("Int32", Held(n));

        var (_, captures) = ReturnLengths.Close(returned, [f.Local("count", int32)], Sized(returned, n), [], f.Builder);

        Assert.Equal("n", Assert.Single(captures).Name);
    }

    [Fact]
    public void TheSelectedMethodsParameterIsFoundByNameNotByIdentity()
    {
        var declared = new Parameter("n", int32, Readonly);
        var returned = ArrayOf("Int32", Held(declared));
        var selected = Sized(returned, new Parameter("first", int32), new Parameter("n", int32, Readonly));
        var passed = f.Local("count", int32);

        var (closed, captures) = ReturnLengths.Close(returned, [f.Local("other", int32), passed], selected, [], f.Builder);

        var capture = Assert.Single(captures);
        Assert.Same(passed, capture.Initializer);
        Assert.Same(ArrayOf("Int32", capture.Value), closed);
    }

    [Fact]
    public void AParameterTheReturnTypeHoldsTwiceIsClosedWithOneCapture()
    {
        var n = new Parameter("n", int32, Readonly);
        var held = Held(n);
        var returned = f.Built.Interner.GetOrCreateUnionType([ArrayOf("Int32", held), ArrayOf("Int64", held)]);
        var passed = f.Local("count", int32);

        var (closed, captures) = ReturnLengths.Close(returned, [passed], Sized(returned, n), [], f.Builder);

        var capture = Assert.Single(captures);
        Assert.Same(passed, capture.Initializer);
        Assert.Same(f.Built.Interner.GetOrCreateUnionType([ArrayOf("Int32", capture.Value), ArrayOf("Int64", capture.Value)]), closed);
    }

    [Fact]
    public void DistinctHeldObjectsNamingTheSameParameterOwnDistinctCapturesInFirstUseOrder()
    {
        var n = new Parameter("n", int32, Readonly);
        var first = Held(n);
        var second = Held(n);
        var returned = new ConstructedType(HandBuiltModel.Class("Triple<,,>"), [second, first, second]);
        var argument = f.Local("count", int32);

        var (closed, captures) = ReturnLengths.Close(returned, [argument], Sized(returned, n), [], f.Builder);

        Assert.Equal(2, captures.Count);
        Assert.All(captures, capture => Assert.Same(argument, capture.Initializer));
        Assert.NotSame(captures[0].Value, captures[1].Value);
        var parts = Assert.IsType<ConstructedType>(closed).TypeArguments;
        Assert.Same(captures[0].Value, parts[0]);
        Assert.Same(captures[1].Value, parts[1]);
        Assert.Same(parts[0], parts[2]);
    }

    [Fact]
    public void AReturnLengthClosesInAnArgumentButLeavesTheEnclosingOwnerAlone()
    {
        var n = new Parameter("n", int32, Readonly);
        var length = Held(n);
        var owner = new ConstructedType(HandBuiltModel.Class("Outer<>"), [length]);
        var returned = new ConstructedType(HandBuiltModel.Class("Inner<>"), [ArrayOf("Int32", length)], owner);

        var (closed, captures) = ReturnLengths.Close(returned, [f.Local("count", int32)], Sized(returned, n), [], f.Builder);

        var nested = Assert.IsType<ConstructedType>(closed);
        Assert.Same(owner, nested.Enclosing);
        Assert.Same(ArrayOf("Int32", Assert.Single(captures).Value), Assert.Single(nested.TypeArguments));
    }

    [Fact]
    public void AUnionConstituentThatHoldsTheParameterIsClosedAndTheOtherIsKept()
    {
        var n = new Parameter("n", int32, Readonly);
        var text = f.Built.Type("String");
        var returned = f.Built.Interner.GetOrCreateUnionType([ArrayOf("Int32", Held(n)), text]);

        var (closed, captures) = ReturnLengths.Close(returned, [f.Local("count", int32)], Sized(returned, n), [], f.Builder);

        var capture = Assert.Single(captures);
        Assert.Same(f.Built.Interner.GetOrCreateUnionType([ArrayOf("Int32", capture.Value), text]), closed);
    }

    [Theory]
    [InlineData("n", 1)]
    [InlineData("other", 2)]
    public void AParameterWithNoArgumentAtTheCallLeavesTheLengthUnknown(string selectedName, int passedCount)
    {
        var n = new Parameter("n", int32, Readonly);
        var held = Held(n);
        var returned = ArrayOf("Int32", held);
        var selected = Sized(returned, new Parameter("first", int32), new Parameter(selectedName, int32, Readonly));
        var arguments = Enumerable.Range(0, passedCount).Select(i => f.Local($"a{i}", int32)).ToList();

        var (closed, captures) = ReturnLengths.Close(returned, arguments, selected, [], f.Builder);

        Assert.Empty(captures);
        Assert.Same(ArrayOf("Int32", f.Built.Interner.GetOrCreateUnknownValue(held.Domain)), closed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnArgumentThatAlreadyFailedLeavesTheLengthUnknownWithoutACapture(bool failedLocal)
    {
        var n = new Parameter("n", int32, Readonly);
        var held = Held(n);
        var returned = ArrayOf("Int32", held);
        var argument = failedLocal ? f.Local("broken", int32, failed: true) : f.Local("broken", ErrorType.Instance);

        var (closed, captures) = ReturnLengths.Close(returned, [argument], Sized(returned, n), [], f.Builder);

        Assert.Empty(captures);
        Assert.Same(ArrayOf("Int32", f.Built.Interner.GetOrCreateUnknownValue(held.Domain)), closed);
    }
}