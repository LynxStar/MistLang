#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Rectangle rect = new Rectangle(4, 4);
        Rectangle t1 = rect;
        int t2 = t1.__storage_Width;
        bool t6;
        if (((t2 >= 1) && (t2 <= 10)))
        {
            int t7 = t1.__storage_Height;
            t6 = ((t7 >= 1) && (t7 <= 10));
        }
        else
        {
            t6 = false;
        }
        if (t6)
        {
            Console.WriteLine("Small rectangle (both sides 1-10)");
        }
    }
}

#nullable enable annotations
namespace Snippet;
public class Rectangle
{
    internal int __storage_Width;
    internal int __storage_Height;
    public Rectangle(int width, int height)
    {
        this.__storage_Width = width;
        this.__storage_Height = height;
    }
    public int Width
    {
        get
        {
            return this.__storage_Width;
        }
    }
    public int Height
    {
        get
        {
            return this.__storage_Height;
        }
    }
}
