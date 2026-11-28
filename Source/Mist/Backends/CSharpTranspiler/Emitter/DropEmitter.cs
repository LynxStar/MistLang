using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The <c>Drop</c> a container never declared. See <see cref="DropInsertion.SynthesizesDrop"/> for which
/// types get one and why writing none is not the author declining.
/// </summary>
internal static class DropEmitter
{
    public static void Emit(ConcreteType type, CSharpWriter writer, ref bool anyEmitted)
    {
        if(anyEmitted)
        {
            writer.WriteBlankLine();
        }

        anyEmitted = true;

        var inherited = DropInsertion.InheritedDrop(type) is not null;
        writer.WriteLine(inherited ? "public new void Drop()" : "public void Drop()");

        using(writer.Block())
        {
            foreach(var field in DropInsertion.DroppableFields(type))
            {
                writer.WriteLine(DropInsertion.FieldDrop(field));
            }

            if(inherited)
            {
                writer.WriteLine("base.Drop();");
            }
        }
    }
}