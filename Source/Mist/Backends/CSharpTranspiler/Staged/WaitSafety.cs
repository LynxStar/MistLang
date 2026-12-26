using Mist.Lowering;

namespace Mist.Backends.CSharpTranspiler.Staged;

internal sealed record WaitSafeProgram(Representation Representation);

internal static class WaitSafety
{
    public static WaitSafeProgram Check(Representation representation)
    {
        if(representation.Analysis.Waiting.FirstOrDefault() is { } waiting)
        {
            throw new UnsupportedConstructException($"wait in {waiting.Declaration.Name}");
        }

        return new WaitSafeProgram(representation);
    }
}