using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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
    private readonly HashSet<LocalVariable> trackedAliases = new(ReferenceEqualityComparer.Instance);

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
                && ValueCapableParameter(receiver.Type)
                && BaseMembers.UsesConstraint(receiver.Type, reach))
            {
                if(BodyEmitter.Unlocated(receiver) is LocalReferenceExpression local
                    && StorageOwner(local.Local) is { } owner && Captures(owner, reach))
                {
                    captures.Add(owner);
                }
                else
                {
                    scope.CaptureLocation(receiver, captures);
                }
            }

            if(node is InvocationExpression { Parameters: { } parameters } call)
            {
                var returnsRef = call.Method?.Modifiers.IsRef == true;
                foreach(var (argument, parameter) in call.Arguments.Zip(parameters))
                {
                    if(NeedsSharedStorage(parameter, argument.Type, returnsRef))
                    {
                        scope.CaptureLocation(argument, captures, returnsRef);
                    }
                }
            }

            if(node is ReturnStatement returns)
            {
                scope.trackedAliases.UnionWith(ReturnedAliases(returns));
            }
        }

        foreach(var local in captures.Distinct())
        {
            if(local.Parameter is not null || declarations.Contains(local))
            {
                scope.boxes.Add(local, BodyEmitter.TemporaryName());
            }
        }

        scope.trackedAliases.IntersectWith(declarations);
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
            && Indexability.ArrayElement(BodyEmitter.Unaliased(TypeNameEmitter.Closed(index.Receiver.Type))) is not null
                ? index
                : null;
    }

    internal static IndexExpression? ArrayRebindLocation(Expression target)
    {
        return ArrayLocation(target, throughArgument: true) is { } element
            && CanTrackStorage(element.Type) ? element : null;
    }

    internal static IMistType? ArrayViewStorage(IMistType argument, IMistType result)
    {
        var definition = SlotLift.Definition(BodyEmitter.Unaliased(TypeNameEmitter.Closed(result)));
        if(definition.FullyQualifiedName != WellKnownTypes.Span.FullyQualifiedName
            && definition.FullyQualifiedName != WellKnownTypes.ReadOnlySpan.FullyQualifiedName)
        {
            return null;
        }

        return Indexability.ArrayElement(BodyEmitter.Unaliased(TypeNameEmitter.Closed(argument))) is { } element
            && CanTrackStorage(element) ? element : null;
    }

    internal static bool CanTrackStorage(IMistType type)
    {
        return CarriesReceiverStorage(type, throughReturn: true) || CanSupplyConcreteStorage(type);
    }

    private static bool CanSupplyConcreteStorage(IMistType type)
    {
        var closed = BodyEmitter.Unaliased(TypeNameEmitter.Closed(type));
        return SlotLift.Definition(closed) is StructType { IsIntrinsic: false } && HasValueStorage(closed);
    }

    public static bool NeedsSharedStorage(Parameter parameter, IMistType? argumentType = null, bool returnsRef = false)
    {
        return parameter.Modifier is { IsRef: true, Direction: not ByRefDirection.Out }
            && (CarriesReceiverStorage(parameter.Type)
                || (returnsRef && argumentType is not null && CarriesReceiverStorage(argumentType, throughReturn: true)));
    }

    private static bool TracksReceiverType(IMistType type)
    {
        return ValueCapableParameter(type)
            && SlotReads.Holdings(type).Any(closing => closing.Definition is AbstractType && SlotBases.Asked(closing) is not null);
    }

    internal static bool CarriesReceiverStorage(IMistType type, bool throughReturn = false)
    {
        return (throughReturn ? ValueCapableParameter(type) : TracksReceiverType(type))
            || (TypeNameEmitter.Closed(type) is ConstructedType { Definition: StructType { IsRef: false } } holder
                && holder.TypeArguments.Any(argument => CarriesReceiverStorage(argument, throughReturn)));
    }

    internal static IEnumerable<LocalVariable> ReturnedAliases(ReturnStatement statement)
    {
        if(statement is not { IsRef: true, Value: { } location } || !CarriesReceiverStorage(location.Type, throughReturn: true))
        {
            yield break;
        }

        while(StructFieldRoot(location) is LocalReferenceExpression read
            && AliasRoot(read.Local) is { IsRef: true, Parameter: null, Referent: { } referent } local)
        {
            yield return local;
            location = referent;
        }
    }

    private void CaptureLocation(Expression location, List<LocalVariable> captures, bool throughReturn = false)
    {
        while(StructFieldRoot(location) is LocalReferenceExpression read)
        {
            var local = AliasRoot(read.Local);
            if(CanPromote(local))
            {
                captures.Add(local);
                return;
            }

            if(local is not { IsRef: true, Parameter: null, Referent: { } referent })
            {
                return;
            }

            if(ArrayAliasRoot(local) is { } arrayAlias)
            {
                _ = trackedAliases.Add(arrayAlias);
                return;
            }

            if(throughReturn)
            {
                _ = trackedAliases.Add(local);
            }

            location = referent;
        }
    }

    private static Expression StructFieldRoot(Expression receiver)
    {
        while(BodyEmitter.Unlocated(receiver) is MemberAccessExpression
            { IsConditional: false, Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: { } parent }
            && TypeNameEmitter.IsValueKind(TypeNameEmitter.Closed(parent.Type)))
        {
            receiver = parent;
        }

        return BodyEmitter.Unlocated(receiver);
    }

    private static bool CanPromote(LocalVariable local)
    {
        return !local.IsRef && (local.Parameter is null || !LendingConvention.PassesLocation(local.Parameter))
            && (ValueCapableParameter(local.Type) || HasValueStorage(local.Type));
    }

    internal static bool HasValueStorage(IMistType type)
    {
        return TypeNameEmitter.IsValueKind(type)
            && TypeNameEmitter.Closed(type) is not (StructType { IsRef: true } or ConstructedType { Definition: StructType { IsRef: true } })
            && SlotBases.Answered(type) is null;
    }

    internal static bool ValueCapableParameter(IMistType type)
    {
        return TypeNameEmitter.Closed(type) is TypeParameter { IsDependent: false } parameter && !TypeNameEmitter.IsReferenceKind(parameter);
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
            && ArrayLocation(referent, throughArgument: true) is not null ? root : null;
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
        return CanTrackStorage(local.Type)
            && (local.Parameter is { } parameter
                ? parameter.Modifier is { IsRef: true, IsReadonly: false, Direction: not ByRefDirection.Out }
                : local is { IsRef: true, IsReadonly: false });
    }

    public static string? Box(LocalVariable local)
    {
        return current?.boxes.GetValueOrDefault(local);
    }

    public static bool TracksAlias(LocalVariable local)
    {
        return current?.trackedAliases.Contains(local) == true;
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
        return $"{TypeNames.Of("MistǀReceiver")}<{TypeNameEmitter.Emit(type)}>";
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

    public static void EmitCellBinding(LocalVariable local, CSharpWriter writer)
    {
        if(Box(local) is { } box)
        {
            writer.WriteLine($"var {box} = {BoxType(local)}.FromCell({LocalNames.Identifier(local)});");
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
                if(LocalNames.HasCell(local))
                {
                    EmitCellBinding(local, writer);
                }
                else if(BorrowsStorage(local))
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
        var weakTable = TypeNames.Of("System.Runtime.CompilerServices.ConditionalWeakTable");
        var function = TypeNames.Of("System.Func");
        var indexType = TypeNames.Of("System.Index");
        var unsafeType = TypeNames.Of("System.Runtime.CompilerServices.Unsafe");

        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine("internal sealed class MistǀReceiver<T>");
        using(writer.Block())
        {
            writer.WriteLine($"private static readonly {weakTable}<MistǀReceiver<T>, Target> targets = new();");
            writer.WriteLine($"private static readonly {weakTable}<MistǀReceiver<T>, object> locations = new();");
            writer.WriteLine("private static readonly object present = new();");
            writer.WriteLine($"private static readonly {weakTable}<T[], {TypeNames.Of("System.Collections.Generic.Dictionary")}<int, MistǀReceiver<T>>> elements = new();");
            writer.WriteLine($"private static readonly {weakTable}<object, {TypeNames.Of("System.Collections.Generic.List")}<MistǀReceiver<T>>> fields = new();");
            writer.WriteLine("private T local;");
            writer.WriteLine("private readonly T[]? array;");
            writer.WriteLine("private readonly int index;");
            // The field accessor keeps its owner alive after the managed reference used for binding goes out of scope.
            writer.WriteLine("private readonly FieldLocation? projection;");
            writer.WriteLine("public MistǀReceiver(T value) { local = value; if (typeof(T).IsValueType) locations.Add(this, present); }");
            writer.WriteLine("private MistǀReceiver(T[] array, int index) { local = default!; this.array = array; this.index = index; locations.Add(this, present); }");
            writer.WriteLine("private MistǀReceiver(FieldLocation projection) { local = default!; this.projection = projection; locations.Add(this, present); }");
            writer.WriteLine("public ref T Value => ref (projection is { } locate ? ref locate() : ref (array is { } items ? ref items[index] : ref local));");
            EmitFieldTracking(writer);
            writer.WriteLine($"public static MistǀReceiver<T> FromCell({AsyncLentLocations.CellType("T")} cell)");
            using(writer.Block())
            {
                writer.WriteLine("return new MistǀReceiver<T>(() => ref cell.Value);");
            }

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

            writer.WriteLine($"public static ref T TrackElement(T[] items, {indexType} index) {{ return ref TrackElement(items, index.GetOffset(items.Length)); }}");
            writer.WriteLine("public static ref readonly T TrackReadonlyElement(T[] items, int index)");
            using(writer.Block())
            {
                writer.WriteLine("if (typeof(T).IsValueType) return ref TrackElement(items, index);");
                writer.WriteLine("return ref items[index];");
            }

            writer.WriteLine($"public static ref readonly T TrackReadonlyElement(T[] items, {indexType} index) {{ return ref TrackReadonlyElement(items, index.GetOffset(items.Length)); }}");
            writer.WriteLine($"[return: {TypeNames.Attribute("System.Diagnostics.CodeAnalysis.NotNullIfNotNull")}(nameof(items))]");
            writer.WriteLine("public static T[]? TrackArray(T[]? items)");
            using(writer.Block())
            {
                writer.WriteLine("if (typeof(T).IsValueType && items is { Length: > 0 }) _ = elements.GetOrCreateValue(items);");
                writer.WriteLine("return items;");
            }

            writer.WriteLine($"public static TDelegate BindLocation<TDelegate>(in T location, {function}<Target, TDelegate> structure, {function}<T, TDelegate> reference)");
            using(writer.Block())
            {
                writer.WriteLine("return typeof(T).IsValueType && Find(in location) is { } receiver ? receiver.Bind(structure, reference) : reference(location);");
            }

            writer.WriteLine($"public TDelegate Bind<TDelegate>({function}<Target, TDelegate> structure, {function}<T, TDelegate> reference)");
            using(writer.Block())
            {
                writer.WriteLine("if (!typeof(T).IsValueType) return reference(Value);");
                writer.WriteLine("return structure(CurrentTarget());");
            }

            writer.WriteLine($"public TDelegate BindBorrowed<TDelegate>(T value, {function}<Target, TDelegate> structure, {function}<T, TDelegate> reference)");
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

            writer.WriteLine($"public static T RebindElement(T[] items, {indexType} index, T replacement) {{ return RebindElement(items, index.GetOffset(items.Length), replacement); }}");

            writer.WriteLine("public static T Rebind(ref T location, T replacement)");
            using(writer.Block())
            {
                writer.WriteLine("return FindExisting(in location) is { } receiver ? receiver.Rebind(replacement) : location = replacement;");
            }

            writer.WriteLine("public static T Replace(T value, scoped ref T slot)");
            using(writer.Block())
            {
                writer.WriteLine("var old = slot;");
                writer.WriteLine("_ = Rebind(ref slot, value);");
                writer.WriteLine("return old;");
            }

            writer.WriteLine("public static void Swap(ref T left, ref T right)");
            using(writer.Block())
            {
                writer.WriteLine($"if ({unsafeType}.AreSame(ref left, ref right)) return;");
                writer.WriteLine("var held = Replace(right, ref left);");
                writer.WriteLine("_ = Rebind(ref right, held);");
            }

            writer.WriteLine("private static MistǀReceiver<T>? Find(in T location)");
            using(writer.Block())
            {
                writer.WriteLine("if (FindExisting(in location) is { } existing) return existing;");
                writer.WriteLine("foreach (var (items, _) in elements)");
                using(writer.Block())
                {
                    writer.WriteLine($"ref var first = ref {TypeNames.Of("System.Runtime.InteropServices.MemoryMarshal")}.GetArrayDataReference(items);");
                    writer.WriteLine($"ref var candidate = ref {unsafeType}.AsRef(in location);");
                    writer.WriteLine($"var offset = {unsafeType}.ByteOffset(ref first, ref candidate);");
                    writer.WriteLine($"var size = {unsafeType}.SizeOf<T>();");
                    writer.WriteLine("if (offset < 0 || offset % size != 0 || offset / size >= items.Length) continue;");
                    writer.WriteLine("var index = (int)(offset / size);");
                    writer.WriteLine($"if ({unsafeType}.AreSame(ref items[index], ref candidate))");
                    using(writer.Block())
                    {
                        writer.WriteLine("return Element(items, index);");
                    }
                }

                writer.WriteLine("return null;");
            }

            writer.WriteLine("private static MistǀReceiver<T>? FindExisting(in T location)");
            using(writer.Block())
            {
                writer.WriteLine("foreach (var entry in locations)");
                using(writer.Block())
                {
                    writer.WriteLine($"if ({unsafeType}.AreSame(ref entry.Key.Value, ref {unsafeType}.AsRef(in location))) return entry.Key;");
                }

                writer.WriteLine("return null;");
            }

            writer.WriteLine("private Target CurrentTarget() => targets.GetValue(this, receiver => new Target(receiver));");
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

    private static void EmitFieldTracking(CSharpWriter writer)
    {
        var unsafeType = TypeNames.Of("System.Runtime.CompilerServices.Unsafe");

        writer.WriteLine("public delegate ref T FieldLocation();");
        writer.WriteLine("public delegate ref T ClassField<TOwner>(TOwner owner);");
        writer.WriteLine("public delegate ref T StructField<TOwner>(ref TOwner owner);");
        writer.WriteLine("public static ref T TrackStaticField(FieldLocation access)");
        using(writer.Block())
        {
            writer.WriteLine("ref var location = ref access();");
            writer.WriteLine("if (typeof(T).IsValueType) TrackField(present, ref location, access);");
            writer.WriteLine("return ref location;");
        }

        writer.WriteLine("public static ref T TrackClassField<TOwner>(TOwner owner, ClassField<TOwner> access) where TOwner : class");
        using(writer.Block())
        {
            writer.WriteLine("ref var location = ref access(owner);");
            writer.WriteLine("if (typeof(T).IsValueType) TrackField(owner, ref location, () => ref access(owner));");
            writer.WriteLine("return ref location;");
        }

        writer.WriteLine("public static ref T TrackStructField<TOwner>(in TOwner owner, StructField<TOwner> access)");
        using(writer.Block())
        {
            writer.WriteLine($"ref var location = ref access(ref {unsafeType}.AsRef(in owner));");
            writer.WriteLine("if (typeof(T).IsValueType && MistǀReceiver<TOwner>.Find(in owner) is { } root)");
            using(writer.Block())
            {
                writer.WriteLine("var target = root.CurrentTarget();");
                writer.WriteLine("TrackField(target, ref location, () => ref access(ref target.Value));");
            }

            writer.WriteLine("return ref location;");
        }

        writer.WriteLine("private static void TrackField(object owner, ref T location, FieldLocation access)");
        using(writer.Block())
        {
            writer.WriteLine("var receivers = fields.GetOrCreateValue(owner);");
            writer.WriteLine("lock (receivers)");
            using(writer.Block())
            {
                writer.WriteLine("foreach (var receiver in receivers)");
                using(writer.Block())
                {
                    writer.WriteLine($"if ({unsafeType}.AreSame(ref location, ref receiver.Value)) return;");
                }

                writer.WriteLine("receivers.Add(new MistǀReceiver<T>(access));");
            }
        }
    }
}