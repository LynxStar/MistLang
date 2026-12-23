using Mist.ProgramAnalysis;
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

    public static void Apply(ConcreteType concreteType)
    {
        if(ImplementsIDisposable(concreteType))
        {
            concreteType.HasDrop = true;
            concreteType.IsDisposableDrop = true;
        }
        else if(OwnedTypes.Declarations(concreteType).Any(ImplementsIDisposable))
        {
            concreteType.HasDrop = true;
            concreteType.Owe(MemberParts.DropKind);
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
        foreach(var baseAbstract in concreteType.BaseAbstractTypes)
        {
            if(baseAbstract.FullyQualifiedName == DisposableFQN)
            {
                return true;
            }
        }

        return false;
    }
}