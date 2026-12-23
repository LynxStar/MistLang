using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The member an object answers a value-routed slot with. A class and its base may each carry a slot of one name with
/// different values. C# reads the one its receiver's type declares, but a receiver closed with <c>unknown</c> is read by the
/// runtime binder, which looks from the object's own class up, so a slot takes a name of its own where a base carries the plain one.
/// </summary>
internal sealed partial class SlotRoutes
{
    private readonly Dictionary<(object?, string), int> derived = [];

    public static string Hidden(TypeParameter parameter)
    {
        if(!parameter.IsDependent)
        {
            return ClosingWitnesses.Name(parameter);
        }

        return current?.derived.TryGetValue((parameter.DeclaringType, parameter.Name), out var ordinal) == true ? $"__{parameter.Name}ǀ{ordinal}" : $"__{parameter.Name}";
    }

    private void KeepApart(IEnumerable<ClassType> classes)
    {
        foreach(var type in classes)
        {
            var carried = new HashSet<(object?, string)>();

            foreach(var slot in Chain(type).Reverse().SelectMany(ValueRouted).Where(slot => slot.IsDependent))
            {
                var ordinal = carried.Count(other => other.Item2 == slot.Name);

                if(carried.Add((slot.DeclaringType, slot.Name)) && ordinal > 0)
                {
                    derived[(slot.DeclaringType, slot.Name)] = Math.Max(ordinal, derived.GetValueOrDefault((slot.DeclaringType, slot.Name)));
                }
            }
        }
    }

    private static IEnumerable<ClassType> Chain(ClassType type)
    {
        for(var level = type; level is not null; level = (level.BaseType is ConstructedType constructed ? constructed.Definition : level.BaseType) as ClassType)
        {
            yield return level;
        }
    }
}