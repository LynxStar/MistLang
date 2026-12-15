using Standard;

namespace Snippet;

public class Box<T>
{
    [System.Diagnostics.CodeAnalysis.AllowNull]
    private T item;

    public Box(T item)
    {
        MistǀReceiver<T>.Rebind(ref this.item, item);
    }

    public T Get()
    {
        return this.item;
    }

    public Box<T> Again()
    {
        return new Box<T>(this.item);
    }

    public Box<string> Label()
    {
        return new Box<string>($"<{MistInvariant.Text(this.item)}>");
    }
}

internal class IntBox
{
    private int item;

    public IntBox(int item)
    {
        this.item = default(int);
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

    public Box<string> Label()
    {
        return new Box<string>(System.FormattableString.Invariant($"<{this.item}>"));
    }

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator Box<int>?(IntBox? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (Box<int>)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Box<int>));
        __Snippet_Box_Access<int>.__item(copy) = __Snippet_IntBox_item(value);
        return copy;
    }

    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "item")]
    private static extern ref int __Snippet_IntBox_item(IntBox target);

    private static class __Snippet_Box_Access<T>
    {
        [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "item")]
        public static extern ref T __item(Box<T> target);
    }

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator IntBox?(Box<int>? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (IntBox)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(IntBox));
        __Snippet_IntBox_item(copy) = __Snippet_Box_Access<int>.__item(value);
        return copy;
    }
}

internal class Boxed<T>
{
    [System.Diagnostics.CodeAnalysis.AllowNull]
    private T item;

    public Boxed(T item)
    {
        MistǀReceiver<T>.Rebind(ref this.item, item);
    }

    public T Get()
    {
        return this.item;
    }

    public Boxed<T> Again()
    {
        return new Boxed<T>(this.item);
    }

    public Boxed<string> Label()
    {
        return new Boxed<string>($"<{MistInvariant.Text(this.item)}>");
    }

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator Box<T>?(Boxed<T>? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (Box<T>)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Box<T>));
        __Snippet_Boxed_1__Snippet_Box_Access<T>.__item(copy) = __Snippet_Boxed_item(value);
        return copy;
    }

    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "item")]
    private static extern ref T __Snippet_Boxed_item(Boxed<T> target);

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator Boxed<T>?(Box<T>? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (Boxed<T>)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Boxed<T>));
        __Snippet_Boxed_item(copy) = __Snippet_Boxed_1__Snippet_Box_Access<T>.__item(value);
        return copy;
    }
}

file static class __Snippet_Boxed_1__Snippet_Box_Access<T>
{
    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "item")]
    public static extern ref T __item(Box<T> target);
}

public class Program
{
    public static void Main(string[] args)
    {
        IntBox box = new IntBox(5);
        IntBox again = box.Again();
        Box<string> label = box.Label();
        Boxed<bool> boxed = new Boxed<bool>(true);
        Boxed<string> relabelled = boxed.Label();
        System.Console.WriteLine(System.FormattableString.Invariant($"again={again.Get()} label={label.Get()} relabelled={relabelled.Get()}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
