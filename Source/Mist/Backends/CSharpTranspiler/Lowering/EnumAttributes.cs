using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The attributes declared in Mist that some Mist enum carries. Mist does not judge an attribute's targets and C# does,
/// seeing a struct where the enum was written, so each of these is emitted as one a struct may carry too.
/// </summary>
internal sealed class EnumAttributes : IDisposable
{
    [ThreadStatic]
    private static EnumAttributes? current;

    private readonly HashSet<IMistType> carried;

    private EnumAttributes(HashSet<IMistType> carried)
    {
        this.carried = carried;
    }

    public static IDisposable Enter(ProgramModelClass model)
    {
        return Enter(model.TypesByFQN.Values.OfType<EnumType>().Where(type => type.Assembly.HasMistSource));
    }

    public static IDisposable Enter(IEnumerable<EnumType> enums)
    {
        current = new EnumAttributes(new HashSet<IMistType>(
            enums.SelectMany(type => type.DeclaredAttributesList).Select(attribute => attribute.AttributeType), ReferenceEqualityComparer.Instance));
        return current;
    }

    public void Dispose()
    {
        current = null;
    }

    public static bool Contains(IMistType attribute)
    {
        return current?.carried.Contains(attribute) == true;
    }
}