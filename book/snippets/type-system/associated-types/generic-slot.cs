using Standard;

namespace Snippet;

internal interface ITransform<TIn, TOut>
{
    TOut Transform(TIn input);
}

internal interface IMapper<TIn>
{
    ITransform<TIn, TOut> GetMapper<TOut>();
}

internal class Mapping
{
    public static string Format(IMapper<int> mapper, int value)
    {
        return mapper.GetMapper<string>().Transform(value);
    }

    public Mapping()
    {
    }

    public static Mapping __CreateDefault()
    {
        return new Mapping();
    }
}
