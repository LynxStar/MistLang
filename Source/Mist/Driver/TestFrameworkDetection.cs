using System.Collections.Immutable;
using Mist.Driver.Contracts;
using Mist.Generated;
using Storm.Runtime;

namespace Mist.Driver;

internal static class TestFrameworkDetection
{
    public static bool HasTestAttributes(SyntaxNode? syntax)
    {
        if(syntax is MethodDeclarationNode method)
        {
            return method.Attributes.Any(list => IsTestAttribute(list.Attribute) || list.Attributes.Any(IsTestAttribute));
        }

        return syntax is not null && syntax.Children().Any(HasTestAttributes);
    }

    private static bool IsTestAttribute(AttributeNode attribute)
    {
        var identifier = attribute.Name;
        var name = identifier.IDENTIFIERs.IsEmpty ? identifier.IDENTIFIER.Lexeme : identifier.IDENTIFIERs[^1].Lexeme;
        return name.EndsWith("Fact", StringComparison.Ordinal)
            || name.EndsWith("Theory", StringComparison.Ordinal)
            || name.EndsWith("Test", StringComparison.Ordinal)
            || name.EndsWith("TestMethod", StringComparison.Ordinal);
    }

    public static bool HasFrameworkPackage(ImmutableArray<NuGetPackageReference> packages)
    {
        return !packages.IsDefaultOrEmpty && packages.Any(package => package.Name.Contains("Test", StringComparison.OrdinalIgnoreCase)
            || package.Name.Contains("xunit", StringComparison.OrdinalIgnoreCase));
    }

    public static bool ShouldWarn(ImmutableArray<CompilationUnit> units, ImmutableArray<NuGetPackageReference> packages)
    {
        return !HasFrameworkPackage(packages)
            && units.Any(unit => !unit.IsStdlib && unit.OriginProjectPath is null && HasTestAttributes(unit.Ast));
    }
}