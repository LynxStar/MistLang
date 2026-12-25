using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

/// <summary>
/// The interface lists of a type and its base classes must all be projected first. A type that only
/// inherits IDisposable keeps a public Drop() it declares or inherits.
/// </summary>
internal static class DisposableDetector
{
    private const string DisposableFQN = "System.IDisposable";

    public static void Apply(ConcreteType concreteType, bool defer = false)
    {
        if(concreteType.Assembly.HasMistSource || concreteType.HasDrop || !ImplementsIDisposable(concreteType))
        {
            return;
        }

        concreteType.HasDrop = true;
        if(defer)
        {
            concreteType.Owe(MemberParts.DropKind);
        }
        else
        {
            concreteType.IsDisposableDrop = DropsByDisposing(concreteType);
        }
    }

    public static bool DropsByDisposing(ConcreteType concreteType)
    {
        return !OwnedTypes.Declarations(concreteType).Any(DeclaresDrop);
    }

    private static bool DeclaresDrop(ConcreteType concreteType)
    {
        return !concreteType.Assembly.HasMistSource && concreteType.MethodsList.Exists(method => OwnedTypes.IsDrop(method)
            && method.Modifiers.Accessibility == Accessibility.Public);
    }

    private static bool ImplementsIDisposable(ConcreteType concreteType)
    {
        var pending = new Stack<IMistType>();
        var visited = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);
        pending.Push(concreteType);

        while(pending.TryPop(out var type))
        {
            if(!visited.Add(type))
            {
                continue;
            }

            if(type.FullyQualifiedName == DisposableFQN)
            {
                return true;
            }

            if(type is ConstructedType constructed)
            {
                pending.Push(constructed.Definition);
            }

            if(type is ConcreteType { BaseType: { } baseType })
            {
                pending.Push(baseType);
            }

            if(type is MemberType member)
            {
                foreach(var contract in member.BaseAbstractTypes)
                {
                    pending.Push(contract);
                }
            }
        }

        return false;
    }
}