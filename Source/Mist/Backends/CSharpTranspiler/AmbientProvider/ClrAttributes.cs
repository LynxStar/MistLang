using System.Reflection;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

internal static class ClrAttributes
{
    /// <summary>
    /// Each entry is read alone, because one whose assembly was not supplied throws when its type is read. It counts
    /// as absent, as <see cref="AttributeProjector"/> omits it, and hides neither its siblings nor their member.
    /// </summary>
    public static bool Contain(IEnumerable<CustomAttributeData> attributes, params ReadOnlySpan<string> fullNames)
    {
        foreach(var attribute in attributes)
        {
            if(FullName(attribute) is { } name && fullNames.Contains(name))
            {
                return true;
            }
        }

        return false;
    }

    public static bool AnyUnreadable(IEnumerable<CustomAttributeData> attributes)
    {
        return attributes.Any(attribute => FullName(attribute) is null);
    }

    private static string? FullName(CustomAttributeData attribute)
    {
        try
        {
            return attribute.AttributeType.FullName;
        }
        catch(Exception exception) when(GenericConstraintProjector.IsMetadataFailure(exception))
        {
            return null;
        }
    }
}