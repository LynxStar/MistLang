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
    public string DescribeDog()
    {
        string t1 = this.GetName();
        string t2 = this.breed;
        string t4 = MistText.Format(this.GetAge());
        return ((((t1 + " is a ") + t2) + ", age ") + t4);
    }
}

#nullable enable annotations
namespace Snippet;
public class GuideDog : Dog
{
    private string handler;
    public GuideDog(string name, int age, string breed, string handler) : base(name, age, breed)
    {
        this.handler = handler;
    }
    public string DescribeGuideDog()
    {
        string t1 = this.GetName();
        string t2 = this.GetBreed();
        string t4 = MistText.Format(this.GetAge());
        string t5 = this.handler;
        return ((((((t1 + " is a ") + t2) + " guide dog, age ") + t4) + ", handler: ") + t5);
    }
}
