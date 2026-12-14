using global::Standard;

namespace Snippets;

public class FileHandle
{
    private int Fd;

    public FileHandle(int fd)
    {
        this.Fd = default(int);
        this.Fd = fd;
    }

    public void Drop()
    {
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"FileHandle({this.Fd}) closed"));
    }

    public int GetFd()
    {
        return this.Fd;
    }
}

public class Program
{
    public static void Main()
    {
        global::Snippets.FileHandle f = new global::Snippets.FileHandle(42);
        try
        {
            global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Using handle {f.GetFd()}"));
        }
        finally
        {
            f.Drop();
        }
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
