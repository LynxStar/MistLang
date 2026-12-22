using Standard;

namespace Snippet;

internal interface IDescribable
{
    string Describe();
}

internal interface IFullyDescribable : IDescribable
{
    string DetailedDescribe();
}
