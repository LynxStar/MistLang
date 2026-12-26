using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class DiagnosticTypeSpellingTests
{
    private readonly StructType integer = new("Int32", "Standard", null, null, null);

    [Theory]
    [InlineData(false, "Bag<Bag<int>>")]
    [InlineData(true, "Bag<[Bag<[int]>]>")]
    public void NestedPacksUseTheirDeclaredBrackets(bool bracketed, string expected)
    {
        var bag = new ClassType("Bag<>", "Probe", null, null, null);
        bag.TypeParametersList.Add(new TypeParameter("Ts", 0, bag.Scope, bag)
        {
            PackKind = bracketed ? TypePackKind.Bracketed : TypePackKind.Unbracketed,
        });
        var domain = new ClassType("Array<,>", "Standard", null, null, null);
        var inner = new ConstructedType(bag, [new LiftedType(domain, new TypePackValue([integer]))]);
        var outer = new ConstructedType(bag, [new LiftedType(domain, new TypePackValue([inner]))]);

        Assert.Equal(expected, DiagnosticSnapshot.Type(outer).Spelling);
    }

    [Theory]
    [InlineData("Standard", false, "Span<int>")]
    [InlineData("Standard", true, "Span<int, 3>")]
    [InlineData("Probe", false, "Span<int, unknown>")]
    public void OnlyAnErasedStandardSpanLengthIsOmitted(string space, bool sized, string expected)
    {
        var span = new StructType("Span<,>", space, null, null, null);
        span.TypeParametersList.Add(new TypeParameter("T", 0, span.Scope, span));
        span.TypeParametersList.Add(new TypeParameter("Length", 1, span.Scope, span) { IsDependent = true, Domain = integer });
        var closed = new ConstructedType(span, [integer, sized ? new LiftedType(integer, 3L) : UnknownType.Instance]);

        Assert.Equal(expected, DiagnosticSnapshot.Type(closed).Spelling);
    }
}