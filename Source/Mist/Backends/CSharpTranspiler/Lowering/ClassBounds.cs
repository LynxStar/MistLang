using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Which type parameters bounded by <c>class</c> C# has to see without that bound. A Mist enum satisfies <c>class</c>
/// and is stored as a struct, so a parameter some closing fills with one loses the C# keyword, and so does every
/// parameter that one is handed on to and every slot or answer paired with it, whose C# bounds have to agree.
/// </summary>
internal sealed class ClassBounds : IDisposable
{
    [ThreadStatic]
    private static ClassBounds? current;

    private readonly HashSet<TypeParameter> released;

    private ClassBounds(HashSet<TypeParameter> released)
    {
        this.released = released;
    }

    public static IDisposable Enter(ProgramModelClass model)
    {
        var closings = SlotSensitivity.Closings(model, SourceBodies.Of(model).Select(root => root.Root).ToList())
            .SelectMany(closing => closing.Definition.TypeParametersList.Zip(closing.Arguments));
        return Enter(Decide(closings, SlotRoutes.Answers(model, slot => slot.TypeParametersList.Count > 0)));
    }

    public static IDisposable Enter(IEnumerable<TypeParameter> parameters)
    {
        current = new ClassBounds(new HashSet<TypeParameter>(parameters, ReferenceEqualityComparer.Instance));
        return current;
    }

    public void Dispose()
    {
        current = null;
    }

    public static bool Holds(TypeParameter parameter)
    {
        return IsDeclared(parameter) && current?.released.Contains(TypeParameterReach.Written(parameter)) != true;
    }

    public static HashSet<TypeParameter> Decide(
        IEnumerable<(TypeParameter Parameter, IMistType Argument)> closings, IEnumerable<(Method Slot, Method Answer)> answers)
    {
        var fills = closings.Where(fill => IsDeclared(fill.Parameter) && !fill.Parameter.ClrDeclaresClass).ToList();
        var released = new HashSet<TypeParameter>(
            fills.Where(fill => EnumClosings.IsStoredInPlace(fill.Argument)).Select(fill => fill.Parameter), ReferenceEqualityComparer.Instance);

        if(released.Count == 0)
        {
            return released;
        }

        var paired = answers.SelectMany(answer => answer.Slot.TypeParametersList.Zip(answer.Answer.TypeParametersList)).ToList();
        var flows = fills.Select(fill => (Source: Filled(fill.Argument), Target: fill.Parameter))
            .Concat(paired.Select(pair => (Source: (IMistType)pair.First, Target: pair.Second)))
            .Concat(paired.Select(pair => (Source: (IMistType)pair.Second, Target: pair.First)))
            .ToList();
        var changed = true;

        while(changed)
        {
            changed = false;

            foreach(var (source, target) in flows)
            {
                changed |= source is TypeParameter parameter && released.Contains(TypeParameterReach.Written(parameter)) && released.Add(target);
            }
        }

        return released;
    }

    private static IMistType Filled(IMistType argument)
    {
        var present = ConversionRelation.Unrefined(argument);
        return OptionalUnion.InnerType(present) is { } inner ? ConversionRelation.Unrefined(inner) : present;
    }

    private static bool IsDeclared(TypeParameter parameter)
    {
        return parameter.ConstraintsList.Exists(constraint => constraint.Kind == TypeParameterConstraintKind.Class);
    }
}