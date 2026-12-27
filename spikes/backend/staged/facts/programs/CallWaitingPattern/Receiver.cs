namespace WaitReceiver;

public struct Slot
{
    public int Value { get; set; }
}

public static class Receiver
{
    public static void Write(this ref Slot target, bool flag)
    {
        target.Value = flag ? 7 : 9;
    }
}
