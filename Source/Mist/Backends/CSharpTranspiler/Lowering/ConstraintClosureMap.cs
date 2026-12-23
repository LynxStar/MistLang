using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Which parameterized constructor constraints each declaration must satisfy, so a type can be
/// emitted carrying the interfaces and factories its uses demand.
/// <para>
/// Keyed on the DEFINITION rather than the closure. <c>Box of Widget</c> and <c>Box of Box of
/// Widget</c> both close through the one declaration of <c>Box</c>, whose own factory is written in
/// terms of its open parameter, so both are satisfied by a single append. That is also why no
/// instantiation-depth guard is needed here: the interface goes on a declaration, and there are
/// finitely many of those however many closures reach them.
/// </para>
/// </summary>
internal sealed class ConstraintClosureMap
{
    private readonly Dictionary<MemberType, List<ConstructorWitness>> byDefinition = [];

    public static ConstraintClosureMap Build(ProgramModel.Model.ProgramModel model, DiagnosticBag diagnostics)
    {
        var map = new ConstraintClosureMap();

        foreach(var closure in model.ConstructorConstraintClosures.Closures.Concat(SlotConstructorClosures.Of(model)))
        {
            var definition = Definition(closure.TypeArgument);

            if(definition is null || !definition.Assembly.HasMistSource)
            {
                diagnostics.ReportAtNodeTyped(
                    BackendDiagnostics.ForeignConstructorConstraintClosure,
                    closure.Node,
                    null,
                    DiagnosticSnapshot.Type(closure.TypeArgument),
                    new SequenceValue(SlotKind.Type, [.. closure.Closed.Select(DiagnosticSnapshot.Type)]));

                continue;
            }

            var selected = definition is ConcreteType concrete
                ? ConstructorConstraintSelection.Find(concrete, TypeSubstitution.ForReceiver(closure.TypeArgument as ConstructedType), closure.Closed, interner: null)
                : null;
            if(AsyncConstruction.Applies(selected))
            {
                AsyncMemberPosition.Refuse(closure.Node, "a synchronous constructor constraint", diagnostics);
                continue;
            }

            if(ConstructorConstraintInterfaces.IsConfined(closure.Signature))
            {
                continue;
            }

            map.Add(definition, new ConstructorWitness(closure.Signature, closure.Closed, selected?.ParametersList.ConvertAll(parameter => parameter.Type) ?? closure.Closed, selected));
        }

        return map;
    }

    public IReadOnlyList<ConstructorWitness> For(MemberType type)
    {
        return byDefinition.TryGetValue(type, out var witnesses) ? witnesses : [];
    }

    private void Add(MemberType definition, ConstructorWitness witness)
    {
        if(!byDefinition.TryGetValue(definition, out var witnesses))
        {
            witnesses = [];
            byDefinition[definition] = witnesses;
        }

        if(!witnesses.Any(existing => SameFactory(existing, witness)
            && ConstructorConstraintInterfaces.InterfaceName(existing.Signature) == ConstructorConstraintInterfaces.InterfaceName(witness.Signature)))
        {
            witnesses.Add(witness);
        }
    }

    public static bool Same(IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right)
    {
        return left.Count == right.Count
            && !left.Where((type, i) => type.FullyQualifiedName != right[i].FullyQualifiedName).Any();
    }

    public static bool SameFactory(ConstructorWitness left, ConstructorWitness right)
    {
        return left.Factory.Count == right.Factory.Count
            && left.Factory.Zip(right.Factory).All(pair => pair.First.FullyQualifiedName == pair.Second.FullyQualifiedName
                || TypeIdentity.DiffersAtMostInTupleNames(pair.First, pair.Second));
    }

    private static MemberType? Definition(IMistType typeArgument)
    {
        return typeArgument switch
        {
            ConstructedType constructed => constructed.Definition as MemberType,
            MemberType member => member,
            _ => null,
        };
    }
}

/// <param name="Signature">The declaration's, which names the interface.</param>
/// <param name="Closed">The same signature as a closing use fills it.</param>
internal sealed record ConstructorWitness(IReadOnlyList<IMistType> Signature, IReadOnlyList<IMistType> Closed, IReadOnlyList<IMistType> Declared, Constructor? Constructor = null)
{
    public IReadOnlyList<IMistType> Factory { get; } = [.. Signature.Select((type, i) =>
        AppliedSlotLifts.Erased(type) is { } bound ? View(Declared[i], SlotLift.Definition(bound))
            : ConstructorConstraintInterfaces.IsOpen(type) ? Declared[i] : Closed[i])];

    private static IMistType View(IMistType declared, IMistType bound)
    {
        var seen = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);
        var pending = new Queue<IMistType>([declared]);

        while(pending.TryDequeue(out var type))
        {
            if(ReferenceEquals(SlotLift.Definition(type), bound))
            {
                return type;
            }

            foreach(var wider in seen.Add(SlotLift.Definition(type)) ? ConversionRelation.Bases(type) : [])
            {
                pending.Enqueue(wider);
            }
        }

        return declared;
    }
}