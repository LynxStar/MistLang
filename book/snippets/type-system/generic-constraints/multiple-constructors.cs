using Standard;

namespace Snippet;

internal class MultiFactory<T>
    where T : Mist.Emission.CSharp.__IConstruct_int<T>, Mist.Emission.CSharp.__IConstruct_bool<T>, new()
{
    private readonly System.Func<T> __construct_T_0;
    private readonly System.Func<int, T> __construct_T_1;
    private readonly System.Func<bool, T> __construct_T_2;

    public T CreateDefault()
    {
        return __construct_T_0();
    }

    public T CreateFromInt(int value)
    {
        return __construct_T_1(value);
    }

    public T CreateFromBool(bool flag)
    {
        return __construct_T_2(flag);
    }

    public MultiFactory() : this(default(Mist.Emission.CSharp.__DefaultInit), () => new T(), (__arg0_0) => T.__New(__arg0_0), (__arg0_0) => T.__New(__arg0_0))
    {
    }

    public MultiFactory(System.Func<T> __construct_T_0, System.Func<int, T> __construct_T_1, System.Func<bool, T> __construct_T_2) : this(default(Mist.Emission.CSharp.__DefaultInit), __construct_T_0, __construct_T_1, __construct_T_2)
    {
    }

    protected MultiFactory(Mist.Emission.CSharp.__DefaultInit marker, System.Func<T> __construct_T_0, System.Func<int, T> __construct_T_1, System.Func<bool, T> __construct_T_2)
    {
        this.__construct_T_0 = __construct_T_0;
        this.__construct_T_1 = __construct_T_1;
        this.__construct_T_2 = __construct_T_2;
    }

    public static MultiFactory<T> __CreateDefault(System.Func<T> __construct_T_0, System.Func<int, T> __construct_T_1, System.Func<bool, T> __construct_T_2)
    {
        return new MultiFactory<T>(default(Mist.Emission.CSharp.__DefaultInit), __construct_T_0, __construct_T_1, __construct_T_2);
    }
}

internal class Setting : Mist.Emission.CSharp.__IConstruct_int<Setting>, Mist.Emission.CSharp.__IConstruct_bool<Setting>
{
    public int Value;

    public Setting()
    {
        this.Value = default(int);
        this.Value = 0;
    }

    public Setting(int value)
    {
        this.Value = default(int);
        this.Value = value;
    }

    public Setting(bool flag)
    {
        this.Value = default(int);
        this.Value = 0;
        if (flag)
        {
            this.Value = 1;
        }
    }

    public static Setting __New(int arg0)
    {
        return new Setting(arg0);
    }

    public static Setting __New(bool arg0)
    {
        return new Setting(arg0);
    }
}

internal class Program
{
    public static void Main()
    {
        MultiFactory<Snippet.Setting> factory = new MultiFactory<Snippet.Setting>(() => new Snippet.Setting(), (__arg0_0) => new Snippet.Setting(__arg0_0), (__arg0_0) => new Snippet.Setting(__arg0_0));
        System.Console.WriteLine(factory.CreateFromBool(true).Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
