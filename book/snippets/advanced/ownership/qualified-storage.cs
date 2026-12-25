using Standard;

namespace QualifiedStorage;

public class Page
{
    public int Id;

    public Page(int id)
    {
        this.Id = default(int);
        this.Id = id;
    }

    public void Drop()
    {
        System.Console.WriteLine(System.FormattableString.Invariant($"drop {this.Id}"));
    }
}

public class Cell__QualifiedStorage_Page
{
    private Page?[] data;

    public Cell__QualifiedStorage_Page()
    {
        this.data = MistArray.Generate<Page?>(1, (int i) => null);
    }

    public void Add(Page value)
    {
        var __e1 = true;
        try
        {
            if (this.data.Length > 0 && this.data[0] is null)
            {
                this.data[0] = MistOwnership.Handed(value, ref __e1);
            }
        }
        finally
        {
            if (__e1)
            {
                value.Drop();
            }
        }
    }

    public void Drop()
    {
        MistOwnership.EndedEach(this.data, __e2 => { __e2?.Drop(); });
    }
}

public class CellʹBorrowed__QualifiedStorage_Page
{
    private Page?[] data;

    public CellʹBorrowed__QualifiedStorage_Page()
    {
        this.data = MistArray.Generate<Page?>(1, (int i) => null);
    }

    public void Add(scoped ref Page value)
    {
        if (this.data.Length > 0 && this.data[0] is null)
        {
            this.data[0] = value;
        }
    }
}

public class Program
{
    public static void Main()
    {
        Page page = new Page(1);
        var __e3 = true;
        try
        {
            {
                CellʹBorrowed__QualifiedStorage_Page loans = new CellʹBorrowed__QualifiedStorage_Page();
                loans.Add(ref (new Page[] { page })[0]);
            }
            System.Console.WriteLine(page.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Cell__QualifiedStorage_Page pages = new Cell__QualifiedStorage_Page();
            try
            {
                pages.Add(MistOwnership.Handed(page, ref __e3));
            }
            finally
            {
                pages.Drop();
            }
        }
        finally
        {
            if (__e3)
            {
                page.Drop();
            }
        }
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
