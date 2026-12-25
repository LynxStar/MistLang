using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Reflection;
using System.Text;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

/// <summary>
/// Add a member only when its .NET documentation or source shows what it reads, that it writes nothing anyone can
/// observe, and that it runs no code the program supplies: a lookup runs the element type's equality, hashing or
/// comparer, which may write, so none is here. Leave a member out if the case for it needs "should" or "probably",
/// and never add one for resembling another: a missing entry is a refusal someone reports, while a wrong one lets
/// code change a value through a readonly view and nobody notices. An enumerator's members are held to the same
/// test except that they write the enumerator itself, which is stated instead of <c>readonly</c>. A host's Reads are
/// members that may write to their own object but only read what they are passed; the analysis decides per argument
/// whether reading it runs the program's code.
/// </summary>
internal sealed class ClrReadonlyMembers
{
    private static readonly Dictionary<string, ClrReadonlyMembers> Hosts = new ClrReadonlyMembers[]
    {
        new(typeof(Dictionary<,>), "System.Collections", "GetEnumerator()", "get_Count()")
        {
            Reads = [".ctor(System.Collections.Generic.IDictionary`2<!0,!1>)"],
        },
        new(typeof(HashSet<>), "System.Collections", "GetEnumerator()", "get_Count()")
        {
            Reads =
            [
                ".ctor(System.Collections.Generic.IEnumerable`1<!0>)", "UnionWith(System.Collections.Generic.IEnumerable`1<!0>)", "ExceptWith(System.Collections.Generic.IEnumerable`1<!0>)", "IntersectWith(System.Collections.Generic.IEnumerable`1<!0>)",
                "IsSubsetOf(System.Collections.Generic.IEnumerable`1<!0>)", "IsSupersetOf(System.Collections.Generic.IEnumerable`1<!0>)", "Overlaps(System.Collections.Generic.IEnumerable`1<!0>)", "SetEquals(System.Collections.Generic.IEnumerable`1<!0>)",
            ],
        },
        new(typeof(List<>), "System.Collections", "GetEnumerator()", "get_Item(System.Int32)", "get_Count()")
        {
            Reads =
            [
                ".ctor(System.Collections.Generic.IEnumerable`1<!0>)", "AddRange(System.Collections.Generic.IEnumerable`1<!0>)",
                "InsertRange(System.Int32,System.Collections.Generic.IEnumerable`1<!0>)",
            ],
        },
        new(typeof(Queue<>), "System.Collections", "Peek()", "GetEnumerator()", "get_Count()") { Reads = [".ctor(System.Collections.Generic.IEnumerable`1<!0>)"] },
        new(typeof(Stack<>), "System.Collections", "Peek()", "GetEnumerator()", "get_Count()") { Reads = [".ctor(System.Collections.Generic.IEnumerable`1<!0>)"] },
        new(typeof(StringBuilder), "System.Runtime", "ToString()", "get_Length()", "get_Chars(System.Int32)"),
        new(typeof(Version), "System.Runtime", "ToString()"),
        new(typeof(Convert), "System.Runtime") { Reads = ["ToBase64String(System.Byte[])"] },
        new(typeof(File), "System.Runtime") { Reads = ["WriteAllBytes(System.String,System.Byte[])", "WriteAllLines(System.String,System.Collections.Generic.IEnumerable`1<System.String>)"] },
        new(typeof(Console), "System.Console") { Reads = ["Write(System.Object)", "WriteLine(System.Object)"] },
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

    private HashSet<string> Reads { get; init; } = [];

    internal static IEnumerable<(Type Host, string Reference, string Signature, bool WritesItsInstance)> Entries =>
        Hosts.Values.SelectMany(host => host.signatures.Select(signature => (host.runtime, host.reference, signature, host.WritesItsInstance)));

    internal static IEnumerable<(Type Host, string Reference, string Signature)> ReadEntries =>
        Hosts.Values.SelectMany(host => host.Reads.Select(signature => (host.runtime, host.reference, signature)));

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

    public ArgumentReading ReadingOf(ParameterInfo parameter)
    {
        return parameter.Member is MethodBase method && Reads.Contains(SignatureOf(method)) ? ReadingOf(method, parameter.ParameterType) : ArgumentReading.Unknown;
    }

    internal static ArgumentReading ReadingOf(MethodBase method, Type type)
    {
        return !method.IsPublic || IsOverridable(method) || method.GetParameters().Any(parameter => parameter.ParameterType.IsByRef || IsDelegate(parameter.ParameterType)) ? ArgumentReading.Unknown
            : type.FullName == typeof(object).FullName ? ArgumentReading.Text
            : type.IsSZArray || IsSequence(type) ? ArgumentReading.Elements
            : ArgumentReading.Unknown;
    }

    internal static bool CanBeListed(MethodInfo method)
    {
        return method is { IsPublic: true, IsStatic: false, IsGenericMethod: false }
            && !IsOverridable(method)
            && !(method.ReturnType.IsByRef && !ParameterProjector.IsReadonlyRef(method.ReturnParameter))
            && !IsWritableView(method.ReturnType)
            && method.GetParameters().All(parameter => OnlyReceivesValue(parameter.ParameterType));
    }

    internal static string SignatureOf(MethodBase method)
    {
        return $"{method.Name}({string.Join(",", method.GetParameters().Select(parameter => ClrSignatureKey.Of(parameter.ParameterType)))})";
    }

    private static bool IsOverridable(MethodBase method)
    {
        return method is { IsVirtual: true, IsFinal: false, DeclaringType.IsSealed: false };
    }

    private static bool IsSequence(Type type)
    {
        return type.IsGenericType && type.GetGenericTypeDefinition().FullName is var name
            && (name == typeof(IEnumerable<>).FullName || name == typeof(IDictionary<,>).FullName);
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