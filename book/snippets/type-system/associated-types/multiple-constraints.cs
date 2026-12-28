#nullable enable annotations
namespace Snippet;
internal interface IStringable
{
    public string Stringify();
}

#nullable enable annotations
namespace Snippet;
internal interface IResettable
{
    public string GetState();
}

#nullable enable annotations
namespace Snippet;
internal interface IStatefulProducer
{
    public string GetProducerName();
}
