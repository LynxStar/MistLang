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

    public int GetFd()
    {
        return this.Fd;
    }

    public void Drop()
    {
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"FileHandle({this.Fd}).Drop()"));
    }
}

public class LinearBox<T>
{
    [global::System.Diagnostics.CodeAnalysis.AllowNull]
    private T Value;

    public LinearBox(T value)
    {
        this.Value = value;
    }

    public T Drop()
    {
        global::System.Console.WriteLine("LinearBox<T>.Drop()");
        return this.Value;
    }
}

public class Gauge
{
    public int Reading;

    public Gauge(int reading)
    {
        this.Reading = default(int);
        this.Reading = reading;
    }
}

public class OwnedBox<T>
{
    [global::System.Diagnostics.CodeAnalysis.AllowNull]
    private T Value;

    public OwnedBox(T value)
    {
        this.Value = value;
    }

    public void Drop()
    {
        try
        {
            global::System.Console.WriteLine("OwnedBox<T>.Drop()");
        }
        finally
        {
            global::MistOwnership.Released(this.Value);
        }
    }
}

public class Program
{
    public static void Main()
    {
        global::Snippets.LinearBox<global::Snippets.FileHandle> box = new global::Snippets.LinearBox<global::Snippets.FileHandle>(new global::Snippets.FileHandle(42));
        try
        {
            global::System.Console.WriteLine("Boxed resource created");
            global::Snippets.OwnedBox<global::Snippets.Gauge> gaugeBox = new global::Snippets.OwnedBox<global::Snippets.Gauge>(new global::Snippets.Gauge(1));
            try
            {
            }
            finally
            {
                gaugeBox.Drop();
            }
        }
        finally
        {
            (box.Drop()).Drop();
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
