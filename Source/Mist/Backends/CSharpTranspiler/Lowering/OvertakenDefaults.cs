using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The defaults a class reaches beside others of the same name while a class deriving from it answers the slot itself. A call
/// by name reaches such a default through a cast to its closing, where C# would run the deriving class's answer, but class
/// inheritance overrides nothing (class-inheritance 6.1). The interface keeps the default's body under a name no class
/// implements (<see cref="AbstractDispatch.DefaultName"/>), and the call names that.
/// </summary>
internal static class OvertakenDefaults
{
    [ThreadStatic]
    private static HashSet<Method>? overtaken;

    public static IDisposable Enter(ProgramModelClass model)
    {
        var enclosing = overtaken;
        overtaken = new(SourceTypes.Of(model).OfType<ClassType>().SelectMany(OvertakenBy), ReferenceEqualityComparer.Instance);
        return new OvertakenScope(enclosing);
    }

    public static bool Keeps(Method method)
    {
        return overtaken?.Contains(method.SourceDeclaration ?? method) == true && !AbstractDispatch.Dispatched(method) && !SlotOptionals.Closes(method)
            && !ConstructionLowering.TracksReturn(method) && !ConstructionLowering.TracksRefReturn(method) && !ConstructionLowering.TracksParameters(method);
    }

    public static string? Name(IMistType? receiver, object? selected, IMistType closing)
    {
        return receiver is not null && selected is Method method && Keeps(method)
            && DefaultSlots.ConcreteReceiver(receiver) is ClassType or ConstructedType { Definition: ClassType }
            && QualifiedAnswers.At(DefaultSlots.ConcreteReceiver(receiver), closing, method) is { Qualified: false, Mapping: null }
            && !BodyEmitter.NeedsClosedConstruction(method, TypeSubstitution.ForReceiver(closing as ConstructedType))
            ? AbstractDispatch.DefaultName(method) : null;
    }

    public static IMistType? AccessorOwner(Method method, IMistType? closing)
    {
        return closing is null || Name(BodyEmitter.ImplicitReceiver, method, closing) is null ? null : BodyEmitter.ImplicitReceiver;
    }

    private static IEnumerable<Method> OvertakenBy(ClassType type)
    {
        var answered = type.MethodsList.Select(method => method.Name)
            .Concat(type.ConformancesList.SelectMany(conformance => conformance.Mappings).Select(mapping => mapping.TargetName)).ToHashSet(StringComparer.Ordinal);

        return type.BaseType is not { } inherited || answered.Count == 0 ? [] : QualifiedAnswers.Reached(inherited)
            .SelectMany(reached => reached.Abstract.MethodsList)
            .Where(slot => slot is { Body: not null, Modifiers.IsStatic: false } && answered.Contains(slot.Name))
            .GroupBy(slot => slot.Name, StringComparer.Ordinal).Where(named => named.Skip(1).Any()).SelectMany(named => named);
    }

    private sealed class OvertakenScope(HashSet<Method>? enclosing) : IDisposable
    {
        public void Dispose()
        {
            overtaken = enclosing;
        }
    }
}