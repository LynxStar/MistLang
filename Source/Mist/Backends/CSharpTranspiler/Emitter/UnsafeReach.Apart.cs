using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed partial class UnsafeReach
{
    /// <summary>
    /// Entered for a newtype declared inside a generic over another closing of that generic, where each closing is a C#
    /// class of its own (<see cref="UnionSpecialization"/>): being nested in one of them opens no private method of the other.
    /// The storage it reaches is emitted for the assembly instead, since C# holds no accessor's reference across an await.
    /// </summary>
    public static UnsafeReach? EnterApart(MemberType type, DiagnosticBag diagnostics)
    {
        if(current is not null || type is not ConcreteType { DeclaringType: not null, Scope.Parent: CloneScope { Enclosing: { } source } } clone)
        {
            return null;
        }

        var itself = Itself(clone);
        var reach = new UnsafeReach(clone, itself, itself, "Apart", diagnostics, isApart: true);

        if(!Enclosers(clone).Any(encloser => reach.IsApart(encloser, source)))
        {
            return null;
        }

        current = reach;
        return reach;
    }

    private bool Reaches(Method method, IMistType receiverType)
    {
        return (absorbs || method.DeclaringType is not { } declaring || !method.Modifiers.IsStatic
                || method.Modifiers.Accessibility is not (Accessibility.Private or Accessibility.Protected) || !IsApart(declaring, receiverType))
            && Reaches(method.Modifiers.Accessibility, method.Modifiers.IsStatic, method.DeclaringType, receiverType);
    }

    private bool IsApart(MemberType declaring, IMistType receiverType)
    {
        var reached = SpecializationOf(declaring, receiverType, result);

        return reached.Length > 0 && Enclosers(home).All(encloser => SpecializationOf(declaring, Itself(encloser)) != reached);
    }

    private static string SpecializationOf(MemberType declaring, params IMistType[] starts)
    {
        return UnionSpecialization.SpecializationPath(TypeNameEmitter.Closed(ClosedOwner(declaring, starts)) as ConstructedType);
    }

    private static IEnumerable<MemberType> Enclosers(MemberType type)
    {
        for(var encloser = type.DeclaringType as MemberType; encloser is not null; encloser = encloser.DeclaringType as MemberType)
        {
            yield return encloser;
        }
    }

    private static IMistType Itself(MemberType type)
    {
        var enclosing = type.DeclaringType is MemberType declaring ? Itself(declaring) as ConstructedType : null;
        return type.TypeParametersList.Count == 0 && enclosing is null ? type : new ConstructedType(type, type.TypeParametersList, enclosing);
    }
}