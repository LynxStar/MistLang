using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

/// <summary>
/// Detects IDisposable implementation on projected types by checking the resolved
/// interface lists of the type and its base classes, which must all be projected
/// first, and sets the drop flags on <see cref="ConcreteType"/>.
/// </summary>
internal static class DisposableDetector
{
    private const string DisposableFQN = "System.IDisposable";

    /// <summary>
    /// Checks whether the projected type implements IDisposable (via its resolved
    /// base abstract types) and sets <see cref="ConcreteType.HasDrop"/> and
    /// <see cref="ConcreteType.IsDisposableDrop"/> accordingly. A type that only inherits
    /// IDisposable keeps a public Drop() it declares or inherits.
    /// </summary>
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

    /// <summary>
    /// Determines whether the projected type implements System.IDisposable
    /// by checking the resolved base abstract types (interfaces).
    /// </summary>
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