using global::Standard;

namespace Snippet;

internal class IntFactory<T>
    where T : global::Mist.Emission.CSharp.__IConstruct_int<T>
{
    private readonly global::System.Func<int, T> __construct_T_0;

    public T Create(int value)
    {
        return __construct_T_0(value);
    }

    public IntFactory() : this(default(global::Mist.Emission.CSharp.__DefaultInit), (__arg0_0) => T.__New(__arg0_0))
    {
    }

    public IntFactory(global::System.Func<int, T> __construct_T_0) : this(default(global::Mist.Emission.CSharp.__DefaultInit), __construct_T_0)
    {
    }

    protected IntFactory(global::Mist.Emission.CSharp.__DefaultInit marker, global::System.Func<int, T> __construct_T_0)
    {
        this.__construct_T_0 = __construct_T_0;
    }

    public static IntFactory<T> __CreateDefault(global::System.Func<int, T> __construct_T_0)
    {
        return new IntFactory<T>(default(global::Mist.Emission.CSharp.__DefaultInit), __construct_T_0);
    }
}
