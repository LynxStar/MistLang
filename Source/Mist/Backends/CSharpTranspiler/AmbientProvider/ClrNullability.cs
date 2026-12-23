using System.Reflection;
using System.Runtime.CompilerServices;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

/// <summary>
/// Whether a CLR member's result can be null, read from the nullable metadata the C# compiler writes.
/// Most of the BCL says it never returns null, and closing those results over <c>| void</c> would make
/// a caller narrow something that cannot be absent.
/// <para>
/// THE ANNOTATION IS TRUSTED, AS A CHOICE RATHER THAN A PROOF. Nothing checks it at runtime, so a member
/// that declares non-null and returns null puts a null in a Mist value whose type excludes it. The
/// alternative makes narrowing a precondition for using any reference the CLR returns.
/// </para>
/// <para>
/// SILENCE IS NOT A PROMISE. An assembly compiled without annotations is oblivious, and a member with no
/// attribute of its own inherits the enclosing context, which may itself say nullable.
/// </para>
/// </summary>
internal static class ClrNullability
{
    private const string NullableAttribute = "System.Runtime.CompilerServices.NullableAttribute";
    private const string NullableContextAttribute = "System.Runtime.CompilerServices.NullableContextAttribute";

    private const byte Oblivious = 0;
    private const byte Nullable = 2;

    private static readonly ConditionalWeakTable<Type, StrongBox<byte?>> TypeContexts = [];

    private static readonly ConditionalWeakTable<Module, StrongBox<byte?>> ModuleContexts = [];

    public static bool ResultIsNonNull(ICustomAttributeProvider result, MemberInfo member)
    {
        if(FirstFlag(CustomAttributes(result), NullableAttribute) is { } stated)
        {
            return stated is not (Nullable or Oblivious);
        }

        return Context(member) is { } context && context is not (Nullable or Oblivious);
    }

    public static bool OutMayBeNull(ParameterInfo parameter)
    {
        const string maybeNull = "System.Diagnostics.CodeAnalysis.MaybeNullAttribute";
        const string maybeNullWhen = "System.Diagnostics.CodeAnalysis.MaybeNullWhenAttribute";

        return !ResultIsNonNull(parameter, parameter.Member)
            || CustomAttributes(parameter).Any(attribute => attribute.AttributeType.FullName is maybeNull or maybeNullWhen);
    }

    /// <summary>
    /// A value type's flag, its own or its context's, was written for the references around it or for the
    /// T it closes.
    /// </summary>
    public static bool ParameterIsNullable(ParameterInfo parameter)
    {
        var type = parameter.ParameterType.IsByRef ? parameter.ParameterType.GetElementType()! : parameter.ParameterType;

        if(type.IsValueType)
        {
            return false;
        }

        if(FirstFlag(CustomAttributes(parameter), NullableAttribute) is { } stated)
        {
            return stated == Nullable;
        }

        return Context(parameter.Member) == Nullable;
    }

    // The member's own context, then its type's, then the assembly's -- the same order the C#
    // compiler wrote them in, each standing for everything inside it that said nothing.
    private static byte? Context(MemberInfo member)
    {
        return FirstFlag(CustomAttributes(member), NullableContextAttribute)
            ?? (member.DeclaringType is { } declaring ? TypeContexts.GetValue(declaring, ReadContext).Value : null);
    }

    private static StrongBox<byte?> ReadContext(Type declaring)
    {
        return new StrongBox<byte?>(FirstFlag(CustomAttributes(declaring), NullableContextAttribute)
            ?? ModuleContexts.GetValue(declaring.Module, ReadContext).Value);
    }

    private static StrongBox<byte?> ReadContext(Module module)
    {
        return new StrongBox<byte?>(FirstFlag(SafeAttributes(module.GetCustomAttributesData), NullableContextAttribute));
    }

    internal static IEnumerable<CustomAttributeData> CustomAttributes(object target)
    {
        return SafeAttributes(() => target switch
        {
            MemberInfo member => member.GetCustomAttributesData(),
            ParameterInfo parameter => parameter.GetCustomAttributesData(),
            _ => [],
        });
    }

    /// <summary>
    /// An attribute the loader cannot resolve counts as absent. The list is read eagerly but each entry's
    /// TYPE is resolved only when touched, and a package can reference a type its own assemblies do not
    /// define, which says nothing about nullability and must not take the projection down with it.
    /// </summary>
    private static IEnumerable<CustomAttributeData> SafeAttributes(Func<IList<CustomAttributeData>> read)
    {
        IList<CustomAttributeData> attributes;

        try
        {
            attributes = read();
        }
        catch
        {
            return [];
        }

        return attributes.Where(Resolvable);
    }

    private static bool Resolvable(CustomAttributeData attribute)
    {
        try
        {
            _ = attribute.AttributeType;
            _ = attribute.ConstructorArguments;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// The flag for the OUTERMOST type. A generic result carries one byte per type it mentions, in
    /// the order they are written, and only the first is about the result itself -- the rest belong
    /// to its arguments, whose own nullability this rule does not reach.
    /// </summary>
    private static byte? FirstFlag(IEnumerable<CustomAttributeData> attributes, string attributeName)
    {
        foreach(var attribute in attributes)
        {
            if(attribute.AttributeType.FullName != attributeName
                || attribute.ConstructorArguments.Count != 1)
            {
                continue;
            }

            var argument = attribute.ConstructorArguments[0];

            if(argument.Value is byte flag)
            {
                return flag;
            }

            if(argument.Value is IReadOnlyCollection<CustomAttributeTypedArgument> { Count: > 0 } flags)
            {
                return flags.First().Value as byte?;
            }
        }

        return null;
    }
}