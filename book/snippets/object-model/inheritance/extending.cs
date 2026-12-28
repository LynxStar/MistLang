#nullable enable annotations
namespace Snippet;
public class Animal
{
    private string name;
    private int age;
    public Animal(string name, int age)
    {
        this.name = name;
        this.age = age;
    }
    public string GetName()
    {
        return this.name;
    }
    public int GetAge()
    {
        return this.age;
    }
    public string Describe()
    {
        string t1 = this.name;
        string t3 = MistText.Format(this.age);
        return (((t1 + " (age ") + t3) + ")");
    }
}

#nullable enable annotations
namespace Snippet;
public class Dog : Animal
{
    private string breed;
    public Dog(string name, int age, string breed) : base(name, age)
    {
        this.breed = breed;
    }
    public string GetBreed()
    {
        return this.breed;
    }
}
