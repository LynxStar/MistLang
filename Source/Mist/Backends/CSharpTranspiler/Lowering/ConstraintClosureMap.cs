using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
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

            map.Add(definition, new ConstructorWitness(closure.Signature, closure.Closed, selected?.ParametersList.ConvertAll(parameter => parameter.Type) ?? closure.Closed, selected,
                closure.Bounds, TypeSubstitution.ForReceiver(closure.TypeArgument as ConstructedType))
            {
                Parameters = [.. closure.Parameters],
            });
        }

        return map;
    }

    public IReadOnlyList<ConstructorWitness> For(MemberType type)
    {
        return byDefinition.TryGetValue(type, out var witnesses) ? witnesses.FindAll(witness => !witness.Parameters.TrueForAll(ClosingWitnesses.IsUnanswered)) : [];
    }

    /// <summary>
    /// The parameters whose constraint no C# interface can answer, because a type closing them has two constructors for
    /// one interface that some closing of the type makes the same (CS0695), as <c>Tw(X)</c> and <c>Tw(int)</c> are.
    /// </summary>
    public IEnumerable<TypeParameter> Unanswered()
    {
        return byDefinition.Values.SelectMany(witnesses => witnesses.SelectMany((left, i) => witnesses.Skip(i + 1)
            .Where(right => ConstructorConstraintInterfaces.InterfaceName(left.Signature) == ConstructorConstraintInterfaces.InterfaceName(right.Signature)
                && InheritedAbstracts.UnifyApart([.. left.Factory.Zip(right.Factory)]))
            .SelectMany(right => left.Parameters.Concat(right.Parameters))));
    }

    private void Add(MemberType definition, ConstructorWitness witness)
    {
        if(!byDefinition.TryGetValue(definition, out var witnesses))
        {
            witnesses = [];
            byDefinition[definition] = witnesses;
        }

        if(witnesses.Find(existing => SameFactory(existing, witness)
            && ConstructorConstraintInterfaces.InterfaceName(existing.Signature) == ConstructorConstraintInterfaces.InterfaceName(witness.Signature)) is { } same)
        {
            same.Parameters.AddRange(witness.Parameters);
        }
        else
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
internal sealed record ConstructorWitness(
    IReadOnlyList<IMistType> Signature, IReadOnlyList<IMistType> Closed, IReadOnlyList<IMistType> Declared, Constructor? Constructor = null,
    IReadOnlyList<IMistType>? Bounds = null, TypeSubstitution? Closing = null)
{
    public List<TypeParameter> Parameters { get; init; } = [];

    public IReadOnlyList<IMistType> Factory { get; } = [.. Signature.Select((type, i) =>
        !ConstructorConstraintInterfaces.IsOpen(type) ? AppliedSlotLifts.Erased(type) ?? Closed[i]
            : AppliedSlotLifts.Erased(type) is null || Bounds is null ? Declared[i]
            : AppliedSlotConstraints.Spelling(Declared[i], Closing ?? TypeSubstitution.Empty, Bounds[i], interner: null) ?? Declared[i])];
}