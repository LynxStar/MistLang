using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Reflection;
using System.Text;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

/// <summary>
/// Add a member only when its .NET documentation or source shows what it reads, that it writes nothing anyone can
/// observe, and that it runs no code the program supplies: a lookup runs the element type's equality, hashing or
/// comparer, which may write, so none is here. Leave a member out if the case for it needs "should" or "probably",
/// and never add one for resembling another: a missing entry is a refusal someone reports, while a wrong one lets
/// code change a value through a readonly view and nobody notices. An enumerator's members are held to the same
/// test except that they write the enumerator itself, which is stated instead of <c>readonly</c>.
/// </summary>
internal sealed class ClrReadonlyMembers
{
    private static readonly Dictionary<string, ClrReadonlyMembers> Hosts = new ClrReadonlyMembers[]
    {
        new(typeof(Dictionary<,>), "System.Collections", "GetEnumerator()", "get_Count()"),
        new(typeof(HashSet<>), "System.Collections", "GetEnumerator()", "get_Count()"),
        new(typeof(List<>), "System.Collections", "GetEnumerator()", "get_Item(System.Int32)", "get_Count()"),
        new(typeof(Queue<>), "System.Collections", "Peek()", "GetEnumerator()", "get_Count()"),
        new(typeof(Stack<>), "System.Collections", "Peek()", "GetEnumerator()", "get_Count()"),
        new(typeof(StringBuilder), "System.Runtime", "get_Length()", "get_Chars(System.Int32)"),
        new(typeof(ImmutableList<>), "System.Collections.Immutable", "GetEnumerator()", "get_Item(System.Int32)", "get_Count()"),
        new(typeof(ImmutableDictionary<,>), "System.Collections.Immutable", "GetEnumerator()", "get_Count()"),
        new(typeof(ImmutableHashSet<>), "System.Collections.Immutable", "GetEnumerator()", "get_Count()"),
        new(typeof(FrozenDictionary<,>), "System.Collections.Immutable", "GetEnumerator()", "get_Count()"),
        new(typeof(FrozenSet<>), "System.Collections.Immutable", "GetEnumerator()", "get_Count()"),
        new(typeof(KeyValuePair<,>), "System.Runtime", "get_Key()", "get_Value()"),
        new(typeof(Dictionary<,>.Enumerator), "System.Collections", "MoveNext()", "get_Current()", "Dispose()") { WritesItsInstance = true },
        new(typeof(HashSet<>.Enumerator), "System.Collections", "MoveNext()", "get_Current()", "Dispose()") { WritesItsInstance = true },
        new(typeof(List<>.Enumerator), "System.Collections", "MoveNext()", "get_Current()", "Dispose()") { WritesItsInstance = true },
        new(typeof(Queue<>.Enumerator), "System.Collections", "MoveNext()", "get_Current()", "Dispose()") { WritesItsInstance = true },
        new(typeof(Stack<>.Enumerator), "System.Collections", "MoveNext()", "get_Current()", "Dispose()") { WritesItsInstance = true },
    }.ToDictionary(host => host.runtime.FullName!);

    private readonly Type runtime;
    private readonly string reference;
    private readonly HashSet<string> signatures;

    private ClrReadonlyMembers(Type runtime, string reference, params string[] signatures)
    {
        this.runtime = runtime;
        this.reference = reference;
        this.signatures = [.. signatures];
    }

    private bool WritesItsInstance { get; init; }

    internal static IEnumerable<(Type Host, string Reference, string Signature, bool WritesItsInstance)> Entries =>
        Hosts.Values.SelectMany(host => host.signatures.Select(signature => (host.runtime, host.reference, signature, host.WritesItsInstance)));

    public static ClrReadonlyMembers? Of(Type? declaring)
    {
        return declaring?.FullName is { } name && Hosts.TryGetValue(name, out var host) && host.Declares(declaring.Assembly) ? host : null;
    }

    public MemberModifiers? Promised(MethodInfo method, MemberModifiers declared)
    {
        if(!signatures.Contains(SignatureOf(method)) || !CanBeListed(method))
        {
            return null;
        }

        return WritesItsInstance ? declared with { WritesOnlyItsInstance = true } : declared with { IsReadonly = true };
    }

    internal static bool CanBeListed(MethodInfo method)
    {
        return method is { IsPublic: true, IsStatic: false, IsGenericMethod: false }
            && (!method.IsVirtual || method.IsFinal)
            && !(method.ReturnType.IsByRef && !ParameterProjector.IsReadonlyRef(method.ReturnParameter))
            && !IsWritableView(method.ReturnType)
            && method.GetParameters().All(parameter => OnlyReceivesValue(parameter.ParameterType));
    }

    internal static string SignatureOf(MethodInfo method)
    {
        return $"{method.Name}({string.Join(",", method.GetParameters().Select(parameter => ClrSignatureKey.Of(parameter.ParameterType)))})";
    }

    private static bool OnlyReceivesValue(Type type)
    {
        return !type.ContainsGenericParameters && !type.IsByRef && !type.IsArray && !type.IsPointer && !type.IsInterface
            && !IsDelegate(type) && !IsWritableView(type);
    }

    private static bool IsDelegate(Type type)
    {
        for(var current = type; current is not null; current = current.BaseType)
        {
            if(current.FullName == typeof(Delegate).FullName)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsWritableView(Type type)
    {
        return type.IsGenericType && type.GetGenericTypeDefinition().FullName is var name
            && (name == typeof(Span<>).FullName || name == typeof(Memory<>).FullName);
    }

    private bool Declares(Assembly metadata)
    {
        if(metadata.FullName == runtime.Assembly.FullName)
        {
            return true;
        }

        var declared = new AssemblyName
        {
            Name = reference,
            Version = runtime.Assembly.GetName().Version,
            CultureName = runtime.Assembly.GetName().CultureName,
        };
        declared.SetPublicKeyToken(typeof(Enumerable).Assembly.GetName().GetPublicKeyToken());

        return metadata.FullName == declared.FullName;
    }
}