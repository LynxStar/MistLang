using Mist.Backends.CSharpTranspiler.Emitter;

namespace Mist.Backends.CSharpTranspiler.Naming;

/// <summary>
/// Which spelling of a type binds to it at one point of a generated file, following C#'s lookup of a
/// simple name: anything <paramref name="hidden"/> names wins first, then each enclosing namespace from
/// the innermost out, and only at the global namespace the types the file's using directives import.
/// The shortest trailing part of the full name that binds is written, and <c>global::</c> only when the
/// full name would not. Every simple name the scope might declare is in <paramref name="hidden"/>,
/// whatever it declares, so a name a local or a member could take over is never written short.
/// </summary>
internal sealed class NameScope(NamespaceIndex index, string enclosingNamespace, IReadOnlyList<string> usings, IReadOnlySet<string> hidden)
{
    private const string Suffix = "Attribute";

    public string Spell(TypeReference reference)
    {
        if(reference.Form == AttributeForm.Short)
        {
            return Shortest(reference)
                ?? Spell(reference with { Name = reference.Name + Suffix, Form = AttributeForm.Full });
        }

        return Shortest(reference) ?? "global::" + Prefix(reference, Segments(reference).Length) + Qualified(reference);
    }

    private string? Shortest(TypeReference reference)
    {
        var segments = Segments(reference);

        if(BindsBare(reference))
        {
            return Written(reference, verbatim: Lookup(reference.Name + Suffix, reference) != Bound.Nothing);
        }

        if(!LastSegmentIsUnique(reference))
        {
            return null;
        }

        for(var kept = 1; kept <= segments.Length; kept++)
        {
            var first = segments.Length - kept;
            if(Lookup(segments[first], reference) == Bound.To(string.Join('.', segments[..(first + 1)])))
            {
                return Prefix(reference, kept) + Qualified(reference);
            }
        }

        return null;
    }

    private bool BindsBare(TypeReference reference)
    {
        var intended = Bound.To(Join(reference.NamespaceName, reference.Name));
        return reference.Form switch
        {
            AttributeForm.Short => Lookup(reference.Name + Suffix, reference) == Bound.To(Join(reference.NamespaceName, reference.Name + Suffix))
                && Lookup(reference.Name, reference) == Bound.Nothing,
            _ => Lookup(reference.Name, reference) == intended,
        };
    }

    private bool LastSegmentIsUnique(TypeReference reference)
    {
        return reference.Form != AttributeForm.Short || !index.HoldsType(reference.NamespaceName, reference.Name);
    }

    private string Qualified(TypeReference reference)
    {
        return Written(reference, verbatim: index.HoldsType(reference.NamespaceName, reference.Name + Suffix));
    }

    private static string Written(TypeReference reference, bool verbatim)
    {
        var written = IdentifierSpelling.Of(reference.Name);
        return reference.Form == AttributeForm.Full && verbatim && written[0] != '@' ? "@" + written : written;
    }

    private static string Prefix(TypeReference reference, int kept)
    {
        var segments = Segments(reference);
        return string.Concat(segments[(segments.Length - kept)..].Select(segment => IdentifierSpelling.Of(segment) + "."));
    }

    private Bound Lookup(string name, TypeReference intended)
    {
        if(hidden.Contains(name))
        {
            return Bound.Other;
        }

        for(var level = enclosingNamespace; ; level = Parent(level))
        {
            if(Holds(level, name, intended))
            {
                return Bound.To(Join(level, name));
            }

            if(level.Length == 0)
            {
                break;
            }
        }

        var imported = usings
            .Where(imported => HoldsType(imported, name, intended))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return imported.Count switch
        {
            0 => Bound.Nothing,
            1 => Bound.To(Join(imported[0], name)),
            _ => Bound.Other,
        };
    }

    private bool Holds(string namespaceName, string name, TypeReference intended)
    {
        var full = Join(namespaceName, name);
        return index.Holds(namespaceName, name)
            || HoldsType(namespaceName, name, intended)
            || intended.NamespaceName == full
            || intended.NamespaceName.StartsWith(full + ".", StringComparison.Ordinal);
    }

    private bool HoldsType(string namespaceName, string name, TypeReference intended)
    {
        var declared = intended.Form == AttributeForm.Short ? intended.Name + Suffix : intended.Name;
        return index.HoldsType(namespaceName, name)
            || (namespaceName == intended.NamespaceName && name == declared);
    }

    private static string[] Segments(TypeReference reference)
    {
        return reference.NamespaceName.Length == 0 ? [] : reference.NamespaceName.Split('.');
    }

    private static string Parent(string namespaceName)
    {
        var dot = namespaceName.LastIndexOf('.');
        return dot < 0 ? "" : namespaceName[..dot];
    }

    private static string Join(string namespaceName, string name)
    {
        return namespaceName.Length == 0 ? name : $"{namespaceName}.{name}";
    }

    private readonly record struct Bound(string? Target, bool Found)
    {
        public static Bound Nothing => new(null, false);

        public static Bound Other => new(null, true);

        public static Bound To(string target)
        {
            return new Bound(target, true);
        }
    }
}