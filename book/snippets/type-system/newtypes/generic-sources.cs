using global::Standard;

namespace Snippet;

public class Box<T>
{
    [global::System.Diagnostics.CodeAnalysis.AllowNull]
    private T item;

    public Box(T item)
    {
        this.item = item;
    }

    public T Get()
    {
        return this.item;
    }

    public global::Snippet.Box<T> Again()
    {
        return new global::Snippet.Box<T>(this.item);
    }

    public global::Snippet.Box<string> Label()
    {
        return new global::Snippet.Box<string>($"<{(global::MistInvariant.Text(this.item))}>");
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

    public global::Snippet.IntBox Again()
    {
        return new global::Snippet.IntBox(this.item);
    }

    public global::Snippet.Box<string> Label()
    {
        return new global::Snippet.Box<string>(global::System.FormattableString.Invariant($"<{this.item}>"));
    }

    [return: global::System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator global::Snippet.Box<int>?(global::Snippet.IntBox? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (global::Snippet.Box<int>)global::System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(global::Snippet.Box<int>));
        __Snippet_Box_Access<int>.__item(copy) = __Snippet_IntBox_item(value);
        return copy;
    }

    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "item")]
    private static extern ref int __Snippet_IntBox_item(global::Snippet.IntBox target);

    private static class __Snippet_Box_Access<T>
    {
        [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "item")]
        public static extern ref T __item(global::Snippet.Box<T> target);
    }

    [return: global::System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator global::Snippet.IntBox?(global::Snippet.Box<int>? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (global::Snippet.IntBox)global::System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(global::Snippet.IntBox));
        __Snippet_IntBox_item(copy) = __Snippet_Box_Access<int>.__item(value);
        return copy;
    }
}

internal class Boxed<T>
{
    [global::System.Diagnostics.CodeAnalysis.AllowNull]
    private T item;

    public Boxed(T item)
    {
        this.item = item;
    }

    public T Get()
    {
        return this.item;
    }

    public global::Snippet.Boxed<T> Again()
    {
        return new global::Snippet.Boxed<T>(this.item);
    }

    public global::Snippet.Boxed<string> Label()
    {
        return new global::Snippet.Boxed<string>($"<{(global::MistInvariant.Text(this.item))}>");
    }

    [return: global::System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator global::Snippet.Box<T>?(global::Snippet.Boxed<T>? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (global::Snippet.Box<T>)global::System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(global::Snippet.Box<T>));
        __Snippet_Boxed_1__Snippet_Box_Access<T>.__item(copy) = __Snippet_Boxed_item(value);
        return copy;
    }

    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "item")]
    private static extern ref T __Snippet_Boxed_item(global::Snippet.Boxed<T> target);

    [return: global::System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator global::Snippet.Boxed<T>?(global::Snippet.Box<T>? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (global::Snippet.Boxed<T>)global::System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(global::Snippet.Boxed<T>));
        __Snippet_Boxed_item(copy) = __Snippet_Boxed_1__Snippet_Box_Access<T>.__item(value);
        return copy;
    }
}

file static class __Snippet_Boxed_1__Snippet_Box_Access<T>
{
    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "item")]
    public static extern ref T __item(global::Snippet.Box<T> target);
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.IntBox box = new global::Snippet.IntBox(5);
        global::Snippet.IntBox again = box.Again();
        global::Snippet.Box<string> label = box.Label();
        global::Snippet.Boxed<bool> boxed = new global::Snippet.Boxed<bool>(true);
        global::Snippet.Boxed<string> relabelled = boxed.Label();
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"again={again.Get()} label={label.Get()} relabelled={relabelled.Get()}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
