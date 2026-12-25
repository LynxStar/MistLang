using Standard;

namespace QualifiedArrayStorage;

public class Page
{
    public int Number;

    public Page(int number)
    {
        this.Number = default(int);
        this.Number = number;
    }

    public void Drop()
    {
        System.Console.WriteLine(System.FormattableString.Invariant($"Drop {this.Number}"));
    }
}

public class Program
{
    public static void Main()
    {
        Page page = new Page(1);
        var __e1 = true;
        try
        {
            {
                UserListʹBorrowed__QualifiedArrayStorage_Page loans = new UserListʹBorrowed__QualifiedArrayStorage_Page();
                try
                {
                    loans.Add(ref (new Page[] { page })[0]);
                }
                finally
                {
                    loans.Drop();
                }
            }
            System.Console.WriteLine(page.Number.ToString(System.Globalization.CultureInfo.InvariantCulture));
            UserList__QualifiedArrayStorage_Page pages = new UserList__QualifiedArrayStorage_Page();
            try
            {
                pages.Add(MistOwnership.Handed(page, ref __e1));
                pages.Add(new Page(2));
                pages.Add(new Page(3));
                System.Console.WriteLine(pages.Capacity().ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            finally
            {
                pages.Drop();
            }
        }
        finally
        {
            if (__e1)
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
