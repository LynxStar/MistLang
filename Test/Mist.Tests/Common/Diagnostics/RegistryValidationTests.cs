using System.Reflection;
using Mist.Common.Diagnostics;

namespace Mist.Tests.Common.Diagnostics;

[Trait("Tier", "1")]
public sealed class RegistryValidationTests
{
    [Fact]
    public void TheRegistryIndexIsValid()
    {
        var problems = DiagnosticRegistry.Index.Validate();

        Assert.True(problems.IsEmpty, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void TheIndexIsBuiltOnceAndHoldsEveryRegistryField()
    {
        var index = DiagnosticRegistry.Index;

        Assert.Same(index, DiagnosticRegistry.Index);
        Assert.True(index.Entries.Length > 400, $"{index.Entries.Length} entries");
        Assert.Contains(index.Entries, entry => entry.Field == "ProgramModelDiagnostics.NotCallable");
        Assert.Contains(index.Entries, entry => entry.Field == "LexerDiagnostics.LexError");
        Assert.True(index.TryGet(DriverDiagnostics.ProjectFileNotFound.Number, out var found));
        Assert.Same(DriverDiagnostics.ProjectFileNotFound, found);
        Assert.All(index.Entries, entry => Assert.True(entry.DeclaringType.Namespace == "Mist.Common.Diagnostics"));
    }

    [Fact]
    public void EveryDescriptorDeclaresEveryField()
    {
        Assert.All(DiagnosticRegistry.Index.Descriptors, descriptor =>
        {
            Assert.False(string.IsNullOrWhiteSpace(descriptor.Title));
            Assert.False(string.IsNullOrWhiteSpace(descriptor.Description));
            Assert.False(string.IsNullOrWhiteSpace(descriptor.Template));
            Assert.True(Enum.IsDefined(descriptor.Category));
            Assert.True(Enum.IsDefined(descriptor.Policy));
        });
    }

    [Fact]
    public void TheIndexListsEveryClassThatDeclaresADescriptor()
    {
        var declaring = typeof(DiagnosticRegistry).Assembly.GetTypes()
            .Where(type => type.Namespace == typeof(DiagnosticRegistry).Namespace && type.IsClass)
            .Where(type => type.GetFields(BindingFlags.Public | BindingFlags.Static)
                .Any(field => field.IsInitOnly && field.FieldType == typeof(MistDiagnostic)))
            .Select(type => type.FullName)
            .Order(StringComparer.Ordinal);

        var indexed = DiagnosticRegistry.Index.Entries.Select(entry => entry.DeclaringType.FullName).Distinct();

        Assert.Equal(declaring, indexed);
    }

    [Fact]
    public void AFixtureIsNotInTheIndex()
    {
        var fixture = DiagnosticFixtures.Descriptor("FIXTURE_PROBE", "probe");

        Assert.False(DiagnosticRegistry.Index.TryGet(fixture.Number, out _));
    }

    [Fact]
    public void TheCategoryTokensAreTheThirteenOfTheSpecification()
    {
        var tokens = Enum.GetValues<DiagnosticCategory>().Select(category => category.Token()).ToArray();

        Assert.Equal(["SYN", "NAM", "TYP", "DEC", "FLW", "OWN", "EFF", "INT", "BCK", "CFG", "DEP", "IOX", "ICE"], tokens);
    }

    [Theory]
    [InlineData("tombstone")]
    [InlineData("missing-title")]
    [InlineData("long-title")]
    [InlineData("missing-description")]
    [InlineData("description-repeats-template")]
    [InlineData("unknown-category")]
    [InlineData("placeholder-without-slot")]
    [InlineData("slot-without-placeholder")]
    [InlineData("bad-brace-escape")]
    [InlineData("promotable-error")]
    [InlineData("optional-error")]
    [InlineData("ice-warning")]
    [InlineData("conditional-on-non-optional")]
    public void APlantedFaultFailsValidation(string fault)
    {
        var (entries, tombstones) = Plant(fault);

        var problems = RegistryValidator.Validate(entries, tombstones);

        _ = Assert.Single(problems);
    }

    [Theory]
    [InlineData("MIST9999\n")]
    [InlineData("MIST9999\r")]
    [InlineData("MIST9999\r\n")]
    [InlineData("\nMIST9999")]
    [InlineData("MIST9999 ")]
    [InlineData("mist9999")]
    [InlineData("MIST0000")]
    [InlineData("MIST999")]
    [InlineData("MIST99999")]
    [InlineData("mist-second")]
    public void MalformedNumbersAreRejected(string number)
    {
        var entry = Entry("Probe", number, "Probe value", "Value is probed.", "Remove the probed value.");

        var problem = Assert.Single(RegistryValidator.Validate([entry], []));

        Assert.Equal($"{entry.Field}: number '{number}' is malformed", problem);
    }

    [Theory]
    [InlineData("MIST0001")]
    [InlineData("MIST9999")]
    public void CanonicalNumberBoundsAreAccepted(string number)
    {
        var entry = Entry("Probe", number, "Probe value", "Value is probed.", "Remove the probed value.");

        Assert.Empty(RegistryValidator.Validate([entry], []));
    }

    [Fact]
    public void DuplicateNumberIdentifiesOnlyItsDeclaringFields()
    {
        var (entries, tombstones) = Plant("duplicate");
        var unrelated = Entry("Unrelated", "MIST9003", "Unrelated probe", "A separate value was probed.", "Remove the separate value.");

        var problem = Assert.Single(RegistryValidator.Validate([.. entries, unrelated], tombstones));

        Assert.StartsWith("MIST9001:", problem, StringComparison.Ordinal);
        Assert.Contains("RegistryValidationTests.First", problem, StringComparison.Ordinal);
        Assert.Contains("RegistryValidationTests.Second", problem, StringComparison.Ordinal);
        Assert.DoesNotContain("RegistryValidationTests.Unrelated", problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("MIST9998")]
    [InlineData("MIST9099")]
    public void RelatedNumberMustIdentifyAnActiveDescriptor(string number)
    {
        var (entries, tombstones) = Plant("none");
        var source = entries[1];
        var referring = source with { Descriptor = Related(source.Descriptor, DiagnosticNumber.Mint(number)) };

        var problem = Assert.Single(RegistryValidator.Validate([entries[0], referring], tombstones));

        Assert.Equal($"RegistryValidationTests.Second: related number '{number}' is not in the registry", problem);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RelatedNumberResolvesInEitherDeclarationOrder(bool targetFirst)
    {
        var (entries, tombstones) = Plant("none");
        var target = entries[0];
        var source = entries[1];
        var referring = source with { Descriptor = Related(source.Descriptor, target.Descriptor.Number) };
        RegistryEntry[] orderedEntries = targetFirst ? [target, referring] : [referring, target];

        Assert.Empty(RegistryValidator.Validate(orderedEntries, tombstones));
    }

    [Fact]
    public void ASoundPlantedRegistryPasses()
    {
        var (entries, tombstones) = Plant("none");

        Assert.Empty(RegistryValidator.Validate(entries, tombstones));
    }

    [Theory]
    [InlineData("probe value", "The probe found a value. Remove it.", PolicyClass.Fixed, "sentence case")]
    [InlineData("Probe value.", "The probe found a value. Remove it.", PolicyClass.Fixed, "ends in punctuation")]
    [InlineData("Probe value", "The probe found a value.\n\nRemove it.", PolicyClass.Fixed, "one paragraph")]
    [InlineData("Probe value", "The probe found a value. Remove it.", (PolicyClass)99, "policy class")]
    public void InvalidDescriptorMetadataIsRejected(string title, string description, PolicyClass policy, string expectedProblem)
    {
        var entry = Entry("Probe", "MIST9001", title, "Value is probed.", description);
        var descriptor = entry.Descriptor with { Policy = policy, DefaultSeverity = DiagnosticSeverity.Warning };

        var problem = Assert.Single(RegistryValidator.Validate([entry with { Descriptor = descriptor }], []));

        Assert.Contains(expectedProblem, problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Value '{0}'.", false)]
    [InlineData("Value '{0}'.", true)]
    [InlineData("Value '{name}' and '{0}'.", false)]
    [InlineData("Value{name? '{0}' here}.", false)]
    public void PositionalPlaceholdersAreRejected(string template, bool numericSchema)
    {
        Slot[] slots = numericSchema ? [new Slot("0", SlotKind.Text)] : [];
        var entry = Entry("Probe", "MIST9001", "Probe value", template, "Remove the probed value.", slots);

        var problem = Assert.Single(RegistryValidator.Validate([entry], []));

        Assert.Contains("positional", problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Nothing is named.")]
    [InlineData("Literal {{0}} and {{name}} braces.")]
    public void ZeroSlotTemplatesAreValid(string template)
    {
        var entry = Entry("Probe", "MIST9001", "Probe value", template, "Remove the probed value.");

        Assert.Empty(RegistryValidator.Validate([entry], []));
    }

    [Theory]
    [InlineData("", false)]
    [InlineData(" \t", false)]
    [InlineData(" \t", true)]
    public void MissingTemplatesAreReportedBeforeSlotReconciliation(string template, bool declaresSlot)
    {
        Slot[] slots = declaresSlot ? [new Slot("value", SlotKind.Text)] : [];
        var entry = Entry("Probe", "MIST9001", "Probe value", template, "Remove the probed value.", slots);

        var problem = Assert.Single(RegistryValidator.Validate([entry], []));

        Assert.Equal($"{entry.Field}: template is missing", problem);
    }

    [Fact]
    public void NamedSchemasAllowRepeatedSlotsAndOptionalSegments()
    {
        var entry = Entry("Probe", "MIST9001", "Probe value",
            "Value '{name}' repeats '{name}'{detail? with '{detail}' here}.", "Remove the probed value.",
            new Slot("name", SlotKind.Name), new Slot("detail", SlotKind.Optional, SlotKind.Text));

        Assert.Empty(RegistryValidator.Validate([entry], []));
    }

    private static (RegistryEntry[] Entries, Tombstone[] Tombstones) Plant(string fault)
    {
        var first = Entry("First", "MIST9001", "First probe", "Value '{value}' is probed.", "A probe found a value; remove it.", new Slot("value", SlotKind.Text));
        var second = Entry("Second", "MIST9002", "Second probe", "Name '{name}' is probed.", "A probe found a name; rename it.", new Slot("name", SlotKind.Name));
        Tombstone[] tombstones = [new Tombstone(DiagnosticNumber.Mint("MIST9099"), "Retired probe", "0000000")];

        var planted = fault switch
        {
            "none" => second,
            "duplicate" => second with { Descriptor = second.Descriptor with { Number = first.Descriptor.Number } },
            "tombstone" => second with { Descriptor = second.Descriptor with { Number = tombstones[0].Number } },
            "missing-title" => second with { Descriptor = second.Descriptor with { Title = "" } },
            "long-title" => second with { Descriptor = second.Descriptor with { Title = "A title of far too many words here" } },
            "missing-description" => second with { Descriptor = second.Descriptor with { Description = " " } },
            "description-repeats-template" => second with { Descriptor = second.Descriptor with { Description = second.Descriptor.Template } },
            "unknown-category" => second with { Descriptor = second.Descriptor with { Category = (DiagnosticCategory)99 } },
            "placeholder-without-slot" => second with { Descriptor = second.Descriptor with { Template = "Name '{name}' and '{other}'." } },
            "slot-without-placeholder" => second with { Descriptor = second.Descriptor with { Template = "Nothing named." } },
            "bad-brace-escape" => second with { Descriptor = second.Descriptor with { Template = "Name '{name}' } here." } },
            "promotable-error" => second with { Descriptor = second.Descriptor with { Policy = PolicyClass.Promotable } },
            "optional-error" => second with { Descriptor = second.Descriptor with { Policy = PolicyClass.Optional } },
            "ice-warning" => second with { Descriptor = second.Descriptor with { Category = DiagnosticCategory.Ice, DefaultSeverity = DiagnosticSeverity.Warning } },
            "conditional-on-non-optional" => second with { Descriptor = second.Descriptor with { Template = "Name{name? '{name}'}." } },
            _ => throw new ArgumentOutOfRangeException(nameof(fault)),
        };

        return ([first, planted], tombstones);
    }

    private static MistDiagnostic Related(MistDiagnostic descriptor, DiagnosticNumber related)
    {
        return new MistDiagnostic(
            descriptor.Number, descriptor.Title, descriptor.Template, descriptor.Description, descriptor.Category,
            descriptor.Policy, descriptor.DefaultSeverity, descriptor.Slots, [related]);
    }

    private static RegistryEntry Entry(string field, string number, string title, string template, string description, params Slot[] slots)
    {
        var descriptor = new MistDiagnostic(
            DiagnosticNumber.Mint(number),
            Title: title,
            Template: template,
            Description: description,
            Category: DiagnosticCategory.Typ,
            Policy: PolicyClass.Fixed,
            DefaultSeverity: DiagnosticSeverity.Error,
            Slots: [.. slots]);

        return new RegistryEntry(typeof(RegistryValidationTests), field, descriptor);
    }
}