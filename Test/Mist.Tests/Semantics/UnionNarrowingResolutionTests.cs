// Narrowing a union to one constituent, asserted on the MODEL. The TypeUnions sample cannot carry
// the load: every sample type test takes the true branch, so a discriminator that always answered
// true would pass every line, and no sample reads a narrowed binding in its introducing condition. Kept apart from PatternResolutionTests
// because a union in the preamble would reach the interner, and one of that class's tests asserts
// the interner holds none.

using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class UnionNarrowingResolutionTests
{
    private readonly BindingFragments f = new();
    private readonly IMistType union;
    private readonly IMistType mixed;
    private readonly IMistType optional;

    public UnionNarrowingResolutionTests()
    {
        var integer = f.Built.Type("Int32");
        var (animal, _) = PatternBindingTypes.AnimalAndDog(f);
        var interner = f.Built.Interner;
        union = interner.GetOrCreateUnionType([integer, f.Built.Type("String")]);
        mixed = interner.GetOrCreateUnionType([animal, integer]);
        optional = interner.GetOrCreateUnionType([integer, f.Built.Type("Void")]);
        _ = f.Local("un", union);
    }

    [Fact]
    public void ATypeTestOnAUnion_RecordsTheConstituentItNarrowsThrough()
    {
        var pattern = Assert.IsType<TypeTestPattern>(f.BindPattern("int i", union));

        Assert.NotNull(pattern.Constituent);
        Assert.Equal("Standard.Int32", pattern.Constituent.FullyQualifiedName);
        Assert.Equal("Standard.Int32", pattern.NarrowedType.FullyQualifiedName);
    }

    /// <summary>
    /// A type no constituent holds is narrowed through nothing, so the test has no lowering rather than
    /// merely a false answer -- which is why construction reports it instead of an analyzer.
    /// </summary>
    [Fact]
    public void ATypeNoConstituentHolds_IsReportedAndBindsAnError()
    {
        _ = Assert.IsType<ErrorExpression>(f.BindRelational("un is double d"));

        _ = Assert.Single(f.Errors("MIST0345"));
    }

    [Fact]
    public void ASubtypeOfAConstituent_NarrowsThroughThatConstituent()
    {
        var pattern = Assert.IsType<TypeTestPattern>(f.BindPattern("Dog d", mixed));

        Assert.NotNull(pattern.Constituent);
        Assert.Equal("Probe.Animal", pattern.Constituent.FullyQualifiedName);
        Assert.Equal("Probe.Dog", pattern.NarrowedType.FullyQualifiedName);
    }

    [Fact]
    public void ATypeTestOnANonUnion_RecordsNoConstituent()
    {
        Assert.Null(Assert.IsType<TypeTestPattern>(f.BindPattern("int i", UnknownType.Instance)).Constituent);
    }

    [Fact]
    public void ATypeTestOnAnOptional_RecordsNoConstituent()
    {
        Assert.Null(Assert.IsType<TypeTestPattern>(f.BindPattern("int p", optional)).Constituent);
    }

    [Fact]
    public void ANarrowedBinding_IsReadableLaterInItsOwnCondition()
    {
        _ = f.BindStatement("if (un is int i && i > 40) { }");

        Assert.Empty(f.Errors("MIST0296"));
        Assert.Empty(f.Errors("MIST0345"));
    }

    [Fact]
    public void ANarrowedBinding_HasTheConstituentTypeInTheBranch()
    {
        var branch = Assert.IsType<IfStatement>(f.BindStatement("if (un is int i) { var probe = i; }"));
        var narrowed = Assert.Single(branch.ThenBranch.Statements.OfType<LocalDeclarationStatement>());

        Assert.Equal("Standard.Int32", narrowed.Local.Type.FullyQualifiedName);
    }

}