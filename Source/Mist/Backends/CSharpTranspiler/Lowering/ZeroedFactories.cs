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
/// than guessed. Static storage of a generic type has no hidden field to read at all, so it builds or
/// defaults a <c>T</c> from what C# supplies and asks a registry of its own first; one that cannot tell its products
/// apart is not asked.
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
            ? new Registry("MistFactory", ConstructorWitnesses.Supplies, Holders(model, type => type.Definition is StructType && ConstructorWitnesses.RequiredBy(type).Count > 0)) : null;
        var keeping = structs.Where(declaration => DefaultWitnesses.Stored(declaration).Count > 0).ToHashSet(ReferenceEqualityComparer.Instance);
        var defaults = keeping.Count > 0
            ? new Registry("MistDefaultFactory", DefaultWitnesses.Supplies, Holders(model, type => keeping.Contains(type.Definition))) : null;
        var building = types.Where(ConstructorWitnesses.BuildsInStaticStorage).ToHashSet<IMistType>(ReferenceEqualityComparer.Instance);
        var statics = building.Count > 0
            ? new Registry("MistStaticFactory", ConstructorWitnesses.SuppliesStatic, Holders(model, type => building.Contains(type.Definition)), refuses: false) : null;

        var defaulting = types.Where(DefaultWitnesses.DefaultsInStaticStorage).ToHashSet<IMistType>(ReferenceEqualityComparer.Instance);
        var staticDefaults = defaulting.Count > 0
            ? new Registry("MistStaticDefaultFactory", DefaultWitnesses.SuppliesStatic, Holders(model, type => defaulting.Contains(type.Definition)), refuses: false) : null;

        current = (factories ?? defaults ?? statics ?? staticDefaults) is null ? null : new ZeroedFactories(factories, defaults, statics, staticDefaults);
        return current;
    }

    public void Dispose()
    {
        current = null;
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

    private static IReadOnlyList<IMistType> Holders(ProgramModelClass model, Func<ConstructedType, bool> keeps)
    {
        var closed = model.TypeInterner.ConstructedTypes
            .Where(type => !TypeParameterOccurrences.BearsUnknown(type) && keeps(type));
        return [.. StampInstantiations.Closings(model, [.. closed]).Where(type => !TypeParameterOccurrences.BearsUnknown(type))];
    }

    private sealed class Registry
    {
        private readonly string name;

        private readonly Func<IMistType, IEnumerable<FactorySupply>> supplied;

        private readonly IReadOnlyList<IMistType> holders;

        private readonly IReadOnlyList<IMistType> hidden;

        private readonly bool refuses;

        public Registry(string name, Func<IMistType, IEnumerable<FactorySupply>> supplied, IReadOnlyList<IMistType> closings, bool refuses = true)
        {
            this.name = name;
            this.refuses = refuses;
            this.supplied = supplied;
            holders = [.. closings.Where(type => supplied(type).Any())];
            hidden = [.. holders.Where(type => supplied(type).Any(supply => !StampVisibility.Nameable(supply.Named)))];
        }

        public bool Used { get; private set; }

        public bool Supplies(TypeParameter parameter)
        {
            return holders.Any(holder => ConstructorWitnesses.RequiredBy(holder).Any(witness => ReferenceEquals(witness.Parameter, parameter)));
        }

        public string Read(string factory)
        {
            if(holders.Count == 0)
            {
                return "";
            }

            Used = true;
            return $"{TypeNames.Of(name)}<{factory}>.Supplied ?? ";
        }

        public IEnumerable<string> Registrations(object body, IMistType? enclosing)
        {
            if(hidden.Count == 0)
            {
                return [];
            }

            var mentioned = StampVisibility.Mentioned(body);
            var registrations = Supplies(hidden, nameable: false).Where(supply => StampVisibility.Registers(body, mentioned, enclosing, supply.Named))
                .Select(supply => $"{TypeNames.Of(name)}<{supply.Delegate}>.Ensure({supply.Factory});")
                .ToList();
            Used |= registrations.Count > 0;
            return registrations;
        }

        public void Emit(CSharpWriter writer)
        {
            writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
            writer.WriteLine($"internal static class {name}<T> where T : class");
            using(writer.Block())
            {
                writer.WriteLine($"public static T Supplied {{ get; private set; }} = {name}.Of(typeof(T)) as T;");
                writer.WriteBlankLine();
                writer.WriteLine("public static void Ensure(T factory)");
                using(writer.Block())
                {
                    writer.WriteLine("Supplied ??= factory;");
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
                    foreach(var supply in Supplies(holders, nameable: true))
                    {
                        writer.WriteLine($"if(type == typeof({supply.Delegate}))");
                        using(writer.Block())
                        {
                            writer.WriteLine($"return ({supply.Delegate})({supply.Factory});");
                        }

                        writer.WriteBlankLine();
                    }

                    writer.WriteLine("return null;");
                }
            }
        }

        private List<FactorySupply> Supplies(IReadOnlyList<IMistType> from, bool nameable)
        {
            using var unannotated = TypeNameEmitter.Oblivious();
            return [.. from.SelectMany(supplied)
                .Where(supply => StampVisibility.Nameable(supply.Named) == nameable)
                .GroupBy(supply => supply.Delegate, StringComparer.Ordinal)
                .Select(same => (Supply: same.First(), Agreed: same.All(supply => supply.Factory == same.First().Factory)))
                .Where(same => same.Agreed || refuses)
                .Select(same => same.Agreed ? same.Supply : same.Supply with { Factory = same.Supply.Refusal })];
        }
    }
}