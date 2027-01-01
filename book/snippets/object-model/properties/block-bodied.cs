#nullable enable annotations
namespace Snippet;
public class Thermostat
{
    internal int __storage_Temperature;
    public Thermostat(int initial)
    {
        this.Temperature = initial;
    }
    public int Temperature
    {
        get
        {
            return this.__storage_Temperature;
        }
        set
        {
            int t1 = value;
            int t2 = unchecked(-(273));
            if ((t1 < t2))
            {
                int t4 = unchecked(-(273));
                this.__storage_Temperature = t4;
            }
            else
            {
                this.__storage_Temperature = value;
            }
        }
    }
}
