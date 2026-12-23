using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "1")]
public sealed class SizedArrayOverloadDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType clrObject = new("Object", "System", new Scope(null), null, null);

    private TypeInterner Interner => slots.Refinements.Built.Interner;

    private IMistType Type(string name)
    {
        return name switch
        {
            "int[]" => slots.ArrayOf(Interner.GetOrCreateUnknownValue(slots.Int)),
            "int[2]" => slots.ArrayOf(slots.Literal(2)),
            "int[3]" => slots.ArrayOf(slots.Literal(3)),
            "string[]" => slots.Closed(slots.Array, slots.Refinements.String, Interner.GetOrCreateUnknownValue(slots.Int)),
            "int[]?" => Interner.GetOrCreateUnionType([Type("int[]"), slots.Refinements.Built.Type("Void")]),
            "int[2]?" => Interner.GetOrCreateUnionType([Type("int[2]"), slots.Refinements.Built.Type("Void")]),
            "object" => clrObject,
            "string" => slots.Refinements.String,
            _ => slots.Int,
        };
    }

    private Method Take(string signature)
    {
        return new("Take", HandBuiltModel.Class("Result"), [.. signature.Split(", ").Select(Parameter)], new MemberModifiers())
        {
            Scope = new Scope(null),
        };
    }

    private Parameter Parameter(string written, int position)
    {
        return written.Split(' ') switch
        {
            ["params", var type] => new Parameter($"p{position}", Type(type)) { IsFlattened = true },
            ["ref", var type] => new Parameter($"p{position}", Type(type), new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Unrestricted, ByRefDirection.Ref)),
            _ => new Parameter($"p{position}", Type(written)),
        };
    }

    private OverloadChoice<Method> Choose(IReadOnlyList<Method> candidates, string arguments, bool byRef = false)
    {
        var values = arguments.Split(", ").Select((type, i) => HandBuiltRefinements.Local(Type(type), $"a{i}")).ToArray();

        return OverloadResolution.Select(candidates, values, null, null, Interner, [.. values.Select(_ => byRef)]);
    }

    [Theory]
    [InlineData("int[2]", "int[]", "string")]
    [InlineData("int[2]", "int[]?", "string")]
    [InlineData("int[2]", "int[]", "string[]")]
    [InlineData("int[2]", "params int[]", "string")]
    [InlineData("int[2]", "params int[]", "int")]
    [InlineData("int[2]", "int[2]", "int[]")]
    [InlineData("int[3]", "int[]", "int[2]")]
    [InlineData("int[3]", "int[3]", "int[2]")]
    [InlineData("int[2]", "int[]", "int[]?")]
    [InlineData("int[2], int[2]", "int[], int[2]", "int[], string")]
    [InlineData("int[2], int[2]", "int[], int[2]", "int[], int[]")]
    [InlineData("int[2]", "int[]", "object")]
    [InlineData("int[2]", "int[]?", "object")]
    [InlineData("int[2]", "int[2]", "object")]
    [InlineData("int[2], int[2]", "int[2], int[]", "int[2], object")]
    [InlineData("int[2], string", "int[], string", "object, string")]
    public void ASizedArraySelectsTheCandidateThatTakesItsElements(string arguments, string chosen, string other)
    {
        var (expected, rival) = (Take(chosen), Take(other));

        Assert.Same(expected, Choose([expected, rival], arguments).Selected);
        Assert.Same(expected, Choose([rival, expected], arguments).Selected);
    }

    [Theory]
    [InlineData("int[2]", "int[2]?", "int[]")]
    [InlineData("int[3], string", "int[3], object", "int[], string")]
    public void ACandidateThatTakesTheArrayWithItsLengthIsChosenBeforeOneThatDropsIt(string arguments, string chosen, string other)
    {
        var (expected, rival) = (Take(chosen), Take(other));

        Assert.Same(expected, Choose([expected, rival], arguments).Selected);
        Assert.Same(expected, Choose([rival, expected], arguments).Selected);
    }

    [Fact]
    public void CandidatesThatEachDropADifferentLengthAreAmbiguous()
    {
        var choice = Choose([Take("int[], int[2]"), Take("int[2], int[]")], "int[2], int[2]");

        Assert.Null(choice.Selected);
        Assert.Equal(2, choice.Ambiguous.Count);
    }

    [Fact]
    public void AnUnsizedArrayAndAWiderTypeThatEachWinOneArgumentAreAmbiguous()
    {
        var choice = Choose([Take("int[], object"), Take("object, string")], "int[2], string");

        Assert.Null(choice.Selected);
        Assert.Equal(2, choice.Ambiguous.Count);
    }

    [Fact]
    public void ACallerThatLeavesTheChoiceToCSharpKeepsItUnresolved()
    {
        var value = HandBuiltRefinements.Local(Type("int[2]"));

        Assert.Null(OverloadResolution.Select([Take("int[]"), Take("string")], [value], null, null, Interner, erasesLengths: false).Selected);
    }

    [Theory]
    [InlineData("int[2]", "int[3]", "string", false)]
    [InlineData("int[2]", "string[]", "string", false)]
    [InlineData("int[2]", "ref int[]", "ref string", true)]
    public void NoCandidateIsChosenWhereDroppingTheLengthReachesNone(string arguments, string first, string second, bool byRef)
    {
        var choice = Choose([Take(first), Take(second)], arguments, byRef);

        Assert.Null(choice.Selected);
        Assert.Equal(2, choice.Unresolvable.Count);
    }
}