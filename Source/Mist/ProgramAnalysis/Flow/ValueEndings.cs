using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal static class ValueEndings
{
    public static bool IsOwned(IMistType type, CloneDerivation clones)
    {
        var value = OwnedTypes.Unwrapped(type);
        return OptionalUnion.InnerType(value) is { } payload ? OwesRelease(payload)
            : !TaskResult.Awaits(value) && (OwnedTypes.DisciplineOf(value) != SubstructuralDiscipline.None || OwnedTypes.IsOwnedValue(value, clones));
    }

    public static bool OwesRelease(IMistType type)
    {
        return OwnedTypes.DisciplineOf(type) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Relevant;
    }

    public static bool IsRelevant(IMistType type)
    {
        return OwnedTypes.DisciplineOf(type) == SubstructuralDiscipline.Relevant;
    }

    public static bool Releases(IMistType type)
    {
        var value = OwnedTypes.Unwrapped(type);
        return OptionalUnion.InnerType(value) is { } payload ? Releases(payload) : TaskResult.IsTask(value) || OwesRelease(value);
    }

    public static bool EndsInstallation(IMistType type, Func<ConcreteType, bool>? synthesizes)
    {
        return OptionalUnion.InnerType(OwnedTypes.Unwrapped(type)) is { } payload
            ? EndsInstallation(payload, synthesizes)
            : Action(type, synthesizes) is not null;
    }

    public static ValueEnding? Action(IMistType type, Func<ConcreteType, bool>? synthesizes, CloneDerivation? clones = null)
    {
        var value = OwnedTypes.Unwrapped(type);
        if(value is IQualifiedType { Ownership: OwnershipKind.Owned } owned)
        {
            return Action(owned.ReferentType, synthesizes, clones);
        }

        if(OptionalUnion.InnerType(value) is { } payload)
        {
            return new ValueEnding.Present(payload);
        }

        if(value is UnionType union)
        {
            return new ValueEnding.Alternatives([.. union.Constituents.Where(Releases)]);
        }

        if(ResultTypes.Of(value) is { } resultType)
        {
            return new ValueEnding.ResultPayload(Releases(resultType.Success) ? resultType.Success : null,
                Releases(resultType.Error) ? resultType.Error : null);
        }

        if(TaskResult.Of(value) is { } awaited)
        {
            return new ValueEnding.Await(awaited, Releases(awaited));
        }

        if(FlowContent.DropOf(value) is { } drop)
        {
            var result = ResultOf(value, drop);
            return new ValueEnding.Call(drop, result, Releases(result), Recurs(value, result));
        }

        if(clones is not null && OwnedTypes.DroppableArrayElement(value, clones) is { } item)
        {
            return new ValueEnding.Elements(null, item);
        }

        if(PurityJudge.DefinitionOf(value) is not ConcreteType declared || synthesizes?.Invoke(declared) != true)
        {
            return null;
        }


        return declared.IsTargetStored ? Collection(value) : new ValueEnding.Storage(declared);
    }

    public static ValueEnding.Elements? Collection(IMistType receiver)
    {
        var (type, reached, _) = ConformanceAnalyzer.ReceiverChain(OwnedTypes.Unwrapped(receiver)).FirstOrDefault(link => link.Type.IsTargetStored);
        return type is not ClassType { ProjectionMode: OwnershipKind.Borrowed or OwnershipKind.ReadonlyRef or OwnershipKind.Frozen }
            && reached is ConstructedType { TypeArguments: [var element] } && BorrowedElements.Lease(element) is null
            && Releases(element) && type.PropertiesList.Find(property => property.Name == "Count" && property.Getter is not null) is { } count
            ? new ValueEnding.Elements(count, element) : null;
    }

    public static ElementChange? Change(Method method, bool setter)
    {
        if(method.DeclaringType is not ConcreteType { IsTargetStored: true } owner)
        {
            return null;
        }

        return (method.Name, method.ParametersList.Count) switch
        {
            (_, 2) when setter => new ElementChange.Replace(),
            ("RemoveAt", 1) => new ElementChange.Replace(),
            ("Clear", 0) => new ElementChange.Empty(),
            ("Add", 1) => new ElementChange.Accept(0),
            ("Insert", 2) => new ElementChange.Accept(1),
            ("Remove", 1) when owner.MethodsList.Find(m => m.Name == "IndexOf") is { } search
                && owner.MethodsList.Find(m => m.Name == "RemoveAt") is { } at => new ElementChange.Remove(search, at),
            _ => null,
        };
    }

    public static IEnumerable<ConcreteType> CollectionSubtypes(IMistType type, CloneDerivation clones)
    {
        if(PurityJudge.DefinitionOf(type) is ConcreteType owner && Collection(type) is not null)
        {
            foreach(var child in clones.SubclassesOf(owner).Where(child => child.TypeParametersList.Count == 0))
            {
                if(child.BaseType is { } reached && Defaultability.ClosingComparer.Equals(reached, type))
                {
                    yield return child;
                }
            }
        }
    }

    private static IMistType ResultOf(IMistType receiver, Method drop)
    {
        return TypeSubstitution.ForReceiver(receiver as ConstructedType).Apply(drop.ReturnType, interner: null);
    }

    private static bool Recurs(IMistType start, IMistType result)
    {
        var seen = new HashSet<IMistType>(Defaultability.ClosingComparer);
        var pending = new Stack<IMistType>();
        pending.Push(result);
        while(pending.TryPop(out var type))
        {
            var next = OwnedTypes.Unwrapped(type);
            if(!Releases(next) || !seen.Add(next))
            {
                continue;
            }

            if(Defaultability.ClosingComparer.Equals(next, start))
            {
                return true;
            }

            if(next is IQualifiedType owned)
            {
                pending.Push(owned.ReferentType);
            }
            else if(next is UnionType union)
            {
                foreach(var part in union.Constituents)
                {
                    pending.Push(part);
                }
            }
            else if(ResultTypes.Of(next) is { } cases)
            {
                pending.Push(cases.Success);
                pending.Push(cases.Error);
            }
            else if(TaskResult.Of(next) is { } awaited)
            {
                pending.Push(awaited);
            }
            else if(FlowContent.DropOf(next) is { } drop)
            {
                pending.Push(ResultOf(next, drop));
            }
        }

        return false;
    }
}