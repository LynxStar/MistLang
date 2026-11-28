using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static void EmitEnding(Statement loop, Action run, CSharpWriter writer)
    {
        var held = LifetimeLowering.Renewed(loop);
        if(held.Count == 0)
        {
            run();
            return;
        }

        writer.WriteLine("try");
        using(writer.Block())
        {
            run();
        }

        writer.WriteLine("finally");
        using(writer.Block())
        {
            foreach(var (temp, flag, type) in held)
            {
                writer.WriteLine($"if ({flag})");
                using(writer.Block())
                {
                    writer.WriteLine($"{flag} = false;");
                    EmitRelease(temp, type, writer);
                }
            }
        }
    }
}