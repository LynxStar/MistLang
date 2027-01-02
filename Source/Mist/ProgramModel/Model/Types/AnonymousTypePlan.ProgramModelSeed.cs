using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Model.Types;

internal readonly struct AnonymousFieldPlan
{
    public string Name { get; }
    public IMistType Type { get; }
    public OwnershipKind Ownership { get; }
    public Accessibility Access { get; }

    public AnonymousFieldPlan(string name, IMistType stored)
    {
        Name = name;
        Type = stored;
        Ownership = OwnershipKind.Unrestricted;
        Access = Accessibility.Public;
    }
}

internal static class AnonymousTypePlan
{
    public static IReadOnlyList<AnonymousFieldPlan> Fields(IReadOnlyList<string> names, IReadOnlyList<IMistType> types)
    {
        var fields = new List<AnonymousFieldPlan>(names.Count);
        for(var i = 0; i < names.Count; i++)
        {
            fields.Add(new AnonymousFieldPlan(names[i], types[i]));
        }

        return fields;
    }

    public static string Spell(IReadOnlyList<string> names, IReadOnlyList<IMistType> types, bool qualify)
    {
        var parts = new List<string>(names.Count);
        for(var i = 0; i < names.Count; i++)
        {
            parts.Add($"{names[i]}: {(qualify ? types[i].FullyQualifiedName : types[i].Name)}");
        }

        return $"{{ {string.Join(", ", parts)} }}";
    }
}