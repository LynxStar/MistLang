using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ConstraintKeywordValidationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StampableIsRecordedAndConflictsWithClass(bool withClass)
    {
        var f = new BindingFragments();
        var gate = HandBuiltModel.Class("Gate<>");
        var parameter = new TypeParameter("T", 0, gate.Scope, gate);
        gate.TypeParametersList.Add(parameter);
        var clause = ParsedSyntax.Parse(
            withClass ? "            where T: class, stampable" : "            where T: stampable",
            MistParser.WithPositions.ParseWhereClause);

        new ConstraintResolver(f.Builder, f.Builder.Resolver).Resolve([clause], gate.TypeParametersList, gate.Scope);

        if(withClass)
        {
            var error = Assert.Single(f.Diagnostics.ToImmutableArray());
            Assert.Equal("MIST0339", error.Number.Value);
            Assert.Equal(DiagnosticSeverity.Error, error.Severity);
            Assert.Equal(DiagnosticHelper.ResolveLocation(clause).Location, error.Location);
            Assert.Contains("class", error.Message, StringComparison.Ordinal);
            Assert.Contains("stampable", error.Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Empty(f.Diagnostics.Admitted);
            Assert.Equal(TypeParameterConstraintKind.Stampable, Assert.Single(parameter.ConstraintsList).Kind);
        }
    }

    [Theory]
    [InlineData("class", "struct")]
    [InlineData("struct", "class")]
    public void ClassWithStructIsRefusedOnceNamingClassThenStruct(string written, string then)
    {
        var f = new BindingFragments();
        var parameter = new TypeParameter("T", 0, f.Scope, null);
        var clause = Clause("T", 12, Keyword(written), Keyword(then));

        new ConstraintResolver(f.Builder, f.Builder.Resolver).Resolve([clause], [parameter], f.Scope);

        var finding = Assert.Single(f.Diagnostics.Admitted);
        Assert.Equal("MIST0339", finding.Number.Value);
        Assert.Equal(new SlotValue[] { new NameValue("T"), new EnumValue("class"), new EnumValue("struct") }, finding.Arguments);
        Assert.Equal(DiagnosticHelper.ResolveLocation(clause).Location, finding.Location);
    }

    [Theory]
    [InlineData("class", "stampable")]
    [InlineData("readonly", "mutable")]
    [InlineData("linear", "affine")]
    [InlineData("linear", "relevant")]
    [InlineData("affine", "relevant")]
    public void AMutuallyExclusivePairIsRefusedOnceNamingBothKeywords(string written, string then)
    {
        var f = new BindingFragments();
        var parameter = new TypeParameter("T", 0, f.Scope, null);
        var clause = Clause("T", 12, Keyword(written), Keyword(then));

        new ConstraintResolver(f.Builder, f.Builder.Resolver).Resolve([clause], [parameter], f.Scope);

        var finding = Assert.Single(f.Diagnostics.Admitted);
        Assert.Equal("MIST0339", finding.Number.Value);
        Assert.Equal(new NameValue("T"), finding.Arguments[0]);
        Assert.Equal(
            new[] { written, then }.Order(),
            finding.Arguments.Skip(1).Select(argument => Assert.IsType<EnumValue>(argument).Token).Order());
        Assert.Equal(DiagnosticHelper.ResolveLocation(clause).Location, finding.Location);
    }

    [Theory]
    [InlineData("class", "stampable")]
    [InlineData("readonly", "mutable")]
    [InlineData("linear", "affine")]
    [InlineData("linear", "relevant")]
    [InlineData("affine", "relevant")]
    public void AConflictNamesItsPairInTheSameOrderWhicheverKeywordIsWrittenFirst(string one, string other)
    {
        Assert.Equal<SlotValue>(ConflictArguments(one, other), ConflictArguments(other, one));
    }

    [Theory]
    [InlineData(new[] { "relevant", "affine", "linear" }, new[] { "affine linear", "affine relevant", "linear relevant" })]
    [InlineData(new[] { "stampable", "struct", "class" }, new[] { "class stampable", "class struct" })]
    [InlineData(new[] { "mutable", "linear", "readonly", "affine" }, new[] { "affine linear", "mutable readonly" })]
    public void EveryConflictingPairAmongTheWrittenKeywordsIsRefusedOnce(string[] written, string[] pairs)
    {
        var f = new BindingFragments();
        var parameter = new TypeParameter("T", 0, f.Scope, null);
        var clause = Clause("T", 12, [.. written.Select(Keyword)]);

        new ConstraintResolver(f.Builder, f.Builder.Resolver).Resolve([clause], [parameter], f.Scope);

        Assert.All(f.Diagnostics.Admitted, finding =>
        {
            Assert.Equal("MIST0339", finding.Number.Value);
            Assert.Equal(new NameValue("T"), finding.Arguments[0]);
            Assert.Equal(DiagnosticHelper.ResolveLocation(clause).Location, finding.Location);
        });
        Assert.Equal(
            pairs,
            f.Diagnostics.Admitted
                .Select(finding => string.Join(' ', finding.Arguments.Skip(1).Select(argument => Assert.IsType<EnumValue>(argument).Token).Order()))
                .Order());
    }

    [Theory]
    [InlineData("struct", "stampable")]
    [InlineData("linear", "class")]
    [InlineData("relevant", "struct")]
    public void ACompatibleKeywordPairIsAccepted(string written, string then)
    {
        var f = new BindingFragments();
        var parameter = new TypeParameter("T", 0, f.Scope, null);

        new ConstraintResolver(f.Builder, f.Builder.Resolver).Resolve([Clause("T", 12, Keyword(written), Keyword(then))], [parameter], f.Scope);

        Assert.Empty(f.Diagnostics.Admitted);
        Assert.Equal(2, parameter.ConstraintsList.Count);
    }

    [Fact]
    public void ConstructorSignaturesBesideABaseClassAreAllKeptAndNoneIsADuplicate()
    {
        var f = new BindingFragments();
        var animal = HandBuiltModel.Class("Animal");
        f.Register(animal);
        var parameter = new TypeParameter("T", 0, f.Scope, null);
        var clause = Clause(
            "T", 12,
            new TypeConstraintConstraintNode { Type = BindingFragments.TypeName("Animal") },
            new ConstructorConstraintConstraintNode(),
            new ConstructorConstraintConstraintNode
            {
                ParamTypes = new ConstraintParameterTypeListNode { TypeReference = BindingFragments.TypeName("Int32") },
            });

        new ConstraintResolver(f.Builder, f.Builder.Resolver).Resolve([clause], [parameter], f.Scope);

        Assert.Empty(f.Diagnostics.Admitted);
        Assert.Collection(
            parameter.ConstraintsList,
            constraint => Assert.Same(animal, Assert.IsType<TypeConstraint>(constraint).ConstraintType),
            constraint => Assert.Empty(Assert.IsType<ConstructorConstraint>(constraint).ParameterTypes),
            constraint => Assert.Same(f.Built.Type("Int32"), Assert.Single(Assert.IsType<ConstructorConstraint>(constraint).ParameterTypes)));
    }

    [Theory]
    [InlineData("class", TypeParameterConstraintKind.Class, 2)]
    [InlineData("struct", TypeParameterConstraintKind.Struct, 2)]
    [InlineData("struct", TypeParameterConstraintKind.Struct, 3)]
    [InlineData("stampable", TypeParameterConstraintKind.Stampable, 2)]
    [InlineData("readonly", TypeParameterConstraintKind.Readonly, 2)]
    [InlineData("mutable", TypeParameterConstraintKind.Mutable, 2)]
    [InlineData("owned", TypeParameterConstraintKind.Owned, 2)]
    [InlineData("linear", TypeParameterConstraintKind.Linear, 2)]
    [InlineData("affine", TypeParameterConstraintKind.Affine, 2)]
    [InlineData("relevant", TypeParameterConstraintKind.Relevant, 2)]
    [InlineData("default", TypeParameterConstraintKind.Default, 2)]
    public void ARepeatedKeywordIsReportedOncePerRedundantOccurrence(string keyword, TypeParameterConstraintKind kind, int occurrences)
    {
        var f = new BindingFragments();
        var parameter = new TypeParameter("T", 0, f.Scope, null);
        var clause = Clause("T", 12, [.. Enumerable.Range(0, occurrences).Select(_ => Keyword(keyword))]);

        new ConstraintResolver(f.Builder, f.Builder.Resolver).Resolve([clause], [parameter], f.Scope);

        Assert.Equal(occurrences - 1, f.Diagnostics.Admitted.Count);
        Assert.All(f.Diagnostics.Admitted, finding =>
        {
            Assert.Equal("MIST0340", finding.Number.Value);
            Assert.Equal(new SlotValue[] { new NameValue("T"), new EnumValue(keyword) }, finding.Arguments);
            Assert.Equal(DiagnosticHelper.ResolveLocation(clause).Location, finding.Location);
        });
        Assert.Equal(kind, Assert.Single(parameter.ConstraintsList).Kind);
    }

    [Fact]
    public void ADuplicateAndAConflictOnOneParameterAreBothReported()
    {
        var f = new BindingFragments();
        var parameter = new TypeParameter("T", 0, f.Scope, null);
        var clause = Clause("T", 12, Keyword("class"), Keyword("class"), Keyword("struct"));

        new ConstraintResolver(f.Builder, f.Builder.Resolver).Resolve([clause], [parameter], f.Scope);

        Assert.Equal(2, f.Diagnostics.Admitted.Count);
        var duplicate = Assert.Single(f.Diagnostics.Admitted, finding => finding.Number.Value == "MIST0340");
        Assert.Equal(new SlotValue[] { new NameValue("T"), new EnumValue("class") }, duplicate.Arguments);
        var conflict = Assert.Single(f.Diagnostics.Admitted, finding => finding.Number.Value == "MIST0339");
        Assert.Equal(new SlotValue[] { new NameValue("T"), new EnumValue("class"), new EnumValue("struct") }, conflict.Arguments);
    }

    [Fact]
    public void EachParameterIsValidatedOnItsOwnConstraintsAtItsOwnClause()
    {
        var f = new BindingFragments();
        var first = new TypeParameter("T", 0, f.Scope, null);
        var second = new TypeParameter("U", 1, f.Scope, null);
        var repeated = Clause("U", 40, Keyword("class"), Keyword("class"));

        new ConstraintResolver(f.Builder, f.Builder.Resolver).Resolve([Clause("T", 12, Keyword("struct")), repeated], [first, second], f.Scope);

        var finding = Assert.Single(f.Diagnostics.Admitted);
        Assert.Equal("MIST0340", finding.Number.Value);
        Assert.Equal(new SlotValue[] { new NameValue("U"), new EnumValue("class") }, finding.Arguments);
        Assert.Equal(DiagnosticHelper.ResolveLocation(repeated).Location, finding.Location);
        Assert.Equal(40, Assert.IsType<SourceRange>(finding.Location).Offset);
    }

    [Theory]
    [InlineData("Animal", "Plant", "MIST0671")]
    [InlineData("Animal", "struct", "MIST0672")]
    [InlineData("struct", "Animal", "MIST0672")]
    [InlineData("struct", "Value", "MIST0675")]
    [InlineData("Animal", "IFoo", null)]
    public void ResolvedBaseClassAndInterfaceBoundsAreDistinguished(string first, string second, string? number)
    {
        var f = new BindingFragments();
        f.Register(HandBuiltModel.Class("Animal"));
        f.Register(HandBuiltModel.Class("Plant"));
        f.Register(HandBuiltModel.Struct("Value"));
        f.Register(new AbstractType("IFoo", "Probe", f.Types, null, null));
        var parameter = new TypeParameter("T", 0, f.Scope, null);
        var clause = Clause("T", 12, Bound(first), Bound(second));

        new ConstraintResolver(f.Builder, f.Builder.Resolver).Resolve([clause], [parameter], f.Scope);

        if(number is null)
        {
            Assert.Empty(f.Diagnostics.Admitted);
            Assert.False(parameter.HasInvalidConstraints);
            return;
        }

        var finding = Assert.Single(f.Diagnostics.Admitted);
        Assert.Equal(number, finding.Number.Value);
        Assert.Equal(DiagnosticHelper.ResolveLocation(clause).Location, finding.Location);
        Assert.True(parameter.HasInvalidConstraints);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StructWarnsOnlyForTheParameterlessConstructor(bool reversed)
    {
        var f = new BindingFragments();
        var parameter = new TypeParameter("T", 0, f.Scope, null);
        var kind = new StructConstraintConstraintNode();
        var parameterless = new ConstructorConstraintConstraintNode();
        var parameterized = new ConstructorConstraintConstraintNode
        {
            ParamTypes = new ConstraintParameterTypeListNode { TypeReference = BindingFragments.TypeName("Int32") },
        };
        var clause = reversed ? Clause("T", 12, parameterless, kind, parameterized) : Clause("T", 12, kind, parameterless, parameterized);

        new ConstraintResolver(f.Builder, f.Builder.Resolver).Resolve([clause], [parameter], f.Scope);

        var finding = Assert.Single(f.Diagnostics.Admitted);
        Assert.Equal("MIST0670", finding.Number.Value);
        Assert.Equal(DiagnosticSeverity.Warning, finding.Severity);
        Assert.Equal(DiagnosticHelper.ResolveLocation(clause).Location, finding.Location);
        Assert.Equal(new[] { 0, 1 }, parameter.ConstraintsList.OfType<ConstructorConstraint>().Select(ctor => ctor.ParameterTypes.Count));
    }

    [Fact]
    public void AnAssociatedTypeBoundUsesTheSameKeywordValidation()
    {
        var f = new BindingFragments();
        var slot = new TypeSlot("Item", 0, f.Scope, null);
        var bound = BindingFragments.At<ConstraintListNode>(12);
        bound.Constraint = Keyword("class");
        bound.Constraints = [Keyword("stampable")];

        new ConstraintResolver(f.Builder, f.Builder.Resolver).ResolveConstraintList(bound, slot, f.Scope);

        var finding = Assert.Single(f.Diagnostics.Admitted);
        Assert.Equal("MIST0339", finding.Number.Value);
        Assert.Equal(DiagnosticHelper.ResolveLocation(bound).Location, finding.Location);
        Assert.True(slot.HasInvalidConstraints);
    }

    private static ConstraintNode Bound(string name)
    {
        return name == "struct" ? Keyword(name) : new TypeConstraintConstraintNode { Type = BindingFragments.TypeName(name) };
    }

    private static SlotValue[] ConflictArguments(string written, string then)
    {
        var f = new BindingFragments();
        var parameter = new TypeParameter("T", 0, f.Scope, null);

        new ConstraintResolver(f.Builder, f.Builder.Resolver).Resolve([Clause("T", 12, Keyword(written), Keyword(then))], [parameter], f.Scope);

        var finding = Assert.Single(f.Diagnostics.Admitted);
        Assert.Equal("MIST0339", finding.Number.Value);
        return [.. finding.Arguments];
    }

    private static GenericConstraintClauseWhereClauseNode Clause(string name, int offset, params ConstraintNode[] constraints)
    {
        var clause = BindingFragments.At<GenericConstraintClauseWhereClauseNode>(offset);
        clause.Name = BindingFragments.Token(name);
        clause.Constraints = new ConstraintListNode { Constraint = constraints[0], Constraints = [.. constraints.Skip(1)] };
        return clause;
    }

    private static ConstraintNode Keyword(string keyword)
    {
        return keyword switch
        {
            "class" => new ClassConstraintConstraintNode(),
            "struct" => new StructConstraintConstraintNode(),
            "stampable" => new StampableConstraintConstraintNode(),
            "readonly" => new ReadonlyConstraintConstraintNode(),
            "mutable" => new MutableConstraintConstraintNode(),
            "owned" => new OwnedConstraintConstraintNode(),
            "linear" => new LinearConstraintConstraintNode(),
            "affine" => new AffineConstraintConstraintNode(),
            "relevant" => new RelevantConstraintConstraintNode(),
            "default" => new DefaultConstraintConstraintNode(),
            _ => throw new ArgumentOutOfRangeException(nameof(keyword), keyword, null),
        };
    }
}