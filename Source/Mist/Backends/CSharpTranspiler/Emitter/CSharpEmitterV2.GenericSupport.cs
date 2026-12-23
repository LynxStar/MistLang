using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed partial class CSharpEmitterV2
{
    private IReadOnlyList<(MistType Definition, IReadOnlyList<int> Widths)> monomorphs = [];
    private ILookup<MistType, IReadOnlyList<int>>? nestedWidths;
    private VariadicUseRegistry variadicUses = new();

    private IDisposable SpecializeUnions(ProgramModelClass model)
    {
        var specialization = SpecializeSlotOptionals(model) ?? UnionSpecialization.Enter(model, diagnostics);

        while(!diagnostics.HasErrors && SlotRoutes.Widen(model, UnionSpecialization.UnspelledInCopies(SourceBodies.Of(model))))
        {
            specialization.Dispose();
            _ = ClosingProperties.Enter(model);
            specialization = UnionSpecialization.Enter(model, diagnostics);
        }

        return specialization;
    }

    /// <summary>
    /// An endless family has no copies to emit, but C# runs the generic itself where nothing in it is empty.
    /// </summary>
    private IDisposable? SpecializeSlotOptionals(ProgramModelClass model)
    {
        IDisposable? specialization = null;
        var withheld = diagnostics.Withhold(() => specialization = UnionSpecialization.Enter(model, diagnostics));

        if(withheld.Occurrences.Any(diagnostic => diagnostic.Number == BackendDiagnostics.UnboundedSpecialization.Number) && SlotOptionals.Withdraw(model))
        {
            withheld.Discard();
            specialization?.Dispose();
            return null;
        }

        withheld.Commit();
        return specialization;
    }

    private bool DiscoverMonomorphs(ProgramModelClass model)
    {
        var discovered = MonomorphSet.Discover(model);
        if(discovered.Growth is { } growth)
        {
            growth.Report(model, diagnostics, BackendDiagnostics.UnboundedPackSpecialization, new NameValue(growth.Parameter.Name));
            return false;
        }

        (monomorphs, variadicUses) = (discovered.Types, discovered.Methods);
        nestedWidths = MonomorphEmitter.NestedWidths(monomorphs);
        return true;
    }

    /// <summary>
    /// Every interned value of a declared kind gets a carrier, more than are reachable: a spare one
    /// is an unreferenced struct while a missing one fails the build of generated code, and the uses
    /// are split between constructed types and method call sites.
    /// </summary>
    private void EmitDependentCarriers(string outputDir, GeneratedFiles files)
    {
        var interner = ((ProgramModelClass)programModel).TypeInterner;
        var kinds = new SortedSet<DependentKind>();

        foreach(var parameter in DependentParameters())
        {
            if(parameter is { IsDependent: true, IsPack: false, Domain: { } declared }
                && DependentDomains.Primitive(declared) is { } primitive
                && DependentDomains.KindOf(primitive) is { } kind
                && DependentCarrierNames.Witness(kind) is not null)
            {
                _ = kinds.Add(kind);
            }
        }

        if(kinds.Count == 0)
        {
            return;
        }

        var carriers = new SortedDictionary<string, (DependentKind Kind, object Value)>(StringComparer.Ordinal);

        foreach(var lifted in interner.LiftedTypes)
        {
            if(DependentDomains.KindOfValue(lifted.Value) is { } kind
                && kinds.Contains(kind)
                && DependentCarrierNames.Carrier(lifted.Value) is { } name)
            {
                carriers[name] = (kind, lifted.Value);
                SlotAnchors.Declare(name);
            }
        }

        var writer = new CSharpWriter();

        foreach(var kind in kinds)
        {
            writer.WriteLine(
                $"public interface {DependentCarrierNames.Witness(kind)} {{ static abstract {DependentCarrierNames.WitnessType(kind)} Value {{ get; }} }}");
        }

        foreach(var (name, carrier) in carriers)
        {
            writer.WriteBlankLine();
            writer.WriteLine(
                $"public readonly struct {name} : {DependentCarrierNames.Witness(carrier.Kind)} "
                + $"{{ public static {DependentCarrierNames.WitnessType(carrier.Kind)} Value => {DependentCarrierNames.Literal(carrier.Value)}; }}");
        }

        files.Add(Path.Combine(outputDir, "__DependentValues.g.cs"), writer.ToString());
    }

    private IEnumerable<TypeParameter> DependentParameters()
    {
        foreach(var type in ((ProgramModelClass)programModel).TypesByFQN.Values)
        {
            if(type is IHasTypeParameters generic)
            {
                foreach(var parameter in generic.TypeParametersList)
                {
                    yield return parameter;
                }
            }

            if(type is MemberType { OwesDeclarations: false } memberType)
            {
                foreach(var method in memberType.MethodsList)
                {
                    foreach(var parameter in method.TypeParametersList)
                    {
                        yield return parameter;
                    }
                }
            }
        }
    }

    private void EmitMonomorphs(string outputDir, GeneratedFiles files, ConstraintClosureMap closures)
    {
        var writer = new CSharpWriter();

        if(!MonomorphEmitter.Emit(monomorphs, closures, variadicUses, writer, diagnostics, nestedWidths))
        {
            return;
        }

        files.Add(Path.Combine(outputDir, "__Variadics.g.cs"), writer.ToString(),
            [.. monomorphs.Select(monomorph => monomorph.Definition).Where(definition => definition.DeclaringType is null)]);
    }
}