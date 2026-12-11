using Mist.Common.Diagnostics;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "1")]
public sealed class SlotDiagnosticDescriptorTests
{
    [Fact]
    public void TheSlotDiagnosticsTookTheLowestNumbersAboveEveryOneIssuedBeforeThem()
    {
        MistDiagnostic[] minted =
        [
            ProgramModelDiagnostics.SlotValueOutsideBody, null!,
            null!, ProgramModelDiagnostics.SlotNotInferable,
            null!, BackendDiagnostics.TypeValueOfValueRoutedClosing,
            null!, null!,
            BackendDiagnostics.ValueRoutedConstructorConstraintClosure, null!,
            BackendDiagnostics.CoincidingOverloads, BackendDiagnostics.InferredSlotNestedInArgument,
            BackendDiagnostics.ValueRoutedSlotOutOfReach, BackendDiagnostics.ValueRoutedParameterAsType,
            BackendDiagnostics.CoincidingUnionConstituents, BackendDiagnostics.SlotSensitiveClosingArgument,
            null!,
        ];
        var retired = DiagnosticRegistry.Index.Tombstones.Select(tombstone => tombstone.Number.Value).ToList();
        var issued = DiagnosticRegistry.Index.Descriptors.Select(descriptor => descriptor.Number.Value)
            .Concat(retired)
            .Where(number => string.CompareOrdinal(number, minted[0].Number.Value) < 0)
            .Max(number => int.Parse(number[4..], System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(["MIST0488", "MIST0489", "MIST0491", "MIST0493", "MIST0494", "MIST0496", "MIST0503", "MIST0628"], retired);
        Assert.Equal(
            Enumerable.Range(1, minted.Length).Select(offset => $"MIST{issued + offset:D4}"),
            minted.Select((descriptor, i) => descriptor?.Number.Value ?? retired.Single(number => number == $"MIST{issued + i + 1:D4}")));
    }

    [Fact]
    public void TheClosingDiagnosticsWereReMintedAboveEveryNumberIssuedOnEitherSide()
    {
        MistDiagnostic[] reminted = [ProgramAnalysisDiagnostics.ClosingNotProven, ProgramAnalysisDiagnostics.ClosingRefinementNotProven];
        var first = reminted.Min(descriptor => Numeral(descriptor.Number.Value));
        var issued = DiagnosticRegistry.Index.Descriptors.Select(descriptor => descriptor.Number.Value)
            .Concat(DiagnosticRegistry.Index.Tombstones.Select(tombstone => tombstone.Number.Value))
            .Select(Numeral)
            .Where(number => number < first)
            .Max();

        Assert.Equal([$"MIST{issued + 1:D4}", $"MIST{issued + 2:D4}"], reminted.Select(descriptor => descriptor.Number.Value));
    }

    [Fact]
    public void TheAbstractClosingDiagnosticsTookTheNumbersAboveEveryOneIssuedAndNameTheClosings()
    {
        MistDiagnostic[] minted = [ProgramModelDiagnostics.AbstractClosingAmbiguous, ProgramModelDiagnostics.AbstractClosingNeedsExactClass, ProgramAnalysisDiagnostics.AbstractValueWidens];
        var first = minted.Min(descriptor => Numeral(descriptor.Number.Value));
        var issued = DiagnosticRegistry.Index.Descriptors.Select(descriptor => descriptor.Number.Value)
            .Concat(DiagnosticRegistry.Index.Tombstones.Select(tombstone => tombstone.Number.Value))
            .Select(Numeral)
            .Where(number => number < first)
            .Max();
        var text = DiagnosticRenderer.Render(
            ProgramModelDiagnostics.AbstractClosingAmbiguous,
            [new TypeValue("Probe.Both", "Both"), new TypeValue("Probe.ISized<?>", "ISized<unknown>"),
                new SequenceValue(SlotKind.Type, [new TypeValue("Probe.ISized<1>", "ISized<1>"), new TypeValue("Probe.ISized<2>", "ISized<2>")], ItemPrefix: "'", ItemSuffix: "'")]);

        Assert.Equal(Enumerable.Range(1, 3).Select(offset => $"MIST{issued + offset:D4}"), minted.Select(descriptor => descriptor.Number.Value));
        Assert.Equal("'Both' converts to 'ISized<unknown>' through more than one of its closings: 'ISized<1>', 'ISized<2>'.", text);
    }

    [Fact]
    public void AnUnprovenClosingNamesBothTypesAndBothValues()
    {
        var text = DiagnosticRenderer.Render(
            ProgramAnalysisDiagnostics.ClosingNotProven,
            [new TypeValue("Standard.Array<Int32, m@1>", "int[m]"), new TypeValue("Standard.Array<Int32, n@2>", "int[n]"), new NameValue("m"), new NameValue("n"), new OptionalValue(SlotKind.Name, null), new OptionalValue(SlotKind.Name, null)]);

        Assert.Equal("'int[m]' is not proven to be 'int[n]': 'm' and 'n' are not proven identical.", text);
    }

    private static int Numeral(string number)
    {
        return int.Parse(number[4..], System.Globalization.CultureInfo.InvariantCulture);
    }
}