using Standard;

namespace Snippet;

public class Ring<TCapacity> : Ringǀ1ǀAny
    where TCapacity : IConstIntegral
{
    public int[] Slots = new int[((int)TCapacity.Value)];
    public static int Capacity => ((int)TCapacity.Value);
    int[] Ringǀ1ǀAny.ǀField_Slots { get => this.Slots; set => this.Slots = value; }
    int Ringǀ1ǀAny.ǀCapacity => ((int)TCapacity.Value);

    public int Size()
    {
        return ((int)TCapacity.Value);
    }

    public Ring()
    {
    }

    public static Ring<TCapacity> __CreateDefault()
    {
        return new Ring<TCapacity>();
    }
}

public interface Ringǀ1ǀAny
{
    int[] ǀField_Slots { get; set; }
    int ǀCapacity { get; }
}

public class Program
{
    public static void Reads(Snippet.Ringǀ1ǀAny ring)
    {
        System.Console.WriteLine(System.FormattableString.Invariant($"ring holds {((Snippet.Ringǀ1ǀAny)ring).ǀCapacity}"));
        System.Console.WriteLine(System.FormattableString.Invariant($"its slots: {((Snippet.Ringǀ1ǀAny)(object)ring).ǀField_Slots.Length}"));
        if (((Snippet.Ringǀ1ǀAny)ring).ǀCapacity == 4)
        {
            Snippet.Ring<Const_4> same = ((Snippet.Ring<Const_4>)(object)ring);
            System.Console.WriteLine(System.FormattableString.Invariant($"a Ring<4>: {same.Size()}"));
        }
    }

    public static void Main()
    {
        Reads(new Snippet.Ring<Const_4>());
        Reads(new Snippet.Ring<Const_9>());
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
