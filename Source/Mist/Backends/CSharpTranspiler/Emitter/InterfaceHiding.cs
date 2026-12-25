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
        if(left.Name != right.Name || left.TypeParametersList.Count != right.TypeParametersList.Count)
        {
            return false;
        }

        var closing = Closing(left, leftSubstitution, right);
        var leftParameters = ValuePack.Expand(left.ParametersList, closing, interner: null);
        var rightParameters = ValuePack.Expand(right.ParametersList, rightSubstitution, interner: null);

        return leftParameters.Count == rightParameters.Count && leftParameters.Zip(rightParameters).All(pair =>
            pair.First.Modifier.Direction == pair.Second.Modifier.Direction
            && TypeNameEmitter.EmitUnannotated(pair.First.Type) == TypeNameEmitter.EmitUnannotated(pair.Second.Type));
    }

    /// <summary>
    /// Whether C# refuses to declare both methods on one type, read from the names and parameters they are emitted with.
    /// </summary>
    public static bool SameOverload(Method left, TypeSubstitution leftSubstitution, Method right, TypeSubstitution rightSubstitution)
    {
        return left.Name == right.Name && left.TypeParametersList.Count == right.TypeParametersList.Count
            && OverloadNames.Spelled(left) == OverloadNames.Spelled(right)
            && signature(left, Closing(left, leftSubstitution, right)).SequenceEqual(signature(right, rightSubstitution), StringComparer.Ordinal);

        static IReadOnlyList<string> signature(Method method, TypeSubstitution substitution)
        {
            using var closed = TypeNameEmitter.Substituting(substitution);
            return ParameterEmitter.Signature(method);
        }
    }

    private static TypeSubstitution Closing(Method left, TypeSubstitution substitution, Method right)
    {
        return substitution.Extend(TypeSubstitution.ForParameters(left.TypeParametersList, [.. right.TypeParametersList]));
    }
}