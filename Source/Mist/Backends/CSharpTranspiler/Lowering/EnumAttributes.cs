using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The attributes declared in Mist that some Mist enum carries. Mist does not judge an attribute's targets and C# does,
/// so each attribute must allow the emitted type that carries it.
/// </summary>
internal sealed class EnumAttributes : IDisposable
{
    [ThreadStatic]
    private static EnumAttributes? current;

    private readonly Dictionary<IMistType, AttributeTargets> carried = new(ReferenceEqualityComparer.Instance);

    private EnumAttributes(IEnumerable<EnumType> enums)
    {
        foreach(var type in enums)
        {
            foreach(var attribute in type.DeclaredAttributesList)
            {
                carried[attribute.AttributeType] = carried.GetValueOrDefault(attribute.AttributeType)
                    | (NativeEnum.Holds(type) ? AttributeTargets.Enum : AttributeTargets.Struct);
            }
        }
    }

    public static IDisposable Enter(ProgramModelClass model)
    {
        return Enter(model.TypesByFQN.Values.OfType<EnumType>().Where(type => type.Assembly.HasMistSource));
    }

    public static IDisposable Enter(IEnumerable<EnumType> enums)
    {
        current = new EnumAttributes(enums);
        return current;
    }

    public void Dispose()
    {
        current = null;
    }

    public static AttributeTargets Targets(IMistType attribute)
    {
        return current?.carried.GetValueOrDefault(attribute) ?? default;
    }
}