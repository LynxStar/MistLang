namespace Mist.Backends.CSharpTranspiler.Runtime;

internal static class PackedAccess
{
    internal delegate TValue Reader<T, TValue>(ref T owner);
    internal delegate void Writer<T, TValue>(ref T owner, TValue value);
    internal sealed record Slot<T, TValue>(Reader<T, TValue> Read, Writer<T, TValue> Write);

    internal static TValue Get<T, TValue>(ref T owner, Slot<T, TValue>? slot)
    {
        return slot is null ? System.Runtime.CompilerServices.Unsafe.As<T, TValue>(ref owner) : slot.Read(ref owner);
    }

    internal static TValue Set<T, TValue>(ref T owner, Slot<T, TValue> slot, TValue value)
    {
        slot.Write(ref owner, value);
        return value;
    }

    internal static void Swap<TLeft, TRight, TValue>(ref TLeft left, Slot<TLeft, TValue>? leftSlot, ref TRight right, Slot<TRight, TValue>? rightSlot)
    {
        var first = Get(ref left, leftSlot);
        var second = Get(ref right, rightSlot);
        Put(ref left, leftSlot, second);
        Put(ref right, rightSlot, first);
    }

    internal static TValue Replace<T, TValue>(TValue value, ref T owner, Slot<T, TValue> slot)
    {
        var old = slot.Read(ref owner);
        slot.Write(ref owner, value);
        return old;
    }

    private static void Put<T, TValue>(ref T owner, Slot<T, TValue>? slot, TValue value)
    {
        if(slot is null)
        {
            System.Runtime.CompilerServices.Unsafe.As<T, TValue>(ref owner) = value;
        }
        else
        {
            slot.Write(ref owner, value);
        }
    }
}