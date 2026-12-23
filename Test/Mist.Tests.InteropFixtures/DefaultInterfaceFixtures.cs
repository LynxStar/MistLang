namespace Mist.Tests.InteropFixtures;

/// <summary>
/// An interface with one required member and one instance default, and two interfaces restating that
/// default: one supplies its own body, the other withdraws it.
/// </summary>
public interface IGreeter
{
    string Name();

    string Greet()
    {
        return "hello " + Name();
    }

    static string Bracket(IGreeter greeter)
    {
        return "[" + greeter.Greet() + "]";
    }
}

public interface IShoutingGreeter : IGreeter
{
    string IGreeter.Greet()
    {
        return "HELLO " + Name();
    }
}

public interface IStrictGreeter : IGreeter
{
    abstract string IGreeter.Greet();
}

public interface IDial
{
    int Level { get; set; }

    int Preset
    {
        get => 1;
        set { }
    }
}

public interface ITunedDial : IDial
{
    int IDial.Level
    {
        get => 2;
        set { }
    }

    abstract int IDial.Preset { get; set; }
}

public interface ICell<T>
{
    T Held { get; set; }
}

public interface ITextCell : ICell<int>, ICell<string>
{
    string ICell<string>.Held
    {
        get => "";
        set { }
    }
}

public static class Greeters
{
    public static string Through(IGreeter greeter)
    {
        return greeter.Greet();
    }
}