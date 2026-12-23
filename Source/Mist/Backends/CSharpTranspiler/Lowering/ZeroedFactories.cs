using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The construction factories of a struct C# zero-filled, an array element's among them. The hidden field stays null,
/// because C# compares it with the declared fields and filling it would make equal elements differ. A null can be
/// forwarded to any body, so each <c>new T(...)</c> replaces it as it calls: with the C# constraint, or first with a
/// registered factory where some closing's product takes hidden values that constraint cannot supply. The runtime type
/// is all a zeroed struct says of its closing, so products it does not tell apart are refused rather than guessed.
/// </summary>
internal sealed class ZeroedFactories : IDisposable
{
    private const string Holder = "MistFactory";

    [ThreadStatic]
    private static ZeroedFactories? current;

    private readonly IReadOnlyList<IMistType> holders;

    private bool used;

    private ZeroedFactories(IReadOnlyList<IMistType> holders)
    {
        this.holders = holders;
    }

    public static bool Possible => current is not null;

    public static bool Used => current?.used == true;

    public static IDisposable? Enter(ProgramModelClass model)
    {
        current = SourceTypes.Of(model).OfType<StructType>().Any(declaration => ConstructorWitnesses.Stored(declaration).Count > 0)
            ? new ZeroedFactories(Holders(model)) : null;
        return current;
    }

    public void Dispose()
    {
        current = null;
    }

    public static string Read(string factory)
    {
        if(current is not { holders.Count: > 0 })
        {
            return "";
        }

        current.used = true;
        return $"{TypeNames.Of(Holder)}<{factory}>.Supplied ?? ";
    }

    public static IEnumerable<string> Registrations(object body, IMistType? enclosing)
    {
        if(current is null || Supplies(nameable: false) is not { Count: > 0 } supplies)
        {
            return [];
        }

        var mentioned = StampVisibility.Mentioned(body);
        var registrations = supplies.Where(supply => StampVisibility.Registers(body, mentioned, enclosing, supply.Named))
            .Select(supply => $"{TypeNames.Of(Holder)}<{supply.Delegate}>.Ensure({supply.Factory});")
            .ToList();
        current.used |= registrations.Count > 0;
        return registrations;
    }

    public static void Emit(CSharpWriter writer)
    {
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine($"internal static class {Holder}<T> where T : class");
        using(writer.Block())
        {
            writer.WriteLine($"public static T Supplied {{ get; private set; }} = {Holder}.Of(typeof(T)) as T;");
            writer.WriteBlankLine();
            writer.WriteLine("public static void Ensure(T factory)");
            using(writer.Block())
            {
                writer.WriteLine("Supplied ??= factory;");
            }
        }

        writer.WriteBlankLine();
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine($"internal static class {Holder}");
        using(writer.Block())
        {
            writer.WriteLine($"public static object Of({TypeNames.Of("System.Type")} type)");
            using(writer.Block())
            {
                foreach(var supply in Supplies(nameable: true))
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

    private static List<FactorySupply> Supplies(bool nameable)
    {
        using var unannotated = TypeNameEmitter.Oblivious();
        return [.. (current?.holders ?? []).SelectMany(ConstructorWitnesses.Supplies)
            .Where(supply => StampVisibility.Nameable(supply.Named) == nameable)
            .GroupBy(supply => supply.Delegate, StringComparer.Ordinal)
            .Select(same => same.All(supply => supply.Factory == same.First().Factory) ? same.First() : same.First() with { Factory = same.First().Refusal })];
    }

    private static IReadOnlyList<IMistType> Holders(ProgramModelClass model)
    {
        var closed = model.TypeInterner.ConstructedTypes
            .Where(type => type.Definition is StructType && !TypeParameterOccurrences.BearsUnknown(type) && ConstructorWitnesses.RequiredBy(type).Count > 0);
        return [.. StampInstantiations.Closings(model, [.. closed])
            .Where(type => !TypeParameterOccurrences.BearsUnknown(type) && ConstructorWitnesses.Supplies(type).Any())];
    }
}