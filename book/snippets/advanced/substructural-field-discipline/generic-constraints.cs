#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class Program
{
    public static void Main()
    {
        LinearBox_Of_Snippets_FileHandle box = new LinearBox_Of_Snippets_FileHandle(new FileHandle(42));
        try
        {
            Console.WriteLine("Boxed resource created");
            OwnedBox_Of_Snippets_Gauge gaugeBox = new OwnedBox_Of_Snippets_Gauge(new Gauge(1));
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
            FileHandle t2 = box.Drop();
            t2.Drop();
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
    public int GetFd()
    {
        return this.Fd;
    }
    public void Drop()
    {
        Console.WriteLine((("FileHandle(" + MistText.Format(this.Fd)) + ").Drop()"));
    }
}

#nullable enable annotations
namespace Snippets;
public class Gauge
{
    public int Reading;
    public Gauge(int reading)
    {
        this.Reading = reading;
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class LinearBox_Of_Snippets_FileHandle
{
    private FileHandle Value;
    public LinearBox_Of_Snippets_FileHandle(FileHandle value)
    {
        bool owns1 = false;
        try
        {
            this.Value = value;
            owns1 = true;
            owns1 = false;
        }
        finally
        {
            if (owns1)
            {
                FileHandle t2 = this.Value;
                t2.Drop();
            }
        }
    }
    public FileHandle Drop()
    {
        bool owns1 = true;
        try
        {
            Console.WriteLine("LinearBox<T>.Drop()");
            FileHandle t3 = this.Value;
            owns1 = false;
            return t3;
        }
        finally
        {
            if (owns1)
            {
                FileHandle t2 = this.Value;
                t2.Drop();
            }
        }
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippets;
public class OwnedBox_Of_Snippets_Gauge
{
    private Gauge Value;
    public OwnedBox_Of_Snippets_Gauge(Gauge value)
    {
        this.Value = value;
    }
    public void Drop()
    {
        Console.WriteLine("OwnedBox<T>.Drop()");
    }
}
