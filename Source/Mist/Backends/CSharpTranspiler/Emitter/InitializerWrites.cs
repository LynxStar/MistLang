using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class InitializerWrites
{
    [field: ThreadStatic]
    public static bool Used { get; private set; }

    public static void Reset()
    {
        Used = false;
    }

    public static string Entry(NewExpression creation, ObjectInitializerAssignment entry, string target, string value)
    {
        if(ReadonlySetters.InitializedBy(creation, entry) is not { } property
            || entry.Member is not PropertyResult { DeclaringType: MemberType declaring })
        {
            return UnsafeReach.InitializerEntry(creation, entry, target, value);
        }

        var created = BodyEmitter.Unaliased(TypeNameEmitter.Closed(creation.Type));
        var definition = created is ConstructedType construction ? construction.Definition : created;
        var runtime = TypeNames.Of("MistInitializerWrites");
        Used = true;

        if(definition is StructType)
        {
            return $"{runtime}.Set(ref {target}, \"{property.Name}\", {value});";
        }

        var receiver = ReferenceEquals(definition, declaring) ? target
            : $"({TypeNameEmitter.Emit(UnsafeReach.ClosedOwner(declaring, created))}){target}";
        return $"{runtime}.Set({receiver}, \"{property.Name}\", {value});";
    }

    public static void Emit(CSharpWriter writer)
    {
        // A split initializer must call the original setter on the constructed instance, even though C# only spells an init call inside native initializer syntax.
        writer.Append("""
            [global::System.Runtime.CompilerServices.CompilerGenerated]
            internal static class MistInitializerWrites
            {
                public static void Set<[global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(AllProperties)] TTarget, TValue>(TTarget target, string name, TValue value)
                    where TTarget : class
                    where TValue : allows ref struct
                {
                    Setters<TTarget, TValue>.Reference.GetOrAdd(name,
                        static key => Setter<TTarget, TValue>(key).CreateDelegate<ReferenceSetter<TTarget, TValue>>())(target, value);
                }

                public static void Set<[global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(AllProperties)] TTarget, TValue>(scoped ref TTarget target, string name, TValue value)
                    where TTarget : allows ref struct
                    where TValue : allows ref struct
                {
                    Setters<TTarget, TValue>.Value.GetOrAdd(name,
                        static key => Setter<TTarget, TValue>(key).CreateDelegate<ValueSetter<TTarget, TValue>>())(ref target, value);
                }

                private static global::System.Reflection.MethodInfo Setter<[global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(AllProperties)] TTarget, TValue>(string name)
                    where TTarget : allows ref struct
                    where TValue : allows ref struct
                {
                    const global::System.Reflection.BindingFlags flags =
                        global::System.Reflection.BindingFlags.Instance | global::System.Reflection.BindingFlags.DeclaredOnly
                        | global::System.Reflection.BindingFlags.Public | global::System.Reflection.BindingFlags.NonPublic;
                    return typeof(TTarget).GetProperty(name, flags, null, typeof(TValue), global::System.Type.EmptyTypes, null)!.SetMethod!;
                }

                private delegate void ReferenceSetter<TTarget, TValue>(TTarget target, TValue value)
                    where TTarget : allows ref struct
                    where TValue : allows ref struct;
                private delegate void ValueSetter<TTarget, TValue>(scoped ref TTarget target, TValue value)
                    where TTarget : allows ref struct
                    where TValue : allows ref struct;

                private static class Setters<TTarget, TValue>
                    where TTarget : allows ref struct
                    where TValue : allows ref struct
                {
                    internal static readonly global::System.Collections.Concurrent.ConcurrentDictionary<string, ReferenceSetter<TTarget, TValue>> Reference = new();
                    internal static readonly global::System.Collections.Concurrent.ConcurrentDictionary<string, ValueSetter<TTarget, TValue>> Value = new();
                }

                private const global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes AllProperties =
                    global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicProperties
                    | global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.NonPublicProperties;
            }
            """);
    }
}