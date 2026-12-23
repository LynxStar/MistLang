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

public interface IGauge
{
    int Mark { get; set; }
}

public interface IGauge<T>
{
    int Mark { get; set; }
}

public class Panel<T>
{
    public interface IUpper
    {
        int Mark { get; set; }
    }

    public interface ILower
    {
        int Mark { get; set; }
    }
}

public interface IBoard<T> : IGauge, IGauge<T>, IGauge<T[]>, Panel<int>.IUpper, Panel<int>.ILower
{
    int IGauge.Mark
    {
        get => 1;
        set { }
    }

    int IGauge<T>.Mark
    {
        get => 2;
        set { }
    }

    abstract int IGauge<T[]>.Mark { get; set; }

    int Panel<int>.IUpper.Mark
    {
        get => 3;
        set { }
    }

    abstract int Panel<int>.ILower.Mark { get; set; }
}

public interface IShelf<TKey>
{
    int this[TKey slot] { get; set; }

    int this[TKey slot, int depth] { get; set; }

    int this[string label] { get; set; }
}

public interface ILabelledShelf : IShelf<int>
{
    int IShelf<int>.this[string label]
    {
        get => 1;
        set { }
    }

    abstract int IShelf<int>.this[int slot] { get; set; }
}

public class InitShelf
{
    public int this[int slot]
    {
        get => slot;
        init { }
    }

    public int this[string label]
    {
        get => label.Length;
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