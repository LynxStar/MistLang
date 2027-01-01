#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static async System.Threading.Tasks.Task<int> Fetch()
    {
        return 7;
    }
    public static async System.Threading.Tasks.Task Main()
    {
        Reader reader = new Reader();
        IReader view = ((IReader)reader);
        Reader absent = default(Reader);
        int t2 = await reader.Read();
        Console.WriteLine(MistText.Format(((object)t2)));
        Console.WriteLine(MistText.Format(((object)view.Read())));
        int t7 = await Int32Extensions_promotiondispatch_0.ReadExtension(2);
        Console.WriteLine(MistText.Format(((object)t7)));
        System.Nullable<int> t9;
        if ((absent is not null))
        {
            int t12 = await absent.Read();
            t9 = new System.Nullable<int>(t12);
        }
        else
        {
            t9 = default(System.Nullable<int>);
        }
        int t14;
        if (t9.HasValue)
        {
            t14 = t9.Value;
        }
        else
        {
            int t17 = unchecked(-(1));
            t14 = t17;
        }
        Console.WriteLine(MistText.Format(((object)t14)));
    }
}

#nullable enable annotations
namespace Snippet;
public interface IReader
{
    public int Read();
}

#nullable enable annotations
namespace Snippet;
public class Reader : IReader
{
    public async System.Threading.Tasks.Task<int> Read()
    {
        int t2 = await Program.Fetch();
        return t2;
    }
    int IReader.Read()
    {
        return this.Read().GetAwaiter().GetResult();
    }
}
