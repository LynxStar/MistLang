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

public class LinearBox__Snippets_FileHandle
{
    private FileHandle Value;

    public LinearBox__Snippets_FileHandle(FileHandle value)
    {
        this.Value = value;
    }

    public FileHandle Drop()
    {
        var __e1 = true;
        try
        {
            System.Console.WriteLine("LinearBox<T>.Drop()");
            return MistOwnership.Handed(this.Value, ref __e1);
        }
        finally
        {
            if (__e1)
            {
                this.Value.Drop();
            }
        }
    }

    internal void ǀdropReturned()
    {
        (this.Drop()).Drop();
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
        LinearBox__Snippets_FileHandle box = new LinearBox__Snippets_FileHandle(new FileHandle(42));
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
