#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        IntBox box = new IntBox(5);
        IntBox again = box.Again();
        Box_Of_String label = box.Label();
        Boxed_Of_Boolean boxed = new Boxed_Of_Boolean(true);
        Boxed_Of_String relabelled = boxed.Label();
        string t6 = MistText.Format(again.Get());
        string t8 = label.Get();
        string t10 = relabelled.Get();
        Console.WriteLine(((((("again=" + t6) + " label=") + t8) + " relabelled=") + t10));
    }
}

#nullable enable annotations
namespace Snippet;
internal class IntBox
{
    private int item;
    public IntBox(int item)
    {
        this.item = item;
    }
    public int Get()
    {
        return this.item;
    }
    public IntBox Again()
    {
        return new IntBox(this.item);
    }
    public Box_Of_String Label()
    {
        return new Box_Of_String((("<" + MistText.Format(this.item)) + ">"));
    }
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator Box_Of_Int32?(IntBox? value)
    {
        if ((value is null))
        {
            return default(Box_Of_Int32);
        }
        return new Box_Of_Int32(default(System.ValueTuple), value.item);
    }
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator IntBox?(Box_Of_Int32? value)
    {
        if ((value is null))
        {
            return default(IntBox);
        }
        return new IntBox(default(System.ValueTuple), value.__copy_item);
    }
    internal IntBox(System.ValueTuple arg0, int arg1)
    {
        this.item = arg1;
    }
}

#nullable enable annotations
namespace Snippet;
public class Box_Of_String
{
    private string item;
    public Box_Of_String(string item)
    {
        this.item = item;
    }
    public string Get()
    {
        return this.item;
    }
    internal string __copy_item
    {
        get
        {
            return this.item;
        }
    }
}

#nullable enable annotations
namespace Snippet;
public class Box_Of_Int32
{
    private int item;
    internal int __copy_item
    {
        get
        {
            return this.item;
        }
    }
    public Box_Of_Int32()
    {
    }
    internal Box_Of_Int32(System.ValueTuple arg0, int arg1)
    {
        this.item = arg1;
    }
}

#nullable enable annotations
namespace Snippet;
internal class Boxed_Of_Boolean
{
    private bool item;
    public Boxed_Of_Boolean(bool item)
    {
        this.item = item;
    }
    public Boxed_Of_String Label()
    {
        return new Boxed_Of_String((("<" + MistText.Format(this.item)) + ">"));
    }
}

#nullable enable annotations
namespace Snippet;
internal class Boxed_Of_String
{
    private string item;
    public Boxed_Of_String(string item)
    {
        this.item = item;
    }
    public string Get()
    {
        return this.item;
    }
}
