#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class Program
{
    public static void Main()
    {
        FileHandle f = new FileHandle(42);
        try
        {
            Console.WriteLine(("Using handle " + MistText.Format(f.GetFd())));
        }
        finally
        {
            f.Drop();
        }
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class FileHandle
{
    private int Fd;
    public FileHandle(int fd)
    {
        this.Fd = fd;
    }
    public void Drop()
    {
        Console.WriteLine((("FileHandle(" + MistText.Format(this.Fd)) + ") closed"));
    }
    public int GetFd()
    {
        return this.Fd;
    }
}
