using global::Standard;

namespace Snippet;

internal interface IStringable
{
    string Stringify();
}

internal interface IResettable
{
    string GetState();
}

internal interface IStatefulProducer<State>
    where State : global::Snippet.IStringable, global::Snippet.IResettable
{
    string GetProducerName();
}
