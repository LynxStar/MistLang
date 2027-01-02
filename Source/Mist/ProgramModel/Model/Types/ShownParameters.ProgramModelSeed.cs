using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Model.Types;

internal sealed class ShownParameter(ITypeParameter parameter)
{
    public ITypeParameter Parameter { get; } = parameter;

    public string? Label { get; set; }
}

internal sealed class ShownParameters(ITypeReading reading)
{
    private readonly List<ShownParameter> shown = [];

    public string? Show(ITypeParameter parameter)
    {
        foreach(var known in shown)
        {
            if(ReferenceEquals(known.Parameter, parameter))
            {
                return known.Label;
            }
        }

        shown.Add(new ShownParameter(parameter));
        return null;
    }

    public bool Distinguish()
    {
        var names = new Dictionary<string, int>();
        foreach(var known in shown)
        {
            Count(names, known.Parameter.Name);
        }

        var labels = new Dictionary<string, int>();
        var collides = false;
        foreach(var known in shown)
        {
            if(names[known.Parameter.Name] > 1)
            {
                var label = Declared(known.Parameter, false);
                known.Label = label;
                Count(labels, label);
                collides = true;
            }
        }

        foreach(var known in shown)
        {
            if(known.Label is string label && labels[label] > 1)
            {
                known.Label = Declared(known.Parameter, true);
            }
        }

        return collides;
    }

    private static void Count(Dictionary<string, int> counts, string text)
    {
        counts[text] = counts.GetValueOrDefault(text) + 1;
    }

    private string Declared(ITypeParameter parameter, bool detailed)
    {
        var name = TypeSpelling.StripArity(parameter.Name);
        if(reading.DeclaringMethodOf(parameter) is IMethod method)
        {
            return $"{name} of {DeclaredBy(method, detailed)}";
        }

        if(parameter.DeclaringType is IMistType owner)
        {
            return $"{name} of type {OwnerName(owner, detailed)}";
        }

        if(reading.ExtensionBlockOf(parameter) is IExtensionBlock block)
        {
            var receiver = "";
            if(reading.ReceiverTypeOf(block) is IMistType received)
            {
                receiver = Spell(received);
            }

            return $"{name} of extension({receiver} {block.ReceiverParameterName})";
        }

        return name;
    }

    private string DeclaredBy(IMethod method, bool detailed)
    {
        var kind = "method";
        if(reading.IsExtensionMethod(method))
        {
            kind = "extension method";
        }

        var owner = "";
        if(reading.DeclaringTypeOf(method) is IMistType declaring)
        {
            owner = $"{OwnerName(declaring, detailed)}.";
        }

        var signature = "";
        if(detailed)
        {
            var parameters = new List<string>();
            foreach(var parameter in method.Parameters)
            {
                parameters.Add(Spell(parameter.Type));
            }

            signature = $"({string.Join(", ", parameters)})";
        }

        return $"{kind} {owner}{method.Name}{signature}";
    }

    private string Spell(IMistType type)
    {
        return TypeSpelling.Spell(type, reading, SpellingMode.Source, null, null);
    }

    private static string OwnerName(IMistType owner, bool detailed)
    {
        if(detailed)
        {
            return TypeSpelling.StripArity(owner.FullyQualifiedName);
        }

        return TypeSpelling.StripArity(owner.Name);
    }
}