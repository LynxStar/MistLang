using global::Standard;

namespace Snippet;

[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
public ref struct IntBuffer
{
    public int value;
    public int capacity;

    public IntBuffer(int value, int capacity)
    {
        this.value = default(int);
        this.capacity = default(int);
        this.value = value;
        this.capacity = capacity;
    }

    private IntBuffer(int p0, int p1, global::Mist.Emission.CSharp.__StructInit marker)
    {
        this.value = p0;
        this.capacity = p1;
    }

    internal static IntBuffer __FromParts(int p0, int p1, global::Mist.Emission.CSharp.__StructInit marker)
    {
        return new IntBuffer(p0, p1, default(global::Mist.Emission.CSharp.__StructInit));
    }

    public readonly int Remaining()
    {
        return this.capacity - this.value;
    }
}
