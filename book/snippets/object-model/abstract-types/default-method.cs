#nullable enable annotations
namespace Snippet;
public interface IGreetable
{
    public string Name();
    public string Greet();
}

#nullable enable annotations
namespace Snippet;
public class FriendlyDog : IGreetable
{
    private string dogName;
    public string Greet()
    {
        return ("Hello, I am " + this.Name());
    }
    public FriendlyDog(string dogName)
    {
        this.dogName = dogName;
    }
    public string Name()
    {
        return this.dogName;
    }
}
