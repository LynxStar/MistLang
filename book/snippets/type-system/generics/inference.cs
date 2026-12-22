using Standard;

namespace Snippet;

public class Container<T>
{
    [System.Diagnostics.CodeAnalysis.AllowNull]
    private T value;

    public Container(T value)
    {
        MistǀReceiver<T>.Rebind(ref this.value, value);
    }

    public T GetValue()
    {
        return this.value;
    }
}

public class InferenceDemo
{
    public static T Identity<T>(T value)
    {
        return value;
    }

    public static T Unwrap<T>(Container<T> container)
    {
        return container.GetValue();
    }

    public static void Run()
    {
        int x = Identity<int>(42);
        int y = Identity<int>(42);
        Container<string> box = new Container<string>("hello");
        string s = Unwrap<string>(box);
    }

    public InferenceDemo()
    {
    }

    public static InferenceDemo __CreateDefault()
    {
        return new InferenceDemo();
    }
}
