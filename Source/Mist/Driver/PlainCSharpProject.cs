using System.Xml;
using System.Xml.Linq;

namespace Mist.Driver;

/// <summary>
/// Accepts only a project whose every input is its own directory and <see cref="BuildSurroundings"/>. An unlisted
/// property, an item, an import, a target or an expression can each name a file nothing here would watch.
/// </summary>
internal static class PlainCSharpProject
{
    private static readonly HashSet<string> Properties = new(StringComparer.OrdinalIgnoreCase)
    {
        "TargetFramework", "TargetFrameworks", "OutputType", "AssemblyName", "RootNamespace", "Nullable",
        "ImplicitUsings", "LangVersion", "AllowUnsafeBlocks", "IsPackable", "EnableNETAnalyzers",
        "TreatWarningsAsErrors", "InvariantGlobalization",
    };

    public static bool Accepts(string projectText)
    {
        XElement? root;
        try
        {
            root = XDocument.Parse(projectText).Root;
        }
        catch(XmlException)
        {
            return false;
        }

        return root is not null
            && root.Name == "Project"
            && root.Attributes().Select(attribute => (attribute.Name.ToString(), attribute.Value))
                .SequenceEqual([("Sdk", "Microsoft.NET.Sdk")])
            && root.Elements().All(group => group.Name == "PropertyGroup"
                && !group.HasAttributes
                && group.Elements().All(IsPlainProperty));
    }

    private static bool IsPlainProperty(XElement property)
    {
        return property.Name.Namespace == XNamespace.None
            && Properties.Contains(property.Name.LocalName)
            && !property.HasAttributes
            && !property.HasElements
            && property.Value.AsSpan().IndexOfAny('$', '@', '%') < 0;
    }
}