using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    private readonly HashSet<MemberType> bounds = [];

    public static bool IsBound(MemberType? contract)
    {
        return contract is not null && active?.bounds.Contains(contract) == true;
    }

    /// <summary>
    /// The generic methods and types the program closes with a type C# spells <c>dynamic</c> at a parameter constrained to a
    /// type. C# admits <c>dynamic</c> only where <c>object</c> meets the constraint, while a copy states no constraint. What
    /// reaches the copy is cast to its bound, which only an object made by a copy of its own class meets, so that class is
    /// asked for too. A copy can close another generic so, and a finished plan is what knows its copies, so one that lacks a
    /// declaration is made again with it.
    /// </summary>
    private bool AddRefused(ProgramModelClass model, HashSet<Method> refusedMethods, HashSet<MemberType> refusedTypes)
    {
        if(!model.TypeInterner.ConstructedTypes.Any(TypeParameterOccurrences.BearsUnknown))
        {
            return false;
        }

        var before = refusedMethods.Count + refusedTypes.Count;
        List<TypeSubstitution> closings = [TypeSubstitution.Empty, .. ClosedWithUnknown()];

        foreach(var call in Calls(model, [.. methods.Keys]).Where(call => IsCopiable(call.Method)))
        {
            List<TypeParameter> parameters = [.. call.BlockArguments.Count > 0 ? call.Method.DeclaringBlock!.TypeParametersList : [], .. call.Method.TypeParametersList];
            foreach(var (argument, bound) in closings.SelectMany(closing => Refused(parameters, [.. call.BlockArguments, .. call.Arguments], closing)))
            {
                _ = refusedMethods.Add(call.Method);
                Require(argument, refusedTypes);
                bounds.UnionWith(AbstractInheritance.Reached([bound], interner: null).Select(each => each.Definition));
            }
        }

        foreach(var named in SourceBodies.Of(model).SelectMany(root => BodyWalker.DescendantsAndSelf(root.Root)).Select(NamedByCopy).OfType<IMistType>().Select(BodyEmitter.Unaliased).OfType<ConstructedType>())
        {
            foreach(var (argument, bound) in closings.SelectMany(closing => Refused(named.Definition is MemberType definition ? definition.TypeParametersList : [], named.TypeArguments, closing)))
            {
                Require(named, refusedTypes);
                Require(argument, refusedTypes);
                bounds.UnionWith(AbstractInheritance.Reached([bound], interner: null).Select(each => each.Definition));
            }
        }

        return refusedMethods.Count + refusedTypes.Count > before;
    }

    private IEnumerable<TypeSubstitution> ClosedWithUnknown()
    {
        return types.Values.SelectMany(instances => instances).Where(TypeParameterOccurrences.BearsUnknown).Select(TypeSubstitution.ForReceiver)
            .Concat(methods.SelectMany(entry => entry.Value.SelectMany(arguments => Receivers(entry.Key)
                .Where(receiver => arguments.Any(TypeParameterOccurrences.BearsUnknown) || (receiver is not null && TypeParameterOccurrences.BearsUnknown(receiver)))
                .Select(receiver => (receiver is null ? TypeSubstitution.Empty : TypeSubstitution.ForReceiver(receiver)).Extend(TypeSubstitution.ForParameters(blocks.ParametersOf(entry.Key), arguments))))));
    }

    private IEnumerable<ConstructedType?> Receivers(Method method)
    {
        if(method.DeclaringType is MemberType declaring && types.TryGetValue(declaring, out var instances))
        {
            return instances;
        }

        return [null];
    }

    private static bool IsCopiable(Method method)
    {
        return method is { Modifiers.IsIntrinsic: false, DeclarationNode: not null } && (method.DeclaringType is { Assembly.Kind: not MistAssemblyKind.Ambient } || method.DeclaringBlock is not null);
    }

    private static void Require(IMistType closed, HashSet<MemberType> requested)
    {
        if(closed is ConstructedType { Definition: ConcreteType { Assembly.Kind: not MistAssemblyKind.Ambient } definition })
        {
            _ = requested.Add(definition);
        }
    }

    private static IEnumerable<(IMistType Argument, IMistType Bound)> Refused(IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType> arguments, TypeSubstitution closing)
    {
        if(!parameters.Any(parameter => parameter.ConstraintsList.Exists(constraint => constraint is TypeConstraint)))
        {
            return [];
        }

        var closed = arguments.Select(argument => closing.Apply(argument, interner: null)).ToList();
        var substitution = TypeSubstitution.ForParameters(parameters, closed);

        return parameters.Zip(closed).Where(pair => TypeParameterOccurrences.BearsUnknown(pair.Second) && DynamicOperands.Spells(pair.Second))
            .SelectMany(pair => pair.First.ConstraintsList.OfType<TypeConstraint>()
                .Select(constraint => (Argument: pair.Second, Bound: substitution.Apply(constraint.ConstraintType, interner: null), IsParameter: constraint.ConstraintType is TypeParameter)))
            .Where(entry => entry.Bound is not UnknownType && !(entry.IsParameter && DynamicOperands.Spells(entry.Bound)))
            .Select(entry => (entry.Argument, entry.Bound));
    }
}