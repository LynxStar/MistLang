using global::Standard;

namespace Snippet;

internal interface IPrintable
{
    string Print();
}

internal class PrintableCreator<T>
    where T : class, global::Snippet.IPrintable, new()
{
    private readonly global::System.Func<T> __construct_T_0;

    public T CreateNew()
    {
        return __construct_T_0();
    }

    public PrintableCreator() : this(default(global::Mist.Emission.CSharp.__DefaultInit), () => new T())
    {
    }

    public PrintableCreator(global::System.Func<T> __construct_T_0) : this(default(global::Mist.Emission.CSharp.__DefaultInit), __construct_T_0)
    {
    }

    protected PrintableCreator(global::Mist.Emission.CSharp.__DefaultInit marker, global::System.Func<T> __construct_T_0)
    {
        this.__construct_T_0 = __construct_T_0;
    }

    public static PrintableCreator<T> __CreateDefault(global::System.Func<T> __construct_T_0)
    {
        return new PrintableCreator<T>(default(global::Mist.Emission.CSharp.__DefaultInit), __construct_T_0);
    }
}
