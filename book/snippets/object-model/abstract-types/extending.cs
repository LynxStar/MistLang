using global::Standard;

namespace Snippet;

internal interface IDescribable
{
    string Describe();
}

internal interface IFullyDescribable : global::Snippet.IDescribable
{
    string DetailedDescribe();
}
