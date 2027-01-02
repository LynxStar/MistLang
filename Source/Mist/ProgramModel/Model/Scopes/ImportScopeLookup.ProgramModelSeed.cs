using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Model.Scopes;

internal interface IImportLevel
{
    IMistType ErrorType { get; }
    IMistType? FindType(string namespaceName, string name);
}

internal interface INamespaceLookup
{
    IMistType? FindType(string namespaceName, string name);
    bool IsKnownNamespace(string name);
    LookupResult NamespaceNamed(string name);
}

internal sealed class ImportConflict(string first, string last)
{
    public string First { get; } = first;

    public string Last { get; } = last;
}

internal readonly struct ImportAnswer(LookupResult result, ImportConflict? conflict)
{
    public LookupResult Result { get; } = result;

    public ImportConflict? Conflict { get; } = conflict;
}

internal sealed class ImportList
{
    private readonly List<string> names = [];

    public IReadOnlyList<string> Names => names;

    public void Declare(string namespaceName)
    {
        if(!names.Contains(namespaceName))
        {
            names.Add(namespaceName);
        }
    }

    public void Withdraw(string namespaceName)
    {
        _ = names.Remove(namespaceName);
    }

    public ImportAnswer Lookup(string name, IImportLevel level)
    {
        var declared = Tier(name, fromMistSource: true, level);

        return declared.Result is NotFoundResult ? Tier(name, fromMistSource: false, level) : declared;
    }

    private ImportAnswer Tier(string name, bool fromMistSource, IImportLevel level)
    {
        IMistType? match = null;
        var first = "";
        string? last = null;
        foreach(var imported in names)
        {
            var found = level.FindType(imported, name);
            if(found is null || found.Assembly.HasMistSource != fromMistSource)
            {
                continue;
            }

            if(match is null)
            {
                match = found;
                first = imported;
            }
            else if(!ReferenceEquals(match, found))
            {
                last = imported;
            }
        }

        if(last is not null)
        {
            return new ImportAnswer(new TypeResult(level.ErrorType), new ImportConflict(first, last));
        }

        return new ImportAnswer(match is null ? new NotFoundResult() : new TypeResult(match), null);
    }
}

internal sealed class TopLevelTypes
{
    private readonly Dictionary<string, IMistType> types = [];

    public void Declare(string name, IMistType declared)
    {
        types[name] = declared;
    }

    public void Replace(IMistType replaced, IMistType replacement)
    {
        if(types.TryGetValue(replaced.Name, out var held) && ReferenceEquals(held, replaced))
        {
            types[replaced.Name] = replacement;
        }
    }

    public ImportAnswer Lookup(string name, ImportList imports, IImportLevel level)
    {
        return types.TryGetValue(name, out var declared)
            ? new ImportAnswer(new TypeResult(declared), null)
            : imports.Lookup(name, level);
    }
}

internal static class NamespaceLookup
{
    public static LookupResult Resolve(string namespaceName, string name, INamespaceLookup level)
    {
        if(level.FindType(namespaceName, name) is { } found)
        {
            return new TypeResult(found);
        }

        var nested = string.IsNullOrEmpty(namespaceName) ? name : $"{namespaceName}.{name}";

        return level.IsKnownNamespace(nested) ? level.NamespaceNamed(nested) : new NotFoundResult();
    }
}