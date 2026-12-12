using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class DependentClosingSiteTests
{
    [Fact]
    public void AValueOutsideItsSlotsDomainIsRefusedAtTheClosing()
    {
        var fragment = new DeclarationFragments();
        var box = Box(fragment, "Byte");
        fragment.Built.Model.ConstructorConstraintClosures.RecordType(box, [Lifted(fragment, 256L)], HandBuiltModel.Node(55));

        var finding = Assert.Single(fragment.Run(new RefinementAnalyzer()));
        Assert.Equal("MIST0280", finding.Number.Value);
        Assert.Equal(56, finding.Position().Start.Column);
        Assert.Contains("'256' of type 'int'", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AWideningForwardIsAdmittedAndANarrowingOneRefusedAtItsSite()
    {
        var fragment = new DeclarationFragments();
        var wide = Box(fragment, "Int64");
        var narrow = Box(fragment, "Int32", "Narrow");
        var derived = fragment.Class("Derived");
        var forwarded = DeclarationFragments.Parameter(derived, derived.Scope, "M");
        forwarded.IsDependent = true;
        forwarded.Domain = fragment.Built.Type("Int32");
        var reverse = fragment.Class("Reverse");
        var narrowed = DeclarationFragments.Parameter(reverse, reverse.Scope, "L");
        narrowed.IsDependent = true;
        narrowed.Domain = fragment.Built.Type("Int64");
        var registry = fragment.Built.Model.ConstructorConstraintClosures;
        registry.RecordType(wide, [forwarded], HandBuiltModel.Node(40));
        registry.RecordType(narrow, [narrowed], HandBuiltModel.Node(70));

        var finding = Assert.Single(fragment.Run(new RefinementAnalyzer()));
        Assert.Equal("MIST0281", finding.Number.Value);
        Assert.Equal(71, finding.Position().Start.Column);
        Assert.Contains("'L' of type 'long'", finding.Message, StringComparison.Ordinal);
        Assert.Contains("parameter 'N' of type 'int'", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAliasAndATypeNamedForAStaticAreJudgedLikeAConstruction()
    {
        var fragment = new DeclarationFragments();
        var box = Box(fragment, "Int32");
        var alias = fragment.Alias("Pick", fragment.Built.Type("Int32"));
        var picked = DeclarationFragments.Parameter(alias, alias.Scope, "V");
        picked.IsDependent = true;
        picked.Domain = fragment.Built.Type("Char");
        var registry = fragment.Built.Model.ConstructorConstraintClosures;
        registry.RecordType(box, [new LiftedType(fragment.Built.Type("Boolean"), true)], HandBuiltModel.Node(30));
        registry.RecordType(alias, [Lifted(fragment, 65L)], HandBuiltModel.Node(60));

        Assert.Equal([31, 61], fragment.Run(new RefinementAnalyzer()).Select(finding => finding.Position().Start.Column).Order());
    }

    [Fact]
    public void AValueOutsideItsSlotsWhereIsRefusedAtTheClosingNamingValuePredicateAndParameter()
    {
        var fragment = new DeclarationFragments();
        var box = Box(fragment, "Int32");
        box.TypeParametersList[0].Refinement = AtLeast(fragment, 1L);
        var registry = fragment.Built.Model.ConstructorConstraintClosures;
        registry.RecordType(box, [Lifted(fragment, -1L)], HandBuiltModel.Node(20));
        registry.RecordType(box, [Lifted(fragment, 1L)], HandBuiltModel.Node(40));

        var finding = Assert.Single(fragment.Run(new RefinementAnalyzer()));
        Assert.Equal("MIST0278", finding.Number.Value);
        Assert.Equal(21, finding.Position().Start.Column);
        Assert.Equal("Dependent type argument '-1' does not satisfy '>= 1' on parameter 'N'.", finding.Message);
    }

    [Theory]
    [InlineData(true, "Dependent parameter 'M' cannot be forwarded to 'N': '>= 0' is not proven to imply '>= 1'.")]
    [InlineData(false, "Dependent parameter 'M' cannot be forwarded to 'N': an unconstrained parameter is not proven to imply '>= 1'.")]
    public void AForwardThatDoesNotImplyTheSlotsWhereNamesWhatTheForwarderGuarantees(bool constrained, string expected)
    {
        var fragment = new DeclarationFragments();
        var box = Box(fragment, "Int32");
        box.TypeParametersList[0].Refinement = AtLeast(fragment, 1L);
        var derived = fragment.Class("Derived");
        var forwarded = DeclarationFragments.Parameter(derived, derived.Scope, "M");
        forwarded.IsDependent = true;
        forwarded.Domain = fragment.Built.Type("Int32");
        forwarded.Refinement = constrained ? AtLeast(fragment, 0L) : null;
        fragment.Built.Model.ConstructorConstraintClosures.RecordType(box, [forwarded], HandBuiltModel.Node(30));

        var finding = Assert.Single(fragment.Run(new RefinementAnalyzer()));
        Assert.Equal("MIST0279", finding.Number.Value);
        Assert.Equal(31, finding.Position().Start.Column);
        Assert.Equal(expected, finding.Message);
    }

    [Theory]
    [InlineData("Int32", true, "bool", "Boolean", true)]
    [InlineData("Int32", 'A', "char", "Char", true)]
    [InlineData("Int32", 2147483648L, "uint", "UInt32", true)]
    [InlineData("Int32", 4294967296L, "long", "Int64", true)]
    [InlineData("Int32", ulong.MaxValue, "ulong", "UInt64", true)]
    [InlineData("Boolean", 5L, "int", "Int32", true)]
    [InlineData("Int32", 'A', "char", "Char", false)]
    public void ARefusedValuesTypeIsTheTypeItsLiteralHas(string domain, object value, string spelling, string type, bool registered)
    {
        var fragment = new DeclarationFragments();
        var box = Box(fragment, domain);
        var known = fragment.Built.Type(type);
        known.Assembly = new MistAssembly("Standard", MistAssemblyKind.Reference);
        if(registered)
        {
            _ = fragment.Built.Model.RegisterType(known);
        }

        fragment.Built.Model.ConstructorConstraintClosures.RecordType(box, [Lifted(fragment, value)], HandBuiltModel.Node(10));

        var finding = Assert.Single(fragment.Run(new RefinementAnalyzer()));
        Assert.Equal("MIST0280", finding.Number.Value);
        var argumentType = Assert.IsType<TypeValue>(finding.Arguments[2]);
        Assert.Equal(spelling, argumentType.Spelling);
        Assert.Equal(registered ? $"Standard:Standard.{type}" : $"Standard.{type}", argumentType.Identity);
    }

    private static ClassType Box(DeclarationFragments fragment, string domain, string name = "Box")
    {
        var box = fragment.Class(name);
        var parameter = DeclarationFragments.Parameter(box, box.Scope, "N");
        parameter.IsDependent = true;
        parameter.Domain = fragment.Built.Type(domain);
        return box;
    }

    private static LiftedType Lifted(DeclarationFragments fragment, object value)
    {
        return new LiftedType(fragment.Built.Type("Int32"), value);
    }

    private static ComparisonPattern AtLeast(DeclarationFragments fragment, long bound)
    {
        var type = fragment.Built.Type("Int32");
        return new ComparisonPattern(HandBuiltModel.Node(), type, ComparisonKind.GreaterThanOrEqual, HandBuiltModel.Literal(type, bound));
    }
}