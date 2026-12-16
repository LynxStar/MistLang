using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    private static bool NeedsSpecialization(UnionType union)
    {
        if(TypeParameterReach.Carried(union).Count == 0)
        {
            return false;
        }

        return OptionalUnion.InnerType(union) is not { } inner
            || (inner is TypeParameter parameter && !HasKindConstraint(parameter))
            ;
    }

    private static List<(Method Method, IReadOnlyList<IMistType> Arguments)> AssociatedStorageCalls(
        ProgramModelClass model, HashSet<Method> requiredMethods)
    {
        var answers = requiredMethods.Any(SlotFillers.IsSlot)
            ? SourceTypes.Of(model).OfType<ConcreteType>().SelectMany(SlotFillers.Answers)
                .Where(pair => requiredMethods.Contains(pair.Slot)).Distinct().ToList()
            : [];
        requiredMethods.UnionWith(answers.Select(pair => pair.Filler));

        var calls = model.GenericCalls.All().Select(call => (
            Method: call.Method.SourceDeclaration is { } source
                && (source.DeclaringBlock?.DeclarationNode is not null || requiredMethods.Contains(source))
                ? source : call.Method,
            Arguments: call.TypeArguments));
        var related = answers.SelectMany(pair => new[] { (Method: pair.Slot, Other: pair.Filler), (Method: pair.Filler, Other: pair.Slot) })
            .ToLookup(pair => pair.Method, pair => pair.Other);
        return [.. calls.SelectMany(call => related.Contains(call.Method)
            ? DispatchTargets(call.Method, related).Select(method => (method, call.Arguments))
            : [call])];
    }

    private static IEnumerable<Method> DispatchTargets(Method method, ILookup<Method, Method> related)
    {
        var pending = new Stack<Method>();
        var visited = new HashSet<Method>();
        pending.Push(method);
        while(pending.TryPop(out var target))
        {
            if(!visited.Add(target))
            {
                continue;
            }

            yield return target;
            foreach(var other in related[target])
            {
                pending.Push(other);
            }
        }
    }

    private static bool NeedsAssociatedStorageSpecialization(Method method)
    {
        return NeedsClosedAssociatedStorage(method.ReturnType, method.Modifiers.IsRef)
            || method.ParametersList.Exists(parameter => NeedsClosedAssociatedStorage(parameter.Type, parameter.Modifier.IsRef));
    }

    private static bool NeedsClosedAssociatedStorage(IMistType type, bool isRef)
    {
        if(!isRef && OptionalUnion.InnerType(type) is AssociatedType slot && SlotLift.Erased(slot) is not null)
        {
            return false;
        }

        return HasOpenSlotOptional(type);
    }

    private static bool HasOpenSlotOptional(IMistType type)
    {
        // An interface bound alone cannot distinguish nullable struct storage from a nullable reference.
        return type switch
        {
            UnionType union => (OptionalUnion.InnerType(union) is AssociatedType slot && !HasKindConstraint(slot))
                || union.Constituents.Any(HasOpenSlotOptional),
            ConstructedType constructed => constructed.TypeArguments.Any(HasOpenSlotOptional)
                || (constructed.Enclosing is { } enclosing && HasOpenSlotOptional(enclosing)),
            ITupleType tuple => tuple.ElementTypes.Any(HasOpenSlotOptional),
            FunctionType function => function.ParameterTypes.Any(HasOpenSlotOptional) || HasOpenSlotOptional(function.ReturnType),
            RefinedType refined => HasOpenSlotOptional(refined.BaseType),
            TypeAlias { AliasedType: { } aliased } => HasOpenSlotOptional(aliased),
            _ => false,
        };
    }

    private static bool HasKindConstraint(TypeParameter parameter)
    {
        return parameter.ConstraintsList.Exists(constraint => constraint is KeywordConstraint
        {
            Kind: TypeParameterConstraintKind.Struct or TypeParameterConstraintKind.Class or TypeParameterConstraintKind.Stampable,
        });
    }
}