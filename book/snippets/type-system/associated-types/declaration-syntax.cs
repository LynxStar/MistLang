using Standard;

namespace Snippet;

internal interface IStringable
{
    string Stringify();
}

internal interface IProducer<Output>
    where Output : IStringable
{
    Output CreateOutput(string msg);
}
