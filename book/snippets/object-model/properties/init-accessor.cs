#nullable enable annotations
namespace Snippet;
public class Record
{
    internal string __storage_Name;
    internal int __storage_Year;
    public int Year
    {
        get
        {
            return this.__storage_Year;
        }
        init
        {
            if ((value > 0))
            {
                this.__storage_Year = value;
            }
        }
    }
    public Record(string name, int year)
    {
        this.__storage_Name = name;
        this.Year = year;
    }
    public string Name
    {
        get
        {
            return this.__storage_Name;
        }
        init
        {
            this.__storage_Name = value;
        }
    }
}
