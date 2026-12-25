using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Static storage of a value-routed type, one storage for each value of its slots (runtime-dependent-values design,
/// <em>Identity by value: static storage</em>). The type's static fields and static properties are instance members of a
/// nested holder, whose constructor takes the slot values and runs the static initializers and the static
/// constructor's body. A flattened struct initializes each ancestor's storage before its own. The type keeps
/// one table from the values to the holder, and a read or a write finds
/// the holder there. The table enters a holder before its constructor runs anything, so an initializer that reaches
/// the storage of its own value, directly or through a call, finds the holder being built, as a C# static
/// initializer reads its own type's statics while they are set; one lock across every table serializes the
/// building, so a holder is built exactly once for a value when two threads ask together, and two types whose
/// initializers reach each other cannot deadlock. A holder that failed to build is never built again, and
/// every later use fails as a failed C# static initializer does.
/// </summary>
internal static class StaticHolders
{
    public const string Holder = "__Statics";

    public const string Lookup = "__StaticsOf";

    public const string Table = "__statics";

    [ThreadStatic]
    private static bool used;

    [ThreadStatic]
    private static MemberType? building;

    public static void Reset()
    {
        used = false;
    }

    public static bool Used()
    {
        return used;
    }

    public static bool IsHeld(Field field, MemberType? owner)
    {
        return field.Modifiers is { IsStatic: true, IsIntrinsic: false } && Keeps(owner);
    }

    public static bool IsHeld(Property property, MemberType? owner)
    {
        return property is { Modifiers: { IsStatic: true, IsIntrinsic: false }, ProjectedParameter: null } && Keeps(owner);
    }

    public static bool IsHeld(Constructor constructor)
    {
        return constructor.Modifiers.IsStatic && Keeps(constructor.DeclaringType);
    }

    public static bool Keeps(MemberType? type)
    {
        return type is ConcreteType && SlotRoutes.Carried(type).Count > 0;
    }

    public static StructType? AbsorbingHolder(Method? method, MemberType? through)
    {
        return method is { Modifiers.IsStatic: true, DeclaringType: StructType declaring }
            && through is StructType absorbing && !ReferenceEquals(absorbing, declaring)
            && Keeps(absorbing) && UnsafeReach.DerivesFrom(absorbing, declaring)
            ? absorbing
            : null;
    }

    public static StructType? ImplicitCallHolder(object node, StructType owner)
    {
        var method = node switch
        {
            InvocationExpression { Receiver: not MemberAccessExpression } invocation => invocation.Method,
            FunctionReferenceExpression { Receiver: null } reference => reference.Method,
            _ => null,
        };

        return AbsorbingHolder(method, owner);
    }

    public static string AbsorbingParameter(TypeParameter slot)
    {
        return $"__holderǀ{SlotRoutes.Hidden(slot)}";
    }

    public static string SlotTypeIn(TypeParameter slot, IMistType? closing)
    {
        return !slot.IsDependent && SlotRoutes.Argument(closing, slot) is { } argument
            ? ClosingWitnesses.Of(TypeNameEmitter.Emit(argument))
            : SlotRoutes.Keyword(slot);
    }

    public static string AbsorbingFactory(ConstructorFactoryWitness factory)
    {
        return $"__holderǀ{ConstructorWitnesses.Name(factory)}";
    }

    public static IReadOnlyList<ConstructorFactoryWitness> AbsorbingFactories(StructType? holder)
    {
        return HasStaticConstructor(holder) ? Factories(holder) : [];
    }

    public static MemberType? MethodEntryHolder(Method method, MemberType? owner, StructType? absorbing)
    {
        if(method is not { Modifiers.IsStatic: true, Body: not null })
        {
            return null;
        }

        return absorbing ?? (owner is null || ReferenceEquals(owner, method.DeclaringType) ? method.DeclaringType : null);
    }

    public static CopyMatch? MatchCopy(StructType owner, StructType source, MemberType member, IMistType written)
    {
        var definition = written is ConstructedType constructed ? constructed.Definition : written;
        if(definition is not StructType through || !UnsafeReach.DerivesFrom(source, through) || !UnsafeReach.DerivesFrom(through, member))
        {
            return null;
        }

        var ancestor = StructFlattener.CollectAncestors(owner).FirstOrDefault(candidate => ReferenceEquals(candidate.Definition, through));
        if(ancestor is null)
        {
            return null;
        }

        var closing = TypeSubstitution.ForPath(receiver: null, ancestor.Path, interner: null).Apply(ancestor.Reference, interner: null);
        closing = TypeNameEmitter.Closed(closing);
        if(SameClosing(written, closing))
        {
            return new CopyMatch(owner, []);
        }

        if(written is not ConstructedType actual || closing is not ConstructedType absorbed
            || !SameClosing(actual.Enclosing, absorbed.Enclosing)
            || actual.TypeArguments.Count != absorbed.TypeArguments.Count
            || actual.TypeArguments.Count != through.TypeParametersList.Count)
        {
            return null;
        }

        var comparisons = new List<SlotComparison>();
        for(var i = 0; i < actual.TypeArguments.Count; i++)
        {
            var supplied = actual.TypeArguments[i];
            var expected = absorbed.TypeArguments[i];
            if(SameClosing(supplied, expected))
            {
                continue;
            }

            var slot = through.TypeParametersList[i];
            if(!SlotRoutes.IsValueRouted(slot) || !HasValue(supplied) || !HasValue(expected)
                || (supplied is LiftedType && expected is LiftedType))
            {
                return null;
            }

            comparisons.Add(new SlotComparison(slot, supplied, expected));
        }

        return new CopyMatch(owner, comparisons);
    }

    private static bool HasValue(IMistType argument)
    {
        return argument is LiftedType or CapturedValue or TypeParameter { IsDependent: true };
    }

    public sealed record CopyMatch(StructType Owner, IReadOnlyList<SlotComparison> Comparisons);

    public readonly record struct SlotComparison(TypeParameter Slot, IMistType Supplied, IMistType Expected);

    private static bool SameClosing(IMistType? left, IMistType? right)
    {
        return (left, right) switch
        {
            _ when ReferenceEquals(left, right) => true,
            (ConstructedType first, ConstructedType second) =>
                ReferenceEquals(first.Definition, second.Definition)
                && SameClosing(first.Enclosing, second.Enclosing)
                && first.TypeArguments.Count == second.TypeArguments.Count
                && first.TypeArguments.Zip(second.TypeArguments).All(pair => SameClosing(pair.First, pair.Second)),
            (LiftedType first, LiftedType second) => SameClosing(first.Type, second.Type) && Equals(first.Value, second.Value),
            (not null, not null) => ConversionRelation.IsIdentity(left, right),
            _ => false,
        };
    }

    public static IEnumerable<object> InitializerOrder(
        FlattenedStruct? flattened, IReadOnlyList<Field> fields, IEnumerable<Property> properties,
        IEnumerable<Constructor>? constructors = null)
    {
        var members = fields.Cast<object>().Concat(properties).Concat(constructors ?? []);

        if(flattened is null)
        {
            return StaticDefaultOrder.Of(members.OrderBy(member => member is Field field ? field.DeclarationNode?.Span.Start ?? int.MinValue : offset(member)));
        }

        return StaticDefaultOrder.Of(members.OrderBy(member => level(member switch
        {
            Field field => flattened.Fields.FirstOrDefault(candidate => ReferenceEquals(candidate.Field, field))?.DeclaringStruct,
            Property property => property.DeclaringType,
            Constructor constructor => constructor.DeclaringType,
            _ => null,
        }))
            .ThenBy(offset));

        static int offset(object member)
        {
            return (member switch
            {
                Field field => field.DeclarationNode,
                Property property => property.DeclarationNode,
                _ => null,
            })?.Span.Start ?? int.MaxValue;
        }

        int level(MemberType? declaring)
        {
            for(var i = 0; i < flattened.Ancestors.Length; i++)
            {
                if(ReferenceEquals(flattened.Ancestors[i].Definition, declaring))
                {
                    return i;
                }
            }

            return flattened.Ancestors.Length;
        }
    }

    public static IReadOnlyList<ConstructedType>? InheritedPath(FlattenedStruct? flattened, Field field)
    {
        return flattened?.Fields.FirstOrDefault(candidate => ReferenceEquals(candidate.Field, field))?.Path;
    }

    public static IReadOnlyList<ConstructedType>? InheritedPath(FlattenedStruct? flattened, Property property)
    {
        return flattened?.PropertyPaths.GetValueOrDefault(property);
    }

    public static IEnumerable<Constructor> Constructors(ConcreteType type, FlattenedStruct? flattened)
    {
        return (flattened?.Ancestors.SelectMany(ancestor => ancestor.Definition.ConstructorsList) ?? [])
            .Concat(type.ConstructorsList)
            .Where(constructor => constructor.Modifiers.IsStatic);
    }

    public static bool HasAbsorbedConstructor(IEnumerable<AbsorbedAncestor> ancestors)
    {
        return ancestors.Any(ancestor => ancestor.Definition.ConstructorsList.Exists(constructor => constructor.Modifiers.IsStatic));
    }

    public static bool HasStaticConstructor(MemberType? type)
    {
        return type is ConcreteType concrete && Keeps(concrete)
            && (concrete.ConstructorsList.Exists(constructor => constructor.Modifiers.IsStatic)
                || (concrete is StructType derived && HasAbsorbedConstructor(StructFlattener.CollectAncestors(derived))));
    }

    public static string Runtime()
    {
        used = true;
        return TypeNames.Of("MistStatics");
    }

    public static string Through(string type, IEnumerable<string> values)
    {
        return $"{type}.{Lookup}({string.Join(", ", values)})";
    }

    public static IReadOnlyList<ConstructorFactoryWitness> Factories(MemberType? type)
    {
        return type is ConcreteType concrete && Keeps(concrete)
            ? [.. ConstructorWitnesses.Stored(concrete).Where(witness => ClosingWitnesses.IsFactored(witness.Parameter))]
            : [];
    }

    public static IDisposable Building(MemberType type)
    {
        var previous = building;
        building = type;
        return new Scope(previous);
    }

    public static bool InHolder => building is not null;

    public static bool IsBuilding(MemberType type)
    {
        return ReferenceEquals(building, type);
    }

    public static string KeyType(IReadOnlyList<TypeParameter> slots)
    {
        return slots.Count == 1 ? KeyPart(slots[0]) : $"({string.Join(", ", slots.Select(KeyPart))})";
    }

    public static string Key(IReadOnlyList<TypeParameter> slots)
    {
        return slots.Count == 1 ? Keyed(slots[0]) : $"({string.Join(", ", slots.Select(Keyed))})";
    }

    public static string Unpacked(IReadOnlyList<TypeParameter> slots, string key)
    {
        return slots.Count == 1 ? Opened(slots[0], key) : string.Join(", ", slots.Select((slot, i) => Opened(slot, $"{key}.Item{i + 1}")));
    }

    /// <summary>
    /// A slot whose domain is a readonly stampable struct is keyed by its value, field by field, whatever
    /// <c>IEquatable</c> the struct declares (runtime-dependent-values Requirement 6): <c>Value</c> compares
    /// through <c>object.Equals</c>, which a Mist struct cannot override, so it is the runtime's own field equality.
    /// </summary>
    public static bool ByValue(TypeParameter slot)
    {
        return slot.IsDependent && SlotReads.IsStamped(slot);
    }

    public static string ValuesEqual(TypeParameter slot, string supplied, string expected)
    {
        var keyword = SlotRoutes.Keyword(slot);
        return ByValue(slot)
            ? $"new {Runtime()}.Value<{keyword}>({supplied}).Equals(new {Runtime()}.Value<{keyword}>({expected}))"
            : $"{TypeNames.Of("System.Collections.Generic.EqualityComparer")}<{keyword}>.Default.Equals({supplied}, {expected})";
    }

    private static string KeyPart(TypeParameter slot)
    {
        return ByValue(slot) ? $"{Runtime()}.Value<{SlotRoutes.Keyword(slot)}>" : SlotRoutes.Keyword(slot);
    }

    private static string Keyed(TypeParameter slot)
    {
        return ByValue(slot) ? $"new {Runtime()}.Value<{SlotRoutes.Keyword(slot)}>({SlotRoutes.Hidden(slot)})"
            : !slot.IsDependent && ClosingWitnesses.AnyPassedToCopies ? $"{SlotRoutes.Hidden(slot)}?.Key"
            : SlotRoutes.Hidden(slot);
    }

    private static string Opened(TypeParameter slot, string read)
    {
        return ByValue(slot) ? $"{read}.Of" : read;
    }

    public static Accessibility Reach(Accessibility declared)
    {
        return declared is Accessibility.Public or Accessibility.Protected ? Accessibility.Public : Accessibility.Internal;
    }

    public static void Emit(CSharpWriter writer)
    {
        var initializationException = TypeNames.Of("System.TypeInitializationException");
        var function = TypeNames.Of("System.Func");
        var exception = TypeNames.Of("System.Exception");
        var dictionary = TypeNames.Of("System.Collections.Generic.Dictionary");
        var concurrentDictionary = TypeNames.Of("System.Collections.Concurrent.ConcurrentDictionary");

        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine("internal static class MistStatics");

        using(writer.Block())
        {
            writer.WriteLine("private static readonly object gate = new object();");
            writer.WriteBlankLine();
            writer.WriteLine($"internal readonly struct Value<T> : {TypeNames.Of("System.IEquatable")}<Value<T>> where T : struct");

            using(writer.Block())
            {
                writer.WriteLine("public readonly T Of;");
                writer.WriteBlankLine();
                writer.WriteLine("public Value(T of)");

                using(writer.Block())
                {
                    writer.WriteLine("this.Of = of;");
                }

                writer.WriteBlankLine();
                writer.WriteLine("public bool Equals(Value<T> other) => ((object)this.Of).Equals(other.Of);");
                writer.WriteLine("public override bool Equals(object other) => other is Value<T> value && this.Equals(value);");
                writer.WriteLine("public override int GetHashCode() => ((object)this.Of).GetHashCode();");
            }

            writer.WriteBlankLine();
            writer.WriteLine("internal sealed class Table<TKey, THolder> where TKey : notnull where THolder : class");

            using(writer.Block())
            {
                writer.WriteLine($"private readonly {concurrentDictionary}<TKey, THolder> made = new {concurrentDictionary}<TKey, THolder>();");
                writer.WriteLine($"private readonly {dictionary}<TKey, THolder> making = new {dictionary}<TKey, THolder>();");
                writer.WriteLine($"private readonly {dictionary}<TKey, {exception}> failed = new {dictionary}<TKey, {exception}>();");
                writer.WriteLine($"private readonly {function}<TKey, THolder> create;");
                writer.WriteBlankLine();
                writer.WriteLine($"public Table({function}<TKey, THolder> create)");

                using(writer.Block())
                {
                    writer.WriteLine("this.create = create;");
                }

                writer.WriteBlankLine();
                writer.WriteLine("public THolder Of(TKey key)");

                using(writer.Block())
                {
                    writer.WriteLine("return Of(key, create);");
                }

                writer.WriteBlankLine();
                writer.WriteLine($"public THolder Of(TKey key, {function}<TKey, THolder> create)");

                using(writer.Block())
                {
                    writer.WriteLine("if (made.TryGetValue(key, out var held))");

                    using(writer.Block())
                    {
                        writer.WriteLine("return held;");
                    }

                    writer.WriteBlankLine();
                    writer.WriteLine("lock (gate)");

                    using(writer.Block())
                    {
                        writer.WriteLine("if (made.TryGetValue(key, out held) || making.TryGetValue(key, out held))");

                        using(writer.Block())
                        {
                            writer.WriteLine("return held;");
                        }

                        writer.WriteBlankLine();
                        writer.WriteLine("if (failed.TryGetValue(key, out var cause))");

                        using(writer.Block())
                        {
                            writer.WriteLine($"throw new {initializationException}(typeof(THolder).DeclaringType?.FullName, cause);");
                        }

                        writer.WriteBlankLine();
                        writer.WriteLine("try");

                        using(writer.Block())
                        {
                            writer.WriteLine("held = create(key);");
                        }

                        writer.WriteLine($"catch ({exception} thrown)");

                        using(writer.Block())
                        {
                            writer.WriteLine("failed[key] = thrown;");
                            writer.WriteLine($"throw new {initializationException}(typeof(THolder).DeclaringType?.FullName, thrown);");
                        }

                        writer.WriteLine("finally");

                        using(writer.Block())
                        {
                            writer.WriteLine("making.Remove(key);");
                        }

                        writer.WriteBlankLine();
                        writer.WriteLine("made[key] = held;");
                        writer.WriteLine("return held;");
                    }
                }

                writer.WriteBlankLine();
                writer.WriteLine("public void Enter(TKey key, THolder holder)");

                using(writer.Block())
                {
                    writer.WriteLine("making[key] = holder;");
                }
            }
        }
    }

    private sealed class Scope(MemberType? previous) : IDisposable
    {
        public void Dispose()
        {
            building = previous;
        }
    }
}