using System.Collections.Immutable;
using System.Security;
using System.Text;
using Mist.Driver.Contracts;

namespace Mist.Backends.CSharpTranspiler;

internal static class ProjectFileEmitter
{
    public static string Emit(CompilerOptions options, bool carriesEntryPoint, string? mainTypeName = null)
    {
        var outputType = options.OutputType == ProjectOutputType.Executable ? "Exe" : "Library";

        var sections = string.Concat(
            EmitEntryPointSuppression(options.OutputType, carriesEntryPoint),
            mainTypeName is null ? "" : $"\n  <PropertyGroup>\n    <StartupObject>{SecurityElement.Escape(mainTypeName)}</StartupObject>\n  </PropertyGroup>",
            EmitPropertyGroup(options.CsprojProperties),
            EmitItemGroup(options.Packages, p => $"""<PackageReference Include="{p.Name}" Version="{p.Version}" />"""),
            EmitItemGroup(options.FrameworkReferences, f => $"""<FrameworkReference Include="{f.Name}" />"""));

        return $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>{outputType}</OutputType>
                <TargetFramework>{options.TargetFramework}</TargetFramework>
                <ImplicitUsings>disable</ImplicitUsings>
                <Nullable>enable</Nullable>
                <Deterministic>true</Deterministic>
                <EnableNETAnalyzers>false</EnableNETAnalyzers>
              </PropertyGroup>{sections}
            </Project>
            """;
    }

    /// <summary>
    /// Every assembly lands in one CLR assembly, so a library that composes an executable carries its
    /// <c>Main</c>, which collides with the one the test SDK synthesizes (CS0017). A plain test project
    /// carries none and needs the synthesized one: the SDK makes it an executable either way, and
    /// suppression would leave that without an entry point (CS5001). Splitting emission per assembly
    /// removes the need for this; see Carbonek task <c>MIST-172</c>.
    /// </summary>
    private static string EmitEntryPointSuppression(ProjectOutputType outputType, bool carriesEntryPoint)
    {
        if(outputType != ProjectOutputType.Library || !carriesEntryPoint)
        {
            return "";
        }

        return "\n  <PropertyGroup>\n    <GenerateProgramFile>false</GenerateProgramFile>\n  </PropertyGroup>";
    }

    private static string EmitPropertyGroup(ImmutableArray<CsprojProperty> properties)
    {
        if(properties.IsDefaultOrEmpty)
        {
            return "";
        }

        var builder = new StringBuilder("\n  <PropertyGroup>");
        foreach(var property in properties)
        {
            var value = SecurityElement.Escape(property.Value) ?? property.Value;
            _ = builder.Append($"\n    <{property.Key}>{value}</{property.Key}>");
        }

        _ = builder.Append("\n  </PropertyGroup>");
        return builder.ToString();
    }

    private static string EmitItemGroup<T>(ImmutableArray<T> items, Func<T, string> element)
    {
        if(items.IsDefaultOrEmpty)
        {
            return "";
        }

        var builder = new StringBuilder("\n  <ItemGroup>");
        foreach(var item in items)
        {
            _ = builder.Append($"\n    {element(item)}");
        }

        _ = builder.Append("\n  </ItemGroup>");
        return builder.ToString();
    }
}