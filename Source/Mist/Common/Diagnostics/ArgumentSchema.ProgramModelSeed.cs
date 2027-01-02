namespace Mist.Common.Diagnostics;

internal enum PayloadForm
{
    Single,
    Optional,
    Sequence,
}

internal interface ISlotValueReading
{
    int Kind { get; }

    PayloadForm Form { get; }

    int? ElementKind { get; }

    int? ItemCount { get; }

    ISlotValueReading? Item(int index);
}

internal interface ISchemaArguments : ITemplateArguments
{
    string Template { get; }

    int SlotKind(int slot);

    int? SlotElementKind(int slot);

    ISlotValueReading? Argument(int argument);

    string KindName(int kind);
}

internal static class ArgumentSchema
{
    public static string? Breach(ISchemaArguments arguments)
    {
        var parse = TemplateParser.Parse(arguments.Template);
        if(parse.Segments is not { } segments)
        {
            return $"the template does not parse: {parse.Error}";
        }

        var placeholders = TemplateSlots.Placeholders(segments);
        if(placeholders.Count == 0)
        {
            return null;
        }

        return TemplateSlots.ArePositional(segments) ? PositionalBreach(placeholders, arguments) : NamedBreach(arguments);
    }

    private static string? PositionalBreach(IReadOnlyList<string> placeholders, ISchemaArguments arguments)
    {
        var highest = placeholders.Max(name => TemplateName.IndexOf(name) ?? 0);
        if(highest >= arguments.ArgumentCount)
        {
            return $"placeholder {{{highest}}} has no argument ({arguments.ArgumentCount} supplied)";
        }

        for(var i = 0; i < arguments.ArgumentCount; i++)
        {
            if(Malformed($"argument {i}", arguments.Argument(i), arguments) is { } reason)
            {
                return reason;
            }
        }

        return null;
    }

    private static string? NamedBreach(ISchemaArguments arguments)
    {
        if(arguments.ArgumentCount != arguments.SlotCount)
        {
            return $"{arguments.SlotCount} slots declared but {arguments.ArgumentCount} arguments supplied";
        }

        for(var i = 0; i < arguments.SlotCount; i++)
        {
            if(SlotBreach(i, arguments) is { } reason)
            {
                return reason;
            }
        }

        return null;
    }

    private static string? SlotBreach(int slot, ISchemaArguments arguments)
    {
        var subject = $"slot '{arguments.SlotName(slot)}'";
        if(arguments.Argument(slot) is not { } value)
        {
            return $"{subject} is null";
        }

        var declared = arguments.SlotKind(slot);
        if(value.Kind != declared)
        {
            return $"{subject} is {arguments.KindName(declared)} but the argument is {arguments.KindName(value.Kind)}";
        }

        if(arguments.SlotElementKind(slot) is { } expected && value.ElementKind != expected)
        {
            var carried = value.ElementKind is { } element ? arguments.KindName(element) : "";
            return $"{subject} carries {arguments.KindName(expected)} but the argument carries {carried}";
        }

        return Malformed(subject, value, arguments);
    }

    private static string? Malformed(string subject, ISlotValueReading? value, ISchemaArguments names)
    {
        if(value is null)
        {
            return $"{subject} is null";
        }

        if(value.ElementKind is not { } expected)
        {
            return null;
        }

        if(value.ItemCount is not { } count)
        {
            return $"{subject} has no item list";
        }

        for(var i = 0; i < count; i++)
        {
            if(Payload(subject, expected, value, i, names) is { } reason)
            {
                return reason;
            }
        }

        return null;
    }

    private static string? Payload(string subject, int expected, ISlotValueReading composite, int index, ISchemaArguments names)
    {
        var position = composite.Form == PayloadForm.Optional ? "its value" : $"item {index}";
        if(composite.Item(index) is not { } item)
        {
            return $"{subject} has a null {position}";
        }

        return item.Kind != expected
            ? $"{subject} carries {names.KindName(expected)} but {position} is {names.KindName(item.Kind)}"
            : Malformed($"{subject} {position}", item, names);
    }
}