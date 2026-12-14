using global::Standard;

namespace Snippet;

public interface IReader
{
    int Read();
}

public class Reader : global::Snippet.IReader
{
    public async global::System.Threading.Tasks.Task<int> Read()
    {
        return await global::Snippet.Program.Fetch();
    }

    public Reader()
    {
    }

    public static Reader __CreateDefault()
    {
        return new Reader();
    }

    int global::Snippet.IReader.Read() => this.Read().GetAwaiter().GetResult();
}

public class Program
{
    public static async global::System.Threading.Tasks.Task<int> Fetch()
    {
        return 7;
    }

    public static async global::System.Threading.Tasks.Task Main()
    {
        global::Snippet.Reader reader = new global::Snippet.Reader();
        global::Snippet.IReader view = reader;
        global::Snippet.Reader? absent = null;
        global::System.Console.WriteLine((await reader.Read()).ToString(global::System.Globalization.CultureInfo.InvariantCulture));
        global::System.Console.WriteLine(view.Read().ToString(global::System.Globalization.CultureInfo.InvariantCulture));
        global::System.Console.WriteLine((await global::Snippet.Int32Extensions_promotiondispatch_0.ReadExtension(2)).ToString(global::System.Globalization.CultureInfo.InvariantCulture));
        global::System.Console.WriteLine(((absent is { } __e1 ? await __e1.Read() : default(int?)) ?? -1).ToString(global::System.Globalization.CultureInfo.InvariantCulture));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

public static class Int32Extensions_promotiondispatch_0
{
    public static async global::System.Threading.Tasks.Task<int> ReadExtension(this int self)
    {
        return await global::Snippet.Program.Fetch();
    }
}
