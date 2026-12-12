using global::Standard;

namespace Snippet;

public interface IDescribable
{
    string Describe();
}

public class Person : global::Snippet.IDescribable
{
    private string name;
    private int age;

    public Person(string name, int age)
    {
        this.name = "";
        this.age = default(int);
        this.name = name;
        this.age = age;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"Person: {this.name}, age {this.age}");
    }
}
