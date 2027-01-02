using System.Collections.Immutable;

namespace Mist.Common.Diagnostics;

internal interface IRegistryDeclaration
{
    string Field { get; }

    string? Number { get; }

    string Title { get; }

    string Template { get; }

    string Description { get; }

    string Category { get; }

    string Policy { get; }

    string Severity { get; }

    int SlotCount { get; }

    int RelatedCount { get; }

    string SlotName(int slot);

    string SlotKind(int slot);

    string? Related(int position);
}

internal sealed class RegistryRules
{
    private readonly ImmutableArray<string>.Builder problems;

    private RegistryRules()
    {
        problems = ImmutableArray.CreateBuilder<string>();
    }

    public static ImmutableArray<string> Validate(IReadOnlyList<IRegistryDeclaration> declarations, IReadOnlyList<string> tombstones)
    {
        var rules = new RegistryRules();
        var retired = new HashSet<string>(tombstones, StringComparer.Ordinal);
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach(var declaration in declarations)
        {
            if(declaration.Number is { } number)
            {
                _ = known.Add(number);
            }
        }

        rules.CheckDuplicates(declarations);
        foreach(var declaration in declarations)
        {
            rules.CheckNumber(declaration, retired);
            rules.CheckTitle(declaration);
            rules.CheckDescription(declaration);
            rules.CheckClassification(declaration);
            rules.CheckTemplate(declaration);
            rules.CheckRelated(declaration, known);
        }

        return rules.problems.ToImmutable();
    }

    private void CheckDuplicates(IReadOnlyList<IRegistryDeclaration> declarations)
    {
        var numbers = new List<string>();
        var fields = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach(var declaration in declarations)
        {
            var number = declaration.Number ?? "";
            if(!fields.ContainsKey(number))
            {
                numbers.Add(number);
                fields.Add(number, new List<string>());
            }

            fields[number].Add(declaration.Field);
        }

        foreach(var number in numbers)
        {
            if(fields[number].Count > 1)
            {
                problems.Add($"{number}: declared by {string.Join(", ", fields[number])}");
            }
        }
    }

    private void CheckNumber(IRegistryDeclaration declaration, HashSet<string> retired)
    {
        var number = declaration.Number ?? "";
        if(!RegistryVocabulary.IsNumber(number))
        {
            problems.Add($"{declaration.Field}: number '{number}' is malformed");
        }
        else if(retired.Contains(number))
        {
            problems.Add($"{declaration.Field}: number '{number}' is a tombstone");
        }
    }

    private void CheckTitle(IRegistryDeclaration declaration)
    {
        var title = declaration.Title;
        if(string.IsNullOrWhiteSpace(title))
        {
            problems.Add($"{declaration.Field}: title is missing");
            return;
        }

        if(WordCount(title) > 6)
        {
            problems.Add($"{declaration.Field}: title '{title}' has more than six words");
        }

        if(!char.IsUpper(title[0]))
        {
            problems.Add($"{declaration.Field}: title '{title}' is not in sentence case");
        }

        if(".!?:;,".Contains(title[^1]))
        {
            problems.Add($"{declaration.Field}: title '{title}' ends in punctuation");
        }
    }

    private void CheckDescription(IRegistryDeclaration declaration)
    {
        var description = declaration.Description;
        if(string.IsNullOrWhiteSpace(description))
        {
            problems.Add($"{declaration.Field}: description is missing");
        }
        else if(description.Contains('\n'))
        {
            problems.Add($"{declaration.Field}: description is not one paragraph");
        }
        else if(description.Trim() == declaration.Template.Trim())
        {
            problems.Add($"{declaration.Field}: description repeats the template");
        }
    }

    private void CheckClassification(IRegistryDeclaration declaration)
    {
        var category = declaration.Category;
        var policy = declaration.Policy;
        var defaultsToError = declaration.Severity == "Error";
        if(!RegistryVocabulary.IsCategory(category))
        {
            problems.Add($"{declaration.Field}: category '{category}' is not one of the thirteen tokens");
        }

        if(!RegistryVocabulary.IsPolicy(policy))
        {
            problems.Add($"{declaration.Field}: policy class '{policy}' is unknown");
        }

        if(policy != "Fixed" && defaultsToError)
        {
            problems.Add($"{declaration.Field}: a {policy} descriptor cannot default to Error");
        }

        if(category == "Ice" && !defaultsToError)
        {
            problems.Add($"{declaration.Field}: an ICE descriptor must default to Error");
        }
    }

    private void CheckTemplate(IRegistryDeclaration declaration)
    {
        if(string.IsNullOrWhiteSpace(declaration.Template))
        {
            problems.Add($"{declaration.Field}: template is missing");
            return;
        }

        var parse = TemplateParser.Parse(declaration.Template);
        if(parse.Segments is { } segments)
        {
            CheckSlots(declaration, segments);
        }
        else
        {
            problems.Add($"{declaration.Field}: template does not parse: {parse.Error}");
        }
    }

    private void CheckSlots(IRegistryDeclaration declaration, ImmutableArray<TemplateSegment> segments)
    {
        var names = TemplateSlots.Placeholders(segments);
        foreach(var name in names)
        {
            if(TemplateName.IsIndex(name))
            {
                problems.Add($"{declaration.Field}: positional placeholders are not allowed; declare named slots");
                return;
            }
        }

        var slots = new Dictionary<string, int>(StringComparer.Ordinal);
        for(var slot = 0; slot < declaration.SlotCount; slot++)
        {
            slots.Add(declaration.SlotName(slot), slot);
        }

        var placeholders = new HashSet<string>(StringComparer.Ordinal);
        foreach(var name in names)
        {
            if(placeholders.Add(name) && !slots.ContainsKey(name))
            {
                problems.Add($"{declaration.Field}: placeholder '{name}' is not a slot");
            }
        }

        for(var slot = 0; slot < declaration.SlotCount; slot++)
        {
            if(!placeholders.Contains(declaration.SlotName(slot)))
            {
                problems.Add($"{declaration.Field}: slot '{declaration.SlotName(slot)}' has no placeholder");
            }
        }

        foreach(var name in TemplateSlots.Conditionals(segments))
        {
            if(slots.TryGetValue(name, out var slot) && declaration.SlotKind(slot) != "Optional")
            {
                problems.Add($"{declaration.Field}: conditional segment '{name}' names a slot that is not Optional");
            }
        }
    }

    private void CheckRelated(IRegistryDeclaration declaration, HashSet<string> known)
    {
        for(var position = 0; position < declaration.RelatedCount; position++)
        {
            var related = declaration.Related(position) ?? "";
            if(!known.Contains(related))
            {
                problems.Add($"{declaration.Field}: related number '{related}' is not in the registry");
            }
        }
    }

    private static int WordCount(string title)
    {
        var words = 0;
        for(var position = 0; position < title.Length; position++)
        {
            if(title[position] != ' ' && (position == 0 || title[position - 1] == ' '))
            {
                words++;
            }
        }

        return words;
    }
}