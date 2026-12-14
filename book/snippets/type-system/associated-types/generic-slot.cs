using global::Standard;

namespace Snippet;

internal interface ITransform<TIn, TOut>
{
    TOut Transform(TIn input);
}

internal interface IMapper<TIn>
{
    global::Snippet.ITransform<TIn, TOut> GetMapper<TOut>();
}
