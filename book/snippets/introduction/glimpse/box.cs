using Standard;

namespace Widening;

public class Box<T> : Boxǀ1ǀAny
{
    [System.Diagnostics.CodeAnalysis.AllowNull]
    public T Value;
    object Boxǀ1ǀAny.ǀField_Value { get => this.Value; set => this.Value = (T)value; }

    public Box(T value)
    {
        MistǀReceiver<T>.Rebind(ref this.Value, value);
    }
}

public interface Boxǀ1ǀAny
{
    object ǀField_Value { get; set; }
}

public class Program
{
    public static void PrintNext(object value)
    {
        {
            if (value is int i)
            {
                System.Console.WriteLine((i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }
    }

    public static void Main()
    {
        Box<int> box = new Box<int>(42);
        Widening.Boxǀ1ǀAny view = box;
        PrintNext(((Widening.Boxǀ1ǀAny)(object)view).ǀField_Value);
        {
            if (view is Box<int> ints)
            {
                ints.Value = 7;
            }
        }
        System.Console.WriteLine(box.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
