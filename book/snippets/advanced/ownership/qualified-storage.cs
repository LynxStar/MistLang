#nullable enable annotations
using Console = System.Console;
namespace QualifiedStorage;
public class Program
{
    public static void Main()
    {
        Page page = new Page(1);
        bool owns1 = true;
        try
        {
            {
                CellʹBorrowed_Of_QualifiedStorage_Page loans = new CellʹBorrowed_Of_QualifiedStorage_Page();
                loans.Add(page);
            }
            Console.WriteLine(MistText.Format(((object)page.Id)));
            Cell_Of_QualifiedStorage_Page pages = new Cell_Of_QualifiedStorage_Page();
            try
            {
                owns1 = false;
                pages.Add(page);
            }
            finally
            {
                pages.ReleaseChain();
            }
        }
        finally
        {
            if (owns1)
            {
                page.Drop();
            }
        }
    }
}

#nullable enable annotations
using Console = System.Console;
namespace QualifiedStorage;
public class Page
{
    public int Id;
    public Page(int id)
    {
        this.Id = id;
    }
    public void Drop()
    {
        Console.WriteLine(("drop " + MistText.Format(this.Id)));
    }
}

#nullable enable annotations
namespace QualifiedStorage;
public class CellʹBorrowed_Of_QualifiedStorage_Page
{
    private Page?[] data;
    public CellʹBorrowed_Of_QualifiedStorage_Page()
    {
        System.Func<int, Page> t1 = (int i) =>
        {
            return default(Page);
        };
        Page[] t2 = new Page[1];
        int index = 0;
        while ((index < 1))
        {
            Page t4 = t1(index);
            t2[index] = t4;
            index = (index + 1);
        }
        this.data = t2;
    }
    public void Add(Page value)
    {
        if (((this.data.Length > 0) && (this.data[0] is null)))
        {
            Page[] t8 = this.data;
            Page t10 = value;
            t8[0] = t10;
        }
    }
}

#nullable enable annotations
namespace QualifiedStorage;
public class Cell_Of_QualifiedStorage_Page
{
    private Page?[] data;
    public Cell_Of_QualifiedStorage_Page()
    {
        System.Func<int, Page> t1 = (int i) =>
        {
            return default(Page);
        };
        Page[] t2 = new Page[1];
        int index = 0;
        while ((index < 1))
        {
            Page t4 = t1(index);
            t2[index] = t4;
            index = (index + 1);
        }
        this.data = t2;
    }
    public void Add(Page value)
    {
        bool owns1 = true;
        try
        {
            if (((this.data.Length > 0) && (this.data[0] is null)))
            {
                Page[] t9 = this.data;
                owns1 = false;
                Page t11 = value;
                t9[0] = t11;
            }
        }
        finally
        {
            if (owns1)
            {
                value.Drop();
            }
        }
    }
    internal void ReleaseChain()
    {
        try
        {
        }
        finally
        {
            Page[] t1 = this.data;
            {
                int t2 = t1.Length;
                int index = 0;
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo failure = default(System.Runtime.ExceptionServices.ExceptionDispatchInfo);
                    while (true)
                    {
                        try
                        {
                            if ((index < t2))
                            {
                            }
                            else
                            {
                                break;
                            }
                            int t4 = index;
                            index = (index + 1);
                            Page t6 = t1[t4];
                            if ((t6 is not null))
                            {
                                Page t8 = t6;
                                t8.Drop();
                            }
                        }
                        catch (System.Exception error)
                        {
                            failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error);
                        }
                    }
                    if ((failure is not null))
                    {
                        failure.Throw();
                    }
                }
            }
        }
    }
}
