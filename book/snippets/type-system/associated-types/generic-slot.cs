#nullable enable annotations
namespace Snippet;
internal interface IIntMapper : IMapper_Of_Int32
{
    public ITransform_Of_Int32_And_String Formatter();
}

#nullable enable annotations
namespace Snippet;
internal interface IMapper_Of_Int32
{
}

#nullable enable annotations
namespace Snippet;
internal interface ITransform_Of_Int32_And_String
{
    public string Transform(int arg0);
}
