using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal enum AbstractConversionKind
{
    Same,
    Fits,
    Counted,
    Ambiguous,
    NeedsExactClass,
}

internal sealed record AbstractClosing(ConstructedType Closing, ConstructedType Open);

internal sealed record AbstractConversion(AbstractConversionKind Kind, ConstructedType Target, IReadOnlyList<AbstractClosing> Closings, bool Exact);

internal static partial class ConversionClassifier
{
    /// <summary>
    /// A conversion whose target is a closing of an abstract with a dependent slot (runtime-dependent-values
    /// Requirement 11). A value held as such a closing holds exactly one of its object's closings of the
    /// abstract, so the source's closings are listed through its bases, and a closing whose slot is a literal
    /// is set aside where the target's literal differs or the target's refinement, or the type of the variable
    /// its capture names, refuses it. A source whose exact class is known, a <c>new</c>, a struct or a sealed
    /// class, converts where one closing may fit, and more than one is ambiguous unless a slot is a capture,
    /// whose kept refinement only Stage 5 sees, so it counts them. Any other class may have a subclass with
    /// closings its type does not show, so it converts only to a slot that names one value; a capture is again
    /// Stage 5's, since its kept refinement may hold one value. A value held as a closing of the same abstract
    /// is Stage 5's to prove and to judge for widening. Null where the target is not such a closing or the
    /// source is not a class, a struct or an abstract reaching it.
    /// </summary>
    public static AbstractConversion? IntoAbstract(IMistType from, IMistType to, bool created)
    {
        if(Normalize(SlotReads.Receiving(to)) is not ConstructedType { Definition: AbstractType definition } target
            || target.TypeArguments.Count != definition.TypeParametersList.Count
            || !definition.TypeParametersList.Exists(parameter => parameter is { IsDependent: true, IsPack: false }))
        {
            return null;
        }

        var source = Normalize(SlotReads.Receiving(from));
        var declaring = source is ConstructedType constructed ? constructed.Definition : source;

        if(Same(declaring, definition))
        {
            return source is ConstructedType held ? new AbstractConversion(AbstractConversionKind.Same, target, [new AbstractClosing(held, held)], Exact: false) : null;
        }

        if(declaring is not (ClassType or StructType or AbstractType) || declaring is not MemberType member)
        {
            return null;
        }

        var substitution = source is ConstructedType closed ? TypeSubstitution.ForReceiver(closed) : TypeSubstitution.Empty;
        var reached = Reached(member, definition)
            .Select(open => new AbstractClosing((ConstructedType)substitution.Apply(open, interner: null), open))
            .DistinctBy(each => each.Closing.FullyQualifiedName, StringComparer.Ordinal)
            .ToList();

        if(reached.Count == 0)
        {
            return null;
        }

        var exact = created || declaring is StructType || declaring is ClassType { Modifiers.IsSealed: true };
        var fitting = reached.Where(each => MayFit(each.Closing, target, definition)).ToList();
        var slots = definition.TypeParametersList.Where(parameter => parameter is { IsDependent: true, IsPack: false }).Select(parameter => target.TypeArguments[parameter.Ordinal]).ToList();
        var counted = slots.Exists(slot => slot is CapturedValue);

        if(fitting.Count > 0 && slots.Exists(slot => slot is UnknownType or UnknownValueType))
        {
            if(!exact)
            {
                return new AbstractConversion(AbstractConversionKind.NeedsExactClass, target, fitting, exact);
            }

            if(fitting.Count > 1 && !counted)
            {
                return new AbstractConversion(AbstractConversionKind.Ambiguous, target, fitting, exact);
            }
        }

        return new AbstractConversion(counted ? AbstractConversionKind.Counted : AbstractConversionKind.Fits, target, fitting, exact);
    }

    public static IReadOnlyList<ConstructedType> ClosingsOf(MemberType type, AbstractType definition)
    {
        return Reached(type, definition);
    }

    private static List<ConstructedType> Reached(MemberType type, AbstractType definition)
    {
        var found = new List<ConstructedType>();
        var visited = new HashSet<string>(StringComparer.Ordinal);

        void walk(IMistType from)
        {
            foreach(var wider in ConversionRelation.Bases(from))
            {
                var plain = Normalize(wider);

                if(plain is ConstructedType closing && Same(closing.Definition, definition))
                {
                    found.Add(closing);
                }
                else if(visited.Add(plain.FullyQualifiedName))
                {
                    walk(plain);
                }
            }
        }

        walk(type);
        return found;
    }

    private static bool MayFit(ConstructedType closing, ConstructedType target, AbstractType definition)
    {
        foreach(var parameter in definition.TypeParametersList)
        {
            var (argument, slot) = (closing.TypeArguments[parameter.Ordinal], target.TypeArguments[parameter.Ordinal]);

            if(parameter is not { IsDependent: true, IsPack: false })
            {
                if(!Same(argument, slot) && slot is not UnknownType && !AgreesUpToUnknownValues(argument, slot) && !AgreesUpToProof(argument, slot))
                {
                    return false;
                }

                continue;
            }

            if(argument is not LiftedType lifted || SlotReads.Constant(lifted) is not { } constant)
            {
                continue;
            }

            var refused = slot switch
            {
                LiftedType other => SlotReads.Constant(other) != constant,
                RefinementArgument or CapturedValue => SlotReads.Refinement(FactState.Empty, slot) is { } admitted
                    && (constant < long.MinValue || constant > long.MaxValue || !admitted.Contains((long)constant)),
                _ => false,
            };

            if(refused)
            {
                return false;
            }
        }

        return true;
    }
}