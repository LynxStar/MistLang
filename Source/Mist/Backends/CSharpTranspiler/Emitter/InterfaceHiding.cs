using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// Whether an abstract's member hides one an interface it reaches declares, which C# wants marked
/// <c>new</c>. Property hiding depends on the name alone. For methods, C# judges hiding by name,
/// arity and parameters as spelled, ignoring the return type,
/// so the parameters are compared by their C# spelling rather than by
/// <see cref="ProgramAnalysis.SlotSignatures"/>, which lets an abstract's own type parameter agree
/// with anything and would mark a member that hides nothing.
/// </summary>
internal static class InterfaceHiding
{
    public static bool Hides(Property property, AbstractType owner)
    {
        return AbstractInheritance.Reached(owner.BaseAbstractTypes, interner: null).Any(
            reached => reached.Definition.PropertiesList.Any(inherited => inherited.Name == property.Name));
    }

    public static bool Hides(Method method, AbstractType owner)
    {
        return AbstractInheritance.Reached(owner.BaseAbstractTypes, interner: null).Any(
            reached => reached.Definition.MethodsList.Any(inherited => SameMethodSignature(inherited, reached.Substitution, method, TypeSubstitution.Empty))
                || IteratorBoilerplateEmitter.InheritsUndeclared(reached.Definition, method));
    }

    public static bool SameMethodSignature(Method left, TypeSubstitution leftSubstitution, Method right, TypeSubstitution rightSubstitution)
    {
        return SameParameters(left, leftSubstitution, right, rightSubstitution, (first, second) =>
            first.Modifier.Direction == second.Modifier.Direction
            && TypeNameEmitter.EmitUnannotated(first.Type) == TypeNameEmitter.EmitUnannotated(second.Type));
    }

    /// <summary>
    /// Whether C# refuses to declare both methods on one type. It overloads on no nullable annotation at any depth, no
    /// tuple element name, and no difference between one kind of <c>ref</c> and another.
    /// </summary>
    public static bool SameOverload(Method left, TypeSubstitution leftSubstitution, Method right, TypeSubstitution rightSubstitution)
    {
        using var unannotated = TypeNameEmitter.Oblivious();

        return SameParameters(left, leftSubstitution, right, rightSubstitution, (first, second) =>
            first.Modifier.IsRef == second.Modifier.IsRef
            && TypeNameEmitter.EmitUnnamed(first.Type) == TypeNameEmitter.EmitUnnamed(second.Type));
    }

    private static bool SameParameters(Method left, TypeSubstitution leftSubstitution, Method right, TypeSubstitution rightSubstitution,
        Func<Parameter, Parameter, bool> same)
    {
        if(left.Name != right.Name || left.TypeParametersList.Count != right.TypeParametersList.Count)
        {
            return false;
        }

        var closing = leftSubstitution.Extend(TypeSubstitution.ForParameters(left.TypeParametersList, [.. right.TypeParametersList]));
        var leftParameters = ValuePack.Expand(left.ParametersList, closing, interner: null);
        var rightParameters = ValuePack.Expand(right.ParametersList, rightSubstitution, interner: null);

        return leftParameters.Count == rightParameters.Count && leftParameters.Zip(rightParameters).All(pair => same(pair.First, pair.Second));
    }
}