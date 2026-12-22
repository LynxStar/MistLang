using Standard;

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
        System.Console.WriteLine(System.FormattableString.Invariant($"FileHandle({this.Fd}).Drop()"));
    }
}

public class LinearBox<T>
{
    [System.Diagnostics.CodeAnalysis.AllowNull]
    private T Value;

    public LinearBox(T value)
    {
        MistǀReceiver<T>.Rebind(ref this.Value, value);
    }

    public T Drop()
    {
        System.Console.WriteLine("LinearBox<T>.Drop()");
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
    [System.Diagnostics.CodeAnalysis.AllowNull]
    private T Value;

    public OwnedBox(T value)
    {
        MistǀReceiver<T>.Rebind(ref this.Value, value);
    }

    public void Drop()
    {
        try
        {
            System.Console.WriteLine("OwnedBox<T>.Drop()");
        }
        finally
        {
            MistOwnership.Released(this.Value);
        }
    }
}

public class Program
{
    public static void Main()
    {
        LinearBox<FileHandle> box = new LinearBox<FileHandle>(new FileHandle(42));
        try
        {
            System.Console.WriteLine("Boxed resource created");
            OwnedBox<Gauge> gaugeBox = new OwnedBox<Gauge>(new Gauge(1));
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
