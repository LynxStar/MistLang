using Standard;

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
    where State : IStringable, IResettable
{
    string GetProducerName();
}
