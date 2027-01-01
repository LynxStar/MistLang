#nullable enable annotations
using Console = System.Console;
namespace Snippet;
internal class Program
{
    public static void Main()
    {
        MultiFactory_Of_Snippet_Setting factory = new MultiFactory_Of_Snippet_Setting();
        Console.WriteLine(MistText.Format(((object)factory.CreateFromBool(true).Value)));
    }
}

#nullable enable annotations
namespace Snippet;
internal class Setting
{
    public int Value;
    public Setting()
    {
        this.Value = 0;
    }
    public Setting(int value)
    {
        this.Value = value;
    }
    public Setting(bool flag)
    {
        this.Value = 0;
        if (flag)
        {
            this.Value = 1;
        }
    }
}

#nullable enable annotations
namespace Snippet;
internal class MultiFactory_Of_Snippet_Setting
{
    public Setting CreateFromBool(bool flag)
    {
        return new Setting(flag);
    }
}
