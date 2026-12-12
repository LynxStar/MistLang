using global::Standard;

namespace Snippet;

internal interface IStringable
{
    string Stringify();
}

internal interface IProducer<Output>
    where Output : global::Snippet.IStringable
{
    Output CreateOutput(string msg);
}
