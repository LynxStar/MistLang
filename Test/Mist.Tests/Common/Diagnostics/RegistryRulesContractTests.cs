using System.Collections.Immutable;
using System.Reflection;
using Mist.Common.Diagnostics;

namespace Mist.Tests.Common.Diagnostics;

[Trait("Tier", "1")]
public sealed class RegistryRulesContractTests
{
    private static readonly DiagnosticNumber Number = DiagnosticNumber.Mint("MIST9001");

    [Fact]
    public void EveryProblemOfAnEntryIsReportedInRuleOrder()
    {
        var descriptor = Descriptor() with
        {
            Number = DiagnosticNumber.Mint("MIST1"),
            Title = "one two three four five six seven!",
            Description = "Value.\nRemove it.",
            Category = (DiagnosticCategory)99,
            Policy = (PolicyClass)98,
            Template = "{a}{b}{a}",
        };
        var faulty = With(descriptor, [new Slot("unused", SlotKind.Text), new Slot("b", SlotKind.Text)], [DiagnosticNumber.Mint("MIST9098"), default]);

        Assert.Equal(
            [
                "MIST1: declared by RegistryRulesContractTests.P0, RegistryRulesContractTests.P1",
                "RegistryRulesContractTests.P0: number 'MIST1' is malformed",
                "RegistryRulesContractTests.P0: title 'one two three four five six seven!' has more than six words",
                "RegistryRulesContractTests.P0: title 'one two three four five six seven!' is not in sentence case",
                "RegistryRulesContractTests.P0: title 'one two three four five six seven!' ends in punctuation",
                "RegistryRulesContractTests.P0: description is not one paragraph",
                "RegistryRulesContractTests.P0: category '99' is not one of the thirteen tokens",
                "RegistryRulesContractTests.P0: policy class '98' is unknown",
                "RegistryRulesContractTests.P0: a 98 descriptor cannot default to Error",
                "RegistryRulesContractTests.P0: placeholder 'a' is not a slot",
                "RegistryRulesContractTests.P0: slot 'unused' has no placeholder",
                "RegistryRulesContractTests.P0: related number 'MIST9098' is not in the registry",
                "RegistryRulesContractTests.P0: related number '' is not in the registry",
                "RegistryRulesContractTests.P1: number 'MIST1' is malformed",
            ],
            Validate(faulty, Descriptor() with { Number = descriptor.Number }));
    }

    [Fact]
    public void DuplicateGroupsKeepFirstAppearanceOrderAndMatchOrdinally()
    {
        string?[] numbers = ["MIST9002", "MIST9001", "mist9002", null, "MIST9001", "", "MIST9002", "MIST9002"];

        var problems = Validate([.. numbers.Select(number => Descriptor() with { Number = DiagnosticNumber.Mint(number!) })]);

        Assert.Equal(
            [
                "MIST9002: declared by RegistryRulesContractTests.P0, RegistryRulesContractTests.P6, RegistryRulesContractTests.P7",
                "MIST9001: declared by RegistryRulesContractTests.P1, RegistryRulesContractTests.P4",
                ": declared by RegistryRulesContractTests.P3, RegistryRulesContractTests.P5",
                "RegistryRulesContractTests.P2: number 'mist9002' is malformed",
                "RegistryRulesContractTests.P3: number '' is malformed",
                "RegistryRulesContractTests.P5: number '' is malformed",
            ],
            problems);
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("", 0)]
    public void AnAbsentRelatedNumberMatchesAnEmptyNumberOnly(string? declared, int expected)
    {
        var target = Descriptor() with { Number = DiagnosticNumber.Mint(declared!) };

        var problems = Validate(target, With(Descriptor(), [], [default]));

        Assert.Equal(expected, problems.Count(problem => problem.EndsWith("related number '' is not in the registry", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("MIST\u0661\u0662\u0663\u0664")]
    [InlineData("MISS0001")]
    public void ANumberHasAsciiDigitsAfterItsPrefix(string number)
    {
        Assert.Equal([$"RegistryRulesContractTests.P0: number '{number}' is malformed"], Validate(Descriptor() with { Number = DiagnosticNumber.Mint(number) }));
    }

    [Theory]
    [InlineData("One two three four five six")]
    [InlineData("One  two   three four five six ")]
    [InlineData("One\ttwo three\u00A0four five six seven")]
    [InlineData("\u00C9tat", false)]
    [InlineData(" Led by a space", true, "is not in sentence case")]
    [InlineData("1 value", true, "is not in sentence case")]
    [InlineData("Value;", true, "ends in punctuation")]
    [InlineData("Value-", false)]
    [InlineData("A b c d e f g", true, "has more than six words")]
    public void ATitleIsJudgedByItsSpacesItsFirstAndItsLastCharacter(string title, bool refused = false, string problem = "")
    {
        string[] expected = refused ? [$"RegistryRulesContractTests.P0: title '{title}' {problem}"] : [];

        Assert.Equal(expected, Validate(Descriptor() with { Title = title }));
    }

    [Theory]
    [InlineData(null, "description is missing")]
    [InlineData("  The template. ", "description repeats the template")]
    [InlineData("the template.", null)]
    [InlineData("Carriage\rreturn", null)]
    public void ADescriptionIsPresentAndIsNotTheTemplate(string? description, string? problem)
    {
        string[] expected = problem is null ? [] : [$"RegistryRulesContractTests.P0: {problem}"];

        Assert.Equal(expected, Validate(Descriptor() with { Description = description!, Template = "The template. " }));
    }

    [Fact]
    public void EveryDeclaredCategoryAndPolicyIsAccepted()
    {
        Assert.All(Enum.GetValues<DiagnosticCategory>(), category => Assert.Empty(Validate(Descriptor() with { Category = category })));
        Assert.All(Enum.GetValues<PolicyClass>(), policy => Assert.Empty(Validate(Descriptor() with { Policy = policy, DefaultSeverity = DiagnosticSeverity.Warning })));
    }

    [Theory]
    [InlineData("{b}{a}{b}{a?{c}}", "placeholder 'b' is not a slot", "placeholder 'a' is not a slot", "placeholder 'c' is not a slot")]
    [InlineData("{ghost}{text?x}{text?y}{optional?z}", "placeholder 'ghost' is not a slot", "conditional segment 'text' names a slot that is not Optional", "conditional segment 'text' names a slot that is not Optional")]
    [InlineData("{text}{Optional}", "placeholder 'Optional' is not a slot", "slot 'optional' has no placeholder")]
    [InlineData("{ghost}{0}", "positional placeholders are not allowed; declare named slots")]
    [InlineData("{text} {", "template does not parse: unclosed '{' at offset 7")]
    [InlineData("{text?{optional?x}}", "template does not parse: conditional 'optional' at offset 6 is nested inside another conditional")]
    public void TemplateProblemsKeepTheirOrderAndRepeats(string template, params string[] problems)
    {
        Slot[] slots = template.StartsWith("{b}", StringComparison.Ordinal) ? [] : [new Slot("text", SlotKind.Text), new Slot("optional", SlotKind.Optional, SlotKind.Text)];

        Assert.Equal(problems.Select(problem => $"RegistryRulesContractTests.P0: {problem}"), Validate(With(Descriptor() with { Template = template }, slots, [])));
    }

    [Fact]
    public void ARepeatedSlotNameIsRefusedOnlyOnceTheTemplateIsNamed()
    {
        Slot[] slots = [new Slot("a", SlotKind.Text), new Slot("a", SlotKind.Text)];

        _ = Assert.Single(Validate(With(Descriptor() with { Template = "{0}" }, slots, [])));
        _ = Assert.Throws<ArgumentException>(() => Validate(With(Descriptor() with { Template = "{a}" }, slots, [])));
    }

    [Fact]
    public void LookupIsOrdinalAndReturnsTheFirstRegistration()
    {
        var first = Descriptor() with { Title = "First" };
        var index = Index(first, Descriptor() with { Title = "Second" });

        Assert.Same(first, index.Find("MIST9001"));
        Assert.True(index.TryGet(Number, out var found));
        Assert.Same(first, found);
        Assert.Null(index.Find("mist9001"));
        Assert.False(index.TryGet(default, out var absent));
        Assert.Null(absent);
        _ = Assert.Throws<ArgumentNullException>(() => index.Find(null!));
    }

    [Fact]
    public void AnAbsentNumberReadsTheEmptyRegistration()
    {
        var empty = Descriptor() with { Number = DiagnosticNumber.Mint("") };

        Assert.True(Index(empty).TryGet(default, out var found));
        Assert.Same(empty, found);
        _ = Assert.Throws<ArgumentNullException>(() => Index(Descriptor() with { Number = default }));
    }

    [Fact]
    public void ACategoryListsItsDescriptorsInDeclarationOrder()
    {
        var first = Descriptor() with { Number = DiagnosticNumber.Mint("MIST9003"), Category = DiagnosticCategory.Interop };
        var other = Descriptor();
        var second = Descriptor() with { Number = DiagnosticNumber.Mint("MIST9002"), Category = DiagnosticCategory.Interop };
        var index = Index(first, other, second);

        Assert.Equal([first, second], index.InCategory(DiagnosticCategory.Interop), ReferenceEqualityComparer.Instance);
        Assert.Empty(index.InCategory(DiagnosticCategory.Ice));
    }

    [Fact]
    public void TheSelectedTargetHoldsTheRegistryDecisions()
    {
        var target = typeof(RegistryRulesContractTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        Assert.All(
            [typeof(RegistryRules), typeof(RegistryNumbers), typeof(RegistryVocabulary), typeof(IRegistryDeclaration)],
            type => Assert.Equal(target, type.Assembly.GetName().Name));
        Assert.Equal(
            target == typeof(RegistryIndex).Assembly.GetName().Name,
            typeof(RegistryIndex).Assembly.GetTypes().Any(type => type.Name == nameof(RegistryRules)));
    }

    private static string[] Validate(params MistDiagnostic[] descriptors)
    {
        return [.. RegistryValidator.Validate(Entries(descriptors), [])];
    }

    private static RegistryIndex Index(params MistDiagnostic[] descriptors)
    {
        return new RegistryIndex(Entries(descriptors), []);
    }

    private static ImmutableArray<RegistryEntry> Entries(MistDiagnostic[] descriptors)
    {
        return [.. descriptors.Select((descriptor, position) => new RegistryEntry(typeof(RegistryRulesContractTests), $"P{position}", descriptor))];
    }

    private static MistDiagnostic With(MistDiagnostic descriptor, Slot[] slots, DiagnosticNumber[] related)
    {
        return new MistDiagnostic(
            descriptor.Number, descriptor.Title, descriptor.Template, descriptor.Description, descriptor.Category,
            descriptor.Policy, descriptor.DefaultSeverity, [.. slots], [.. related]);
    }

    private static MistDiagnostic Descriptor()
    {
        return new MistDiagnostic(
            Number, "Probe value", "Value is probed.", "Remove the probed value.",
            DiagnosticCategory.Typ, PolicyClass.Fixed, DiagnosticSeverity.Error);
    }
}