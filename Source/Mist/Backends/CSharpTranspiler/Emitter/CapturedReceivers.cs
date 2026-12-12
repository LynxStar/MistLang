using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed class CapturedReceivers : IDisposable
{
    [ThreadStatic]
    private static CapturedReceivers? current;

    [field: ThreadStatic]
    public static bool Used { get; private set; }

    private readonly Dictionary<LocalVariable, string> boxes = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> arrayAliases = new(ReferenceEqualityComparer.Instance);

    public static IDisposable? Enter(Block body)
    {
        if(current is not null)
        {
            return null;
        }

        var scope = new CapturedReceivers();
        var declarations = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
        var captures = new List<LocalVariable>();
        foreach(var node in BodyWalker.DescendantsAndSelf(body))
        {
            declarations.UnionWith(Bindings(node));

            if(node is FunctionReferenceExpression { Receiver: { } receiver } reference
                && BaseMembers.Of(reference) is { } reach
                && BodyEmitter.Unlocated(receiver) is LocalReferenceExpression local)
            {
                if(StorageOwner(local.Local) is { } owner && Captures(owner, reach))
                {
                    captures.Add(owner);
                }
                else if(BaseMembers.UsesConstraint(receiver.Type, reach) && ArrayAliasRoot(local.Local) is { } alias)
                {
                    _ = scope.arrayAliases.Add(alias);
                }
            }

            if(node is InvocationExpression { Parameters: { } parameters } call)
            {
                foreach(var (argument, parameter) in call.Arguments.Zip(parameters))
                {
                    if(NeedsSharedStorage(parameter) && BodyEmitter.Unlocated(argument) is LocalReferenceExpression location)
                    {
                        if(StorageOwner(location.Local) is { } storage && CanPromote(storage))
                        {
                            captures.Add(storage);
                        }
                        else if(CanRebindByRef(location.Local) && ArrayAliasRoot(location.Local) is { } alias)
                        {
                            _ = scope.arrayAliases.Add(alias);
                        }
                    }
                }
            }
        }

        foreach(var local in captures.Distinct())
        {
            if(local.Parameter is not null || declarations.Contains(local))
            {
                scope.boxes.Add(local, BodyEmitter.TemporaryName());
            }
        }

        scope.arrayAliases.IntersectWith(declarations);
        current = scope;
        return scope;
    }

    internal static IReadOnlyList<LocalVariable> Bindings(object node)
    {
        return node switch
        {
            LocalDeclarationStatement declaration => [declaration.Local],
            ForEachStatement iteration => [iteration.Variable],
            LambdaExpression lambda => lambda.Parameters,
            _ => [],
        };
    }

    internal static bool Captures(LocalVariable local, Reach reach)
    {
        return (BorrowsStorage(local) || (!local.IsRef && (local.Parameter is null || !LendingConvention.PassesLocation(local.Parameter))))
            && ValueCapableParameter(local.Type) && BaseMembers.UsesConstraint(local.Type, reach);
    }

    private static bool BorrowsStorage(LocalVariable local)
    {
        return local.Parameter is not null && CanRebindByRef(local);
    }

    internal static IndexExpression? ArrayLocation(Expression receiver, bool throughArgument = false)
    {
        return BodyEmitter.Unlocated(receiver) is IndexExpression { Indexer: null, FromEnd: null, Slice: null } index
            && (ValueCapableParameter(index.Type) || (throughArgument && HasValueStorage(index.Type)))
            && Indexability.ArrayElement(TypeNameEmitter.Closed(index.Receiver.Type)) is not null
                ? index
                : null;
    }

    public static bool NeedsSharedStorage(Parameter parameter)
    {
        return parameter.Modifier is { IsRef: true, IsReadonly: false, Direction: not ByRefDirection.Out }
            && ValueCapableParameter(parameter.Type)
            && SlotReads.Holdings(parameter.Type).Any(closing => closing.Definition is AbstractType && SlotBases.Asked(closing) is not null);
    }

    private static bool CanPromote(LocalVariable local)
    {
        return !local.IsRef && (local.Parameter is null || !LendingConvention.PassesLocation(local.Parameter))
            && (ValueCapableParameter(local.Type) || HasValueStorage(local.Type));
    }

    private static bool HasValueStorage(IMistType type)
    {
        return TypeNameEmitter.IsValueKind(type)
            && TypeNameEmitter.Closed(type) is not (StructType { IsRef: true } or ConstructedType { Definition: StructType { IsRef: true } })
            && SlotBases.Answered(type) is null;
    }

    private static bool ValueCapableParameter(IMistType type)
    {
        return TypeNameEmitter.Closed(type) is TypeParameter parameter && !TypeNameEmitter.IsReferenceKind(parameter);
    }

    internal static LocalVariable? StorageOwner(LocalVariable local)
    {
        var root = AliasRoot(local);
        return root.IsRef && root.Parameter is null ? null : root;
    }

    internal static LocalVariable? ArrayAliasRoot(LocalVariable local)
    {
        var root = AliasRoot(local);
        return root is { IsRef: true, Parameter: null, Referent: { } referent }
            && ArrayLocation(referent) is not null ? root : null;
    }

    private static LocalVariable AliasRoot(LocalVariable local)
    {
        while(local is { IsRef: true, Parameter: null, Referent: { } referent }
            && BodyEmitter.Unlocated(referent) is LocalReferenceExpression origin)
        {
            local = origin.Local;
        }

        return local;
    }

    internal static bool CanRebindByRef(LocalVariable local)
    {
        return ValueCapableParameter(local.Type)
            && (local.Parameter is { } parameter
                ? parameter.Modifier is { IsRef: true, IsReadonly: false, Direction: not ByRefDirection.Out }
                : local is { IsRef: true, IsReadonly: false });
    }

    public static string? Box(LocalVariable local)
    {
        return current?.boxes.GetValueOrDefault(local);
    }

    public static bool TracksArrayAlias(LocalVariable local)
    {
        return current?.arrayAliases.Contains(local) == true;
    }

    public static bool HasTrackedArrayLocation(LocalVariable local)
    {
        return ArrayAliasRoot(local) is { } root && TracksArrayAlias(root);
    }

    public static (string Name, bool Borrowed)? TargetBox(LocalVariable local)
    {
        return current is not null && StorageOwner(local) is { } owner && Box(owner) is { } box
            ? (box, BorrowsStorage(owner))
            : null;
    }

    public static string BoxType(LocalVariable local)
    {
        return BoxType(local.Type);
    }

    public static string BoxType(IMistType type)
    {
        Used = true;
        return $"global::MistǀReceiver<{TypeNameEmitter.Emit(type)}>";
    }

    public static string? Read(LocalVariable local)
    {
        return Box(local) is not { } box ? null : BorrowsStorage(local) ? BorrowedLocation(box) : $"{box}.Value";
    }

    private static string BorrowedLocation(string box)
    {
        return $"{box}ǀlocation";
    }

    public static string? ParameterRead(Parameter parameter)
    {
        var local = current?.boxes.Keys.FirstOrDefault(local => ReferenceEquals(local.Parameter, parameter));
        return local is null ? null : Read(local);
    }

    public static void EmitBinding(LocalVariable local, string value, CSharpWriter writer)
    {
        if(Box(local) is { } box)
        {
            writer.WriteLine($"var {box} = new {BoxType(local)}({value});");
        }
    }

    public static List<(string? Flag, string Release)> EmitParameters(Method method, Func<Parameter, string>? spell, CSharpWriter writer)
    {
        var writeBacks = new List<(string?, string)>();
        if(current is null)
        {
            return writeBacks;
        }

        foreach(var (local, box) in current.boxes)
        {
            if(local.Parameter is { } parameter && method.ParametersList.Contains(parameter))
            {
                var name = spell?.Invoke(parameter) ?? IdentifierSpelling.Of(parameter.Name);
                if(BorrowsStorage(local))
                {
                    var writeBack = BodyEmitter.TemporaryName();
                    writer.WriteLine($"var {box} = {BoxType(local)}.Borrow(ref {name}, out var {writeBack});");
                    writer.WriteLine($"ref var {BorrowedLocation(box)} = ref ({writeBack} ? ref {box}.Value : ref {name});");
                    writeBacks.Add((writeBack, $"{name} = {box}.Value;"));
                }
                else
                {
                    EmitBinding(local, name, writer);
                }
            }
        }

        return writeBacks;
    }

    public void Dispose()
    {
        current = null;
    }

    public static void Reset()
    {
        Used = false;
    }

    public static void EmitRuntime(CSharpWriter writer)
    {
        writer.WriteLine("[System.Runtime.CompilerServices.CompilerGenerated]");
        writer.WriteLine("internal sealed class MistǀReceiver<T>");
        using(writer.Block())
        {
            writer.WriteLine("private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MistǀReceiver<T>, Target> targets = new();");
            writer.WriteLine("private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MistǀReceiver<T>, object> locations = new();");
            writer.WriteLine("private static readonly object present = new();");
            writer.WriteLine("private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<T[], System.Collections.Generic.Dictionary<int, MistǀReceiver<T>>> elements = new();");
            writer.WriteLine("private T local;");
            writer.WriteLine("private readonly T[]? array;");
            writer.WriteLine("private readonly int index;");
            writer.WriteLine("public MistǀReceiver(T value) { local = value; if (typeof(T).IsValueType) locations.Add(this, present); }");
            writer.WriteLine("private MistǀReceiver(T[] array, int index) { local = default!; this.array = array; this.index = index; locations.Add(this, present); }");
            writer.WriteLine("public ref T Value => ref (array is { } items ? ref items[index] : ref local);");
            writer.WriteLine("private static MistǀReceiver<T> Element(T[] items, int index)");
            using(writer.Block())
            {
                writer.WriteLine("var map = elements.GetOrCreateValue(items);");
                writer.WriteLine("lock (map)");
                using(writer.Block())
                {
                    writer.WriteLine("if (!map.TryGetValue(index, out var receiver)) map.Add(index, receiver = new MistǀReceiver<T>(items, index));");
                    writer.WriteLine("return receiver;");
                }
            }

            writer.WriteLine("public static ref T TrackElement(T[] items, int index)");
            using(writer.Block())
            {
                writer.WriteLine("ref var location = ref items[index];");
                writer.WriteLine("if (typeof(T).IsValueType) _ = Element(items, index);");
                writer.WriteLine("return ref location;");
            }

            writer.WriteLine("public static ref T TrackElement(T[] items, System.Index index) { return ref TrackElement(items, index.GetOffset(items.Length)); }");
            writer.WriteLine("public static ref readonly T TrackReadonlyElement(T[] items, int index)");
            using(writer.Block())
            {
                writer.WriteLine("if (typeof(T).IsValueType) return ref TrackElement(items, index);");
                writer.WriteLine("return ref items[index];");
            }

            writer.WriteLine("public static ref readonly T TrackReadonlyElement(T[] items, System.Index index) { return ref TrackReadonlyElement(items, index.GetOffset(items.Length)); }");
            writer.WriteLine("public static TDelegate BindLocation<TDelegate>(in T location, System.Func<Target, TDelegate> structure, System.Func<T, TDelegate> reference)");
            using(writer.Block())
            {
                writer.WriteLine("return typeof(T).IsValueType && Find(in location) is { } receiver ? receiver.Bind(structure, reference) : reference(location);");
            }

            writer.WriteLine("public static TDelegate BindElement<TDelegate>(T[] items, int index, System.Func<Target, TDelegate> structure, System.Func<T, TDelegate> reference)");
            using(writer.Block())
            {
                writer.WriteLine("var value = items[index];");
                writer.WriteLine("if (!typeof(T).IsValueType) return reference(value);");
                writer.WriteLine("return Element(items, index).Bind(structure, reference);");
            }

            writer.WriteLine("public static TDelegate BindElement<TDelegate>(T[] items, System.Index index, System.Func<Target, TDelegate> structure, System.Func<T, TDelegate> reference)");
            using(writer.Block())
            {
                writer.WriteLine("return BindElement(items, index.GetOffset(items.Length), structure, reference);");
            }

            writer.WriteLine("public TDelegate Bind<TDelegate>(System.Func<Target, TDelegate> structure, System.Func<T, TDelegate> reference)");
            using(writer.Block())
            {
                writer.WriteLine("if (!typeof(T).IsValueType) return reference(Value);");
                writer.WriteLine("return structure(targets.GetValue(this, receiver => new Target(receiver)));");
            }

            writer.WriteLine("public TDelegate BindBorrowed<TDelegate>(T value, System.Func<Target, TDelegate> structure, System.Func<T, TDelegate> reference)");
            using(writer.Block())
            {
                writer.WriteLine("return typeof(T).IsValueType ? Bind(structure, reference) : reference(value);");
            }

            writer.WriteLine("public T Rebind(T replacement)");
            using(writer.Block())
            {
                writer.WriteLine("if (targets.TryGetValue(this, out var target))");
                using(writer.Block())
                {
                    writer.WriteLine("target.Detach(Value);");
                    writer.WriteLine("targets.Remove(this);");
                }

                writer.WriteLine("return Value = replacement;");
            }

            writer.WriteLine("public static MistǀReceiver<T> Borrow(ref T location, out bool writeBack)");
            using(writer.Block())
            {
                writer.WriteLine("var valueType = typeof(T).IsValueType;");
                writer.WriteLine("var receiver = valueType ? Find(in location) : null;");
                writer.WriteLine("writeBack = valueType && receiver is null;");
                writer.WriteLine("return receiver ?? new MistǀReceiver<T>(location);");
            }

            writer.WriteLine("public static T RebindElement(T[] items, int index, T replacement)");
            using(writer.Block())
            {
                writer.WriteLine("if (typeof(T).IsValueType) return Rebind(ref items[index], replacement);");
                writer.WriteLine("return items[index] = replacement;");
            }

            writer.WriteLine("public static T RebindElement(T[] items, System.Index index, T replacement) { return RebindElement(items, index.GetOffset(items.Length), replacement); }");

            // A ref parameter can still alias Value after a replacement, so detach the delegate's target at the write.
            writer.WriteLine("public static T Rebind(ref T location, T replacement)");
            using(writer.Block())
            {
                writer.WriteLine("return Find(in location) is { } receiver ? receiver.Rebind(replacement) : location = replacement;");
            }

            writer.WriteLine("private static MistǀReceiver<T>? Find(in T location)");
            using(writer.Block())
            {
                writer.WriteLine("foreach (var entry in locations)");
                using(writer.Block())
                {
                    writer.WriteLine("if (System.Runtime.CompilerServices.Unsafe.AreSame(ref entry.Key.Value, ref System.Runtime.CompilerServices.Unsafe.AsRef(in location))) return entry.Key;");
                }

                writer.WriteLine("return null;");
            }

            writer.WriteLine("public sealed class Target(MistǀReceiver<T> receiver)");
            using(writer.Block())
            {
                writer.WriteLine("private MistǀReceiver<T>? current = receiver;");
                writer.WriteLine("private T detached = default!;");
                writer.WriteLine("public ref T Value => ref (current is { } active ? ref active.Value : ref detached);");
                writer.WriteLine("public void Detach(T value) { detached = value; current = null; }");
            }
        }
    }
}