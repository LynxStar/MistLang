#nullable enable annotations
namespace Snippet;
internal interface IDescribable
{
    public string Describe();
}

#nullable enable annotations
namespace Snippet;
internal interface IFullyDescribable : IDescribable
{
    public string DetailedDescribe();
}
