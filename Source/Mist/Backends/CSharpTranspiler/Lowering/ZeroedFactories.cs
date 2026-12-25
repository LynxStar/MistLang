using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The construction factories and default witnesses of a struct C# zero-filled, an array element's among them. The hidden
/// field stays null, because C# compares it with the declared fields and filling it would make equal elements differ. A
/// null can be forwarded to any body, so each <c>new T(...)</c> and each <c>default</c> of a <c>T</c> replaces it as it
/// calls: with what C# itself can supply, or first with a registered delegate where some closing's product needs one.
/// The runtime type is all a zeroed struct says of its closing, so products it does not tell apart are refused rather
/// than guessed, unless array storage holds the factory for them (<see cref="HeldFactories"/>). A default whose closings
/// differ only in a length is still the first closing's, since code that asks no length reads it rightly. Static storage of a
/// generic type has no hidden field to read at all, so it builds or defaults a <c>T</c> from what C# supplies and
/// asks a registry of its own first. That one is keyed by the type holding the storage too where delegates alone would
/// collide, and where two closings share that type only those the program reads count
/// (<see cref="StaticStorageReach"/>). Two such closings the program reads have a holder each
/// (<see cref="AbsentClosings"/>), which asks with its witnesses; products still not told apart are left to C#.
/// </summary>
internal sealed class ZeroedFactories : IDisposable
{
    [ThreadStatic]
    private static ZeroedFactories? current;

    private readonly Registry? factories;

    private readonly Registry? defaults;

    private readonly Registry? statics;

    private readonly Registry? staticDefaults;

    private ZeroedFactories(Registry? factories, Registry? defaults, Registry? statics, Registry? staticDefaults)
    {
        this.factories = factories;
        this.defaults = defaults;
        this.statics = statics;
        this.staticDefaults = staticDefaults;
    }

    public static bool Possible => current?.factories is not null;

    public static bool DefaultsPossible => current?.defaults is not null;

    public static bool Used => Registries().Any(registry => registry.Used);

    public static IDisposable? Enter(ProgramModelClass model)
    {
        var types = SourceTypes.Of(model).OfType<ConcreteType>().ToList();
        var structs = types.OfType<StructType>().ToList();
        var factories = structs.Exists(declaration => ConstructorWitnesses.Stored(declaration).Count > 0)
            ? new Registry("MistFactory", ConstructorWitnesses.Supplies, Holders(model, type => type.Definition is StructType && ConstructorWitnesses.RequiredBy(type).Count > 0, ClosingWitnesses.HoldsLengths), close: close) : null;
        var keeping = structs.Where(declaration => DefaultWitnesses.Stored(declaration).Count > 0).ToHashSet(ReferenceEqualityComparer.Instance);
        var defaults = keeping.Count > 0
            ? new Registry("MistDefaultFactory", DefaultWitnesses.Supplies, Holders(model, type => keeping.Contains(type.Definition), ClosingWitnesses.HoldsLengths), close: close, erases: true) : null;
        current = new ZeroedFactories(factories, defaults, statics: null, staticDefaults: null);
        var building = types.Where(ConstructorWitnesses.BuildsInStaticStorage).ToHashSet<IMistType>(ReferenceEqualityComparer.Instance);
        var statics = building.Count > 0
            ? new Registry("MistStaticFactory", ConstructorWitnesses.SuppliesStatic, Holders(model, type => building.Contains(type.Definition)), reads(building)) : null;

        var defaulting = types.Where(DefaultWitnesses.DefaultsInStaticStorage).ToHashSet<IMistType>(ReferenceEqualityComparer.Instance);
        var staticDefaults = defaulting.Count > 0
            ? new Registry("MistStaticDefaultFactory", DefaultWitnesses.SuppliesStatic, Holders(model, type => defaulting.Contains(type.Definition)), reads(defaulting)) : null;

        current = (factories ?? defaults ?? statics ?? staticDefaults) is null ? null : new ZeroedFactories(factories, defaults, statics, staticDefaults);
        return current;

        IReadOnlyList<IMistType> close(IMistType holder)
        {
            using var written = TypeNameEmitter.Unsubstituted();
            return StampInstantiations.Closings(model, [holder], ClosingWitnesses.HoldsLengths);
        }

        Func<StaticStorageReach> reads(IEnumerable<IMistType> declarations)
        {
            return () => StaticStorageReach.Of(model, [.. declarations.OfType<ConcreteType>()]);
        }
    }

    public void Dispose()
    {
        current = null;
    }

    public static bool AnyRefused => current is { } entered && (entered.defaults?.RefusesAny == true || entered.factories?.RefusesAny == true);

    public static bool AnyApart => ClosingWitnesses.HoldsLengths && (current?.factories?.Holds == true || current?.defaults?.Holds == true);

    public static IEnumerable<FactorySupply> Refused(IMistType holder, bool startsStatic = false)
    {
        return (current?.defaults?.Refused(holder, startsStatic) ?? []).Concat(current?.factories?.Refused(holder, startsStatic) ?? []);
    }

    public static string Read(string factory)
    {
        return current?.factories?.Read(factory) ?? "";
    }

    public static string ReadDefault(string witness)
    {
        return current?.defaults?.Read(witness) ?? "";
    }

    public static bool SuppliesStatic(TypeParameter parameter)
    {
        return current?.statics?.Supplies(parameter) == true;
    }

    public static string ReadStatic(string factory)
    {
        return current?.statics?.Read(factory) ?? "";
    }

    public static string ReadStaticDefault(string witness)
    {
        return current?.staticDefaults?.Read(witness) ?? "";
    }

    public static IEnumerable<string> Registrations(object body, IMistType? enclosing)
    {
        return Registries().SelectMany(registry => registry.Registrations(body, enclosing));
    }

    public static void Emit(CSharpWriter writer)
    {
        foreach(var (index, registry) in Registries().Where(registry => registry.Used).Index())
        {
            if(index > 0)
            {
                writer.WriteBlankLine();
            }

            registry.Emit(writer);
        }
    }

    private static IEnumerable<Registry> Registries()
    {
        return new[] { current?.factories, current?.defaults, current?.statics, current?.staticDefaults }.OfType<Registry>();
    }

    private static (IReadOnlyList<IMistType> Written, IReadOnlyList<IMistType> Closed) Holders(ProgramModelClass model, Func<ConstructedType, bool> keeps, bool keepsLengths = false)
    {
        IReadOnlyList<IMistType> written = [.. model.TypeInterner.ConstructedTypes
            .Where(type => !TypeParameterOccurrences.BearsUnknown(type) && keeps(type)).Select(Enclosed)];
        return (written, [.. StampInstantiations.Closings(model, written, keepsLengths).Where(type => !TypeParameterOccurrences.BearsUnknown(type))]);
    }

    private static ConstructedType Enclosed(ConstructedType type)
    {
        return type is { Enclosing: null, Definition: MistType { DeclaringType: MemberType outer } } && TypeParameterReach.Around(outer).Count > 0
            ? new ConstructedType(type.Definition, type.TypeArguments, Enclosed(new ConstructedType(outer, outer.TypeParametersList)))
            : type;
    }

    private sealed class Registry
    {
        private readonly string name;

        private readonly Func<IMistType, IEnumerable<FactorySupply>> supplied;

        private readonly IReadOnlyList<IMistType> holders;

        private readonly IReadOnlyList<IMistType> hidden;

        private readonly bool refuses;

        private readonly HashSet<IMistType> erased;

        private readonly Lazy<HashSet<string>> refused;

        private readonly Lazy<bool> refusesAny;

        private readonly bool owned;

        private readonly StaticStorageReach? reach;

        private readonly Lazy<List<(FactorySupply Supply, string Witnesses)>> split;

        private readonly Func<IMistType, IReadOnlyList<IMistType>>? close;

        private readonly Dictionary<TypeParameter, int> known = new(ReferenceEqualityComparer.Instance);

        private readonly Dictionary<string, HashSet<string>> reached = new(StringComparer.Ordinal);

        public Registry(string name, Func<IMistType, IEnumerable<FactorySupply>> supplied, (IReadOnlyList<IMistType> Written, IReadOnlyList<IMistType> Closed) closings,
            Func<StaticStorageReach>? reach = null, Func<IMistType, IReadOnlyList<IMistType>>? close = null, bool erases = false)
        {
            this.name = name;
            this.close = close;
            refuses = reach is null;
            erased = new HashSet<IMistType>(erases ? closings.Closed.DistinctBy(TypeNameEmitter.Emit, StringComparer.Ordinal) : [], ReferenceEqualityComparer.Instance);
            this.supplied = supplied;
            using var nested = NestedFactories.Enter();
            holders = [.. closings.Closed.Where(type => supplied(type).Any())];
            owned = !refuses && Collides(holders);
            hidden = [.. holders.Where(type => Supplied(type).Any(supply => !StampVisibility.Nameable(supply.Named)))];
            this.reach = owned && ShareAType(holders) ? reach!() : null;
            refused = new Lazy<HashSet<string>>(() => [.. Supplies(holders, nameable: true).Concat(Supplies(hidden, nameable: false))
                .Where(supply => supply.Factory == supply.Refusal).Select(supply => supply.Delegate)]);
            split = new Lazy<List<(FactorySupply, string)>>(Split);
            refusesAny = new Lazy<bool>(() =>
            {
                using var nested = NestedFactories.Enter();
                return holders.Concat(closings.Written).Any(holder => Refused(holder).Any());
            });
        }

        public bool RefusesAny => refusesAny.Value;

        public bool Holds => holders.Count > 0;

        public bool Used { get; private set; }

        public bool Supplies(TypeParameter parameter)
        {
            return holders.Any(holder => ConstructorWitnesses.RequiredBy(holder).Any(witness => ReferenceEquals(witness.Parameter, parameter)));
        }

        public IEnumerable<FactorySupply> Refused(IMistType holder, bool startsStatic = false)
        {
            using var unannotated = TypeNameEmitter.Oblivious();
            return [.. supplied(holder).Where(supply => Refuses(holder, supply, startsStatic))];
        }

        public string Read(string factory)
        {
            if(holders.Count == 0)
            {
                return "";
            }

            Used = true;
            var held = $"{TypeNames.Of(name)}<{factory}{(owned ? $", {FieldReceiver.EmittingName ?? "object"}" : "")}>";
            return split.Value.Count > 0 && ClosingWitnesses.Stored(FieldReceiver.Emitting) is { Count: > 0 } witnesses
                ? $"{held}.Of({string.Join(", ", witnesses.Select(SlotReach.Read))}) ?? "
                : $"{held}.Supplied ?? ";
        }

        public IEnumerable<string> Registrations(object body, IMistType? enclosing)
        {
            if(hidden.Count == 0)
            {
                return [];
            }

            var mentioned = StampVisibility.Mentioned(body);
            var registrations = Supplies(hidden, nameable: false).Where(supply => StampVisibility.Registers(body, mentioned, enclosing, supply.Named))
                .Select(supply => $"{TypeNames.Of(name)}<{supply.Key}>.Ensure({supply.Erased ?? supply.Factory});")
                .ToList();
            Used |= registrations.Count > 0;
            return registrations;
        }

        public void Emit(CSharpWriter writer)
        {
            var parameters = owned ? "T, TOwner" : "T";
            writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
            writer.WriteLine($"internal static class {name}<{parameters}> where T : class");
            using(writer.Block())
            {
                writer.WriteLine($"public static T Supplied {{ get; private set; }} = {name}.Of(typeof({(owned ? $"{name}<{parameters}>" : "T")})) as T;");
                writer.WriteBlankLine();
                writer.WriteLine("public static void Ensure(T factory)");
                using(writer.Block())
                {
                    writer.WriteLine("Supplied ??= factory;");
                }

                if(split.Value.Count > 0)
                {
                    writer.WriteBlankLine();
                    writer.WriteLine($"public static T Of(params object[] closing) => {name}.Of(typeof({name}<{parameters}>), closing) as T ?? Supplied;");
                }
            }

            writer.WriteBlankLine();
            writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
            writer.WriteLine($"internal static class {name}");
            using(writer.Block())
            {
                writer.WriteLine($"public static object Of({TypeNames.Of("System.Type")} type)");
                using(writer.Block())
                {
                    var supplies = Supplies(holders, nameable: true);
                    var written = owned ? [] : supplies.Where(supply => supply.Factory != supply.Refusal).ToDictionary(supply => supply.Key, supply => supply.Factory, StringComparer.Ordinal);
                    using var nested = NestedFactories.Enter(shared);

                    foreach(var supply in supplies)
                    {
                        writer.WriteLine($"if(type == typeof({(owned ? $"{name}<{supply.Key}>" : supply.Key)}))");
                        using(writer.Block())
                        {
                            writer.WriteLine($"return ({supply.Delegate})({(written.ContainsKey(supply.Key) ? supply.Render() : supply.Erased ?? supply.Factory)});");
                        }

                        writer.WriteBlankLine();
                    }

                    writer.WriteLine("return null;");

                    string? shared(IMistType product, string factory)
                    {
                        using var unannotated = TypeNameEmitter.Oblivious();
                        var key = DefaultConstraintWitness.DelegateType(product);
                        return written.GetValueOrDefault(key) == factory ? $"{TypeNames.Of(name)}<{key}>.Supplied" : null;
                    }
                }

                if(split.Value.Count > 0)
                {
                    EmitSplit(writer);
                }
            }
        }

        private void EmitSplit(CSharpWriter writer)
        {
            writer.WriteBlankLine();
            writer.WriteLine($"public static object Of({TypeNames.Of("System.Type")} type, object[] closing)");
            using(writer.Block())
            {
                foreach(var (supply, witnesses) in split.Value)
                {
                    writer.WriteLine($"if(type == typeof({name}<{supply.Key}>) && {TypeNames.Of("System.Linq.Enumerable")}.SequenceEqual(closing, new object[] {{ {witnesses} }}))");
                    using(writer.Block())
                    {
                        writer.WriteLine($"return ({supply.Delegate})({supply.Factory});");
                    }

                    writer.WriteBlankLine();
                }

                writer.WriteLine("return null;");
            }
        }

        private List<(FactorySupply Supply, string Witnesses)> Split()
        {
            if(reach is null || !ClosingWitnesses.HoldsAbsences)
            {
                return [];
            }

            using var unannotated = TypeNameEmitter.Oblivious();
            using var nested = NestedFactories.Enter();
            return [.. holders.Where(reach.Reads).SelectMany(holder => Supplied(holder).Select(supply => (Supply: supply, Witnesses: Witnesses(holder))))
                .Where(supplies => supplies.Witnesses.Length > 0 && StampVisibility.Nameable(supplies.Supply.Named))
                .GroupBy(supplies => supplies.Supply.Key, StringComparer.Ordinal)
                .Where(same => Agreed(same.Select(supplies => supplies.Supply)) is null)
                .SelectMany(same => same.DistinctBy(supplies => supplies.Witnesses, StringComparer.Ordinal))];
        }

        private static string Witnesses(IMistType holder)
        {
            return string.Join(", ", ClosingWitnesses.Stored(holder)
                .Select(parameter => BodyEmitter.Witness(SlotRoutes.Argument(holder, parameter) ?? parameter, diagnostics: null, slot: parameter)));
        }

        private List<FactorySupply> Supplies(IReadOnlyList<IMistType> from, bool nameable)
        {
            using var unannotated = TypeNameEmitter.Oblivious();
            using var nested = NestedFactories.Enter();
            return [.. from.SelectMany(holder => Supplied(holder).Select(supply => (Holder: holder, Supply: supply)))
                .Where(supplies => StampVisibility.Nameable(supplies.Supply.Named) == nameable)
                .GroupBy(supplies => supplies.Supply.Key, StringComparer.Ordinal)
                .Select(same => Agreed(same.Select(supplies => supplies.Supply)) ?? (refuses
                    ? same.First().Supply with
                    {
                        Factory = same.First().Supply.Refusal,
                        Erased = Agreed(same.Where(supplies => erased.Contains(supplies.Holder)).Select(supplies => supplies.Supply))?.Factory,
                    }
                    : Agreed(same.Where(supplies => reach?.Reads(supplies.Holder) == true).Select(supplies => supplies.Supply))))
                .OfType<FactorySupply>()];
        }

        private bool Refuses(IMistType holder, FactorySupply supply, bool startsStatic)
        {
            var parameters = TypeParameterReach.Collect(supply.Named).ToList();
            return parameters.TrueForAll(SlotRoutes.IsValueRouted)
                ? parameters.Count > 0 || refused.Value.Contains(supply.Delegate)
                : refused.Value.Count > 0 && RefusedOnceClosed(holder).Contains(supply.Field) && ConstructorWitnesses.CreationInputs(holder).All(input => IsReadable(input) && !(startsStatic && IsNative(input)));
        }

        private static bool IsReadable(ConstructorInput input)
        {
            return input.Factory is not null || input.Parameter is not { DeclaringMethod: null, DeclaringType: AbstractType }
                || SlotReach.Default(input.Parameter) is not null;
        }

        private static bool IsNative(ConstructorInput input)
        {
            return (input.Factory is { } factory ? ConstructorWitnesses.InStaticStorage(factory) : DefaultWitnesses.InStaticStorage(input.Parameter)) is not null;
        }

        private HashSet<string> RefusedOnceClosed(IMistType holder)
        {
            var key = $"{holder.FullyQualifiedName}|{string.Join(",", TypeParameterReach.Collect(holder).Select(parameter =>
            {
                _ = known.TryAdd(parameter, known.Count);
                return known[parameter];
            }))}";

            if(!reached.TryGetValue(key, out var fields))
            {
                fields = [.. close!(holder).SelectMany(supplied).Where(supply => refused.Value.Contains(supply.Delegate)).Select(supply => supply.Field)];
                reached[key] = fields;
            }

            return fields;
        }

        private IEnumerable<FactorySupply> Supplied(IMistType holder)
        {
            return owned
                ? supplied(holder).Select(supply => supply with { Named = new TupleType([supply.Named, holder]), Owner = TypeNameEmitter.Emit(holder) })
                : supplied(holder);
        }

        private bool Collides(IReadOnlyList<IMistType> closings)
        {
            using var unannotated = TypeNameEmitter.Oblivious();
            using var nested = NestedFactories.Enter();
            return closings.SelectMany(supplied).GroupBy(supply => supply.Delegate, StringComparer.Ordinal).Any(same => Agreed(same) is null);
        }

        private static bool ShareAType(IReadOnlyList<IMistType> closings)
        {
            using var unannotated = TypeNameEmitter.Oblivious();
            return closings.DistinctBy(TypeNameEmitter.Emit, StringComparer.Ordinal).Count() < closings.Count;
        }

        private static FactorySupply? Agreed(IEnumerable<FactorySupply> supplies)
        {
            return supplies.DistinctBy(supply => supply.Factory, StringComparer.Ordinal).Take(2).ToList() is [var only] ? only : null;
        }
    }
}