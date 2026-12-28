#nullable enable annotations
namespace Snippet;
public class Rectangle
{
    internal int __storage_Width;
    internal int __storage_Height;
    public Rectangle(int width, int height)
    {
        this.Width = width;
        this.Height = height;
    }
    public int Area
    {
        get
        {
            return (this.Width * this.Height);
        }
    }
    public int Width
    {
        get
        {
            return this.__storage_Width;
        }
        init
        {
            this.__storage_Width = value;
        }
    }
    public int Height
    {
        get
        {
            return this.__storage_Height;
        }
        set
        {
            this.__storage_Height = value;
        }
    }
}
