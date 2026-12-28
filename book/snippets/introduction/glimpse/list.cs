#nullable enable annotations
using Console = System.Console;
namespace QualifiedArrayStorage;
public class Program
{
    public static void Main()
    {
        Page page = new Page(1);
        bool owns1 = true;
        try
        {
            {
                UserListʹBorrowed_Of_QualifiedArrayStorage_Page loans = new UserListʹBorrowed_Of_QualifiedArrayStorage_Page();
                try
                {
                    loans.Add(page);
                }
                finally
                {
                    loans.Drop();
                }
            }
            Console.WriteLine(MistText.Format(((object)page.Number)));
            UserList_Of_QualifiedArrayStorage_Page pages = new UserList_Of_QualifiedArrayStorage_Page();
            try
            {
                owns1 = false;
                pages.Add(page);
                pages.Add(new Page(2));
                pages.Add(new Page(3));
                Console.WriteLine(MistText.Format(((object)pages.Capacity())));
            }
            finally
            {
                pages.Drop();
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
namespace QualifiedArrayStorage;
public class Page
{
    public int Number;
    public Page(int number)
    {
        this.Number = number;
    }
    public void Drop()
    {
        Console.WriteLine(("Drop " + MistText.Format(this.Number)));
    }
}
