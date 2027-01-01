#nullable enable annotations
namespace Snippet;
public class Program
{
    private static string DescribeAge(int age)
    {
        return ("Adult age is " + MistText.Format(age));
    }
    private static int GetDefaultAge()
    {
        int t1 = ((int)25);
        return t1;
    }
    public static void Main(string[] args)
    {
        int score = ((int)85);
        Person person = new Person("Alice");
        int defaultAge = Program.GetDefaultAge();
        string desc = Program.DescribeAge(defaultAge);
    }
}

#nullable enable annotations
namespace Snippet;
public class Person
{
    public int Age;
    public string Name;
    public Person(string name)
    {
        this.Name = name;
        int t1 = ((int)18);
        this.Age = t1;
    }
}
