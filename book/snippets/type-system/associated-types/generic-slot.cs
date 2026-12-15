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
