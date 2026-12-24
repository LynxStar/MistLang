using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class ClosingWitnesses
{
    /// <summary>
    /// The parameters of copied methods that take a witness like a shared generic's, because a nested type of a value-routed
    /// type fills them and the copy reads that type's slot nowhere else. A bare nested type does not say whose slot it reads,
    /// so a body that writes one type over both the parameter and its own slot takes none, nor does a method it answers, nor
    /// one in <paramref name="divided"/>, which would read one parameter's value for another (<see cref="DividedSlots"/>).
    /// </summary>
    internal static HashSet<TypeParameter> Handed(
        IReadOnlyList<(TypeParameter Parameter, IReadOnlyList<IMistType> Nested)> copied, IReadOnlyList<(Method Slot, Method Answer)> answers,
        IReadOnlySet<Method> divided)
    {
        var handed = new HashSet<TypeParameter>(copied.Select(fill => fill.Parameter), ReferenceEqualityComparer.Instance);
        handed.ExceptWith(copied.Where(fill => fill.Parameter is not { IsPack: false, DeclaringMethod: Method and not (Operator or CastOperator) }
            || divided.Contains(fill.Parameter.DeclaringMethod) || ConfusesSlots(fill.Parameter, fill.Nested)).Select(fill => fill.Parameter).ToList());
        var filled = copied.Select(fill => fill.Parameter).ToHashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        var changed = true;

        while(changed)
        {
            changed = false;

            foreach(var (slot, answer) in answers)
            {
                foreach(var (asked, answering) in slot.TypeParametersList.Zip(answer.TypeParametersList))
                {
                    changed |= filled.Contains(asked) && !handed.Contains(asked) && handed.Remove(answering);
                    changed |= filled.Contains(answering) && !handed.Contains(answering) && handed.Remove(asked);
                }
            }
        }

        return handed;
    }

    private static bool ConfusesSlots(TypeParameter parameter, IReadOnlyList<IMistType> nested)
    {
        var method = parameter.DeclaringMethod!;
        var own = SlotRoutes.ValueRouted(method.DeclaringType);
        var shared = nested.SelectMany(SlotRoutes.ValueRouted).Where(own.Contains).ToHashSet<TypeParameter>(ReferenceEqualityComparer.Instance);

        return shared.Count > 0 && method.Body is { } body && BodyWalker.DescendantsAndSelf(body)
            .SelectMany(node => node is TypeReferenceExpression reference ? [reference.ReferencedType] : NestedUnionDependencies.NamedTypes(node))
            .Any(written => SlotSensitivity.Reached(written).ToList() is var reached && reached.Contains(parameter) && reached.Exists(shared.Contains));
    }
}