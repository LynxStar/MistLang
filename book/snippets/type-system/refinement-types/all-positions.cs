using Standard;

namespace Snippet;

public class Person
{
    public int Age;
    public string Name;

    public Person(string name)
    {
        this.Name = "";
        this.Name = name;
        this.Age = 18;
    }
}

public class Program
{
    private static string DescribeAge(int age)
    {
        return System.FormattableString.Invariant($"Adult age is {age}");
    }

    private static int GetDefaultAge()
    {
        return 25;
    }

    public static void Main(string[] args)
    {
        int score = 85;
        Person person = new Person("Alice");
        int defaultAge = Program.GetDefaultAge();
        string desc = Program.DescribeAge(defaultAge);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
