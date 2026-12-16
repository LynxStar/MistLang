using Standard;

namespace Snippet;

internal interface IRepository<T>
    where T : class, new()
{
    T GetById(int id);

    void Save(T item);
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
internal struct Holder<T>
    where T : IPrintable
{
    public T Value;

    public Holder(T value)
    {
        this.Value = default(Holder<T>).Value!;
        MistǀReceiver<T>.Rebind(ref this.Value, value);
    }

    private Holder(T p0, Mist.Emission.CSharp.__StructInit marker)
    {
        this.Value = p0;
    }

    internal static Holder<T> __FromParts(T p0, Mist.Emission.CSharp.__StructInit marker)
    {
        return new Holder<T>(p0, default(Mist.Emission.CSharp.__StructInit));
    }
}
