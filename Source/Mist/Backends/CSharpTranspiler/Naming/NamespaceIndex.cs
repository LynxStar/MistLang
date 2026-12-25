namespace Mist.Backends.CSharpTranspiler.Naming;

internal sealed class NamespaceIndex
{
    private readonly Dictionary<string, HashSet<string>> types = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> namespaces = new(StringComparer.Ordinal);

    public void DeclareType(string namespaceName, string typeName)
    {
        DeclareNamespace(namespaceName);
        _ = Members(types, namespaceName).Add(typeName);
    }

    public void DeclareNamespace(string namespaceName)
    {
        var name = namespaceName;
        while(name.Length > 0)
        {
            var dot = name.LastIndexOf('.');
            var parent = dot < 0 ? "" : name[..dot];
            if(!Members(namespaces, parent).Add(name[(dot + 1)..]))
            {
                return;
            }

            name = parent;
        }
    }

    public bool HoldsType(string namespaceName, string name)
    {
        return types.TryGetValue(namespaceName, out var held) && held.Contains(name);
    }

    public bool Holds(string namespaceName, string name)
    {
        return HoldsType(namespaceName, name)
            || (namespaces.TryGetValue(namespaceName, out var held) && held.Contains(name));
    }

    private static HashSet<string> Members(Dictionary<string, HashSet<string>> table, string namespaceName)
    {
        if(!table.TryGetValue(namespaceName, out var members))
        {
            members = new HashSet<string>(StringComparer.Ordinal);
            table[namespaceName] = members;
        }

        return members;
    }
}