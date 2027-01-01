#nullable enable annotations
namespace Snippet;
public interface IDescribable
{
    public string Describe();
}

#nullable enable annotations
namespace Snippet;
public class Person : IDescribable
{
    private string name;
    private int age;
    public Person(string name, int age)
    {
        this.name = name;
        this.age = age;
    }
    public string Describe()
    {
        string t1 = this.name;
        string t3 = MistText.Format(this.age);
        return ((("Person: " + t1) + ", age ") + t3);
    }
}
