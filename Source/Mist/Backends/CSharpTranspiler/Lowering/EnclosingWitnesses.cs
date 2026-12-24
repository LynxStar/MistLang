using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Which type parameters a struct nested in their generic reads without naming them, so that its bare name, passed as
/// a type argument inside the generic, mentions them (runtime-dependent-values design, <em>Identity by value: a closing
/// as a type argument</em>). Such a parameter lends its witness where the argument fills a parameter whose storage starts
/// from the CLR zero, since the element's default needs the values (definite-assignment Requirement 4.1b). A lent witness
/// is stored in every struct declared inside the generic, and C# calls such a struct managed, so a parameter lends none
/// where one of those structs is stack allocated, reaches a parameter C# bounds by <c>unmanaged</c> or CLR code, which can
/// zero one and leave it no witness, or converts from a type that carries none.
/// </summary>
internal static class EnclosingWitnesses
{
    private sealed record Fill(TypeParameter Parameter, IMistType Argument, bool IsClr);

    public static HashSet<TypeParameter> Lent(
        SlotSensitivity sensitivity,
        IEnumerable<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> closings,
        IEnumerable<(Method Slot, Method Answer)> answers,
        IEnumerable<IMistType> stackAllocated)
    {
        var lent = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);

        if(!SlotRoutes.RoutesAny)
        {
            return lent;
        }

        var storing = sensitivity.Reaching(SlotSensitivity.Kind.Storage);
        storing.UnionWith(sensitivity.Reaching(SlotSensitivity.Kind.Static));
        var fills = closings.SelectMany(closing => closing.Definition.TypeParametersList.Zip(closing.Arguments, (parameter, argument) =>
            new Fill(parameter, argument, SlotSensitivity.IsClrGeneric(closing.Definition)))).ToList();
        var roots = fills.Where(fill => !fill.IsClr && storing.Contains(fill.Parameter)).SelectMany(fill => Of(fill.Argument)).ToHashSet<TypeParameter>(ReferenceEqualityComparer.Instance);

        if(roots.Count == 0)
        {
            return lent;
        }

        var links = answers.SelectMany(answer => answer.Slot.TypeParametersList.Zip(answer.Answer.TypeParametersList)).ToList();
        var flows = fills.SelectMany(fill => SlotSensitivity.Parameters(fill.Argument).Concat(Of(fill.Argument)).Select(source => (Target: fill.Parameter, Source: source)))
            .Concat(links.Select(link => (Target: link.First, Source: link.Second))).Concat(links.Select(link => (Target: link.Second, Source: link.First))).ToLookup(
                flow => flow.Target, flow => flow.Source, (IEqualityComparer<TypeParameter>)ReferenceEqualityComparer.Instance);
        var zeroing = Reached(fills.Where(fill => fill.IsClr || StampRepresentation.Fixed(fill.Parameter)).Select(fill => fill.Parameter)
            .Concat(stackAllocated.SelectMany(SlotSensitivity.Parameters)), flows);
        var unheld = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);

        foreach(var type in fills.Where(fill => zeroing.Contains(fill.Parameter)).Select(fill => fill.Argument).Concat(stackAllocated).Distinct(ReferenceEqualityComparer.Instance).Cast<IMistType>())
        {
            _ = StampRepresentation.Holds(type, held =>
            {
                unheld.UnionWith(Around(Defaultability.DeclarationOf(held)));
                return false;
            });
        }

        foreach(var root in roots)
        {
            var reached = Reached([root], flows);

            if(!reached.Overlaps(unheld) && !reached.Any(parameter => parameter.DeclaringType is MemberType owner && ConvertsUnheld(owner)))
            {
                lent.UnionWith(reached);
            }
        }

        return lent;
    }

    private static bool ConvertsUnheld(MemberType owner)
    {
        return owner.OperatorsList.Exists(op => !op.ParametersList.Exists(parameter => Holds(parameter, owner)))
            || owner.CastOperatorsList.Exists(cast => !Holds(cast.SourceParameter, owner))
            || owner.NestedTypes.OfType<MemberType>().Any(ConvertsUnheld);
    }

    private static bool Holds(Parameter operand, MemberType owner)
    {
        return OptionalUnion.InnerType(operand.Type) is null && OperatorMethods.IsDeclaring(operand.Type, owner);
    }

    private static HashSet<TypeParameter> Reached(IEnumerable<TypeParameter> roots, ILookup<TypeParameter, TypeParameter> flows)
    {
        var reached = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<TypeParameter>(roots);

        while(pending.TryPop(out var next))
        {
            foreach(var source in reached.Add(next) ? flows[next] : [])
            {
                pending.Push(source);
            }
        }

        return reached;
    }

    public static IEnumerable<TypeParameter> Of(IMistType type)
    {
        return SlotSensitivity.Bare(type).SelectMany(Read);
    }

    public static IEnumerable<TypeParameter> Read(StructType nested)
    {
        var around = TypeParameterReach.Around(nested.DeclaringType);
        return around.Count == 0 ? [] : around.Intersect(Mentioned(nested, new HashSet<IMistType>(ReferenceEqualityComparer.Instance)), ReferenceEqualityComparer.Instance).Cast<TypeParameter>();
    }

    private static IEnumerable<TypeParameter> Mentioned(StructType nested, HashSet<IMistType> seen)
    {
        if(!seen.Add(nested))
        {
            return [];
        }

        var layout = ValueStorage.Describe(nested);
        return layout.Fields.Select(field => field.Type).Concat(layout.BaseType is { } parent ? [parent] : []).SelectMany(type => SlotSensitivity.Parameters(type).Concat(SlotSensitivity.Bare(type).SelectMany(bare => Mentioned(bare, seen))));
    }

    public static IEnumerable<TypeParameter> Stored(IMistType type)
    {
        return SlotSensitivity.Bare(type).SelectMany(nested => TypeParameterReach.Around(nested.DeclaringType));
    }

    public static IEnumerable<TypeParameter> Around(MemberType? declaration)
    {
        return declaration is null ? [] : declaration.TypeParametersList.Concat(TypeParameterReach.Around(declaration.DeclaringType));
    }

    public static bool IsWithin(StructType nested, MemberType? emitting)
    {
        for(MistType? enclosing = emitting; enclosing is not null; enclosing = enclosing.DeclaringType)
        {
            if(ReferenceEquals(enclosing, nested.DeclaringType))
            {
                return true;
            }
        }

        return false;
    }
}