using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal readonly struct TypeResolution(IMistType resolved, bool isFailed)
{
    public TypeResolution(IMistType resolved)
        : this(resolved, false)
    {
    }

    public IMistType Type { get; } = resolved;

    public bool IsFailed { get; } = isFailed;
}

internal sealed class ResolutionFrame(ResolutionFrame? enclosing)
{
    public bool IsFailed { get; private set; }

    public void Fail()
    {
        IsFailed = true;
    }

    public TypeResolution Answer(IMistType resolved)
    {
        return new TypeResolution(resolved, IsFailed);
    }

    public ResolutionFrame? Close()
    {
        if(IsFailed)
        {
            enclosing?.Fail();
        }

        return enclosing;
    }
}