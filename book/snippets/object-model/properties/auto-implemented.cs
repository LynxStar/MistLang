#nullable enable annotations
namespace Snippet;
public class Person
{
    public string Name { get; set; }
    internal string __storage_Id;
    public int Age { get; set; } = Snippet.Person.Initialize_Age();
    public Person(string name, string id)
    {
        this.Name = name;
        this.__storage_Id = id;
    }
    internal static int Initialize_Age()
    {
        return 0;
    }
    public string Id
    {
        get
        {
            return this.__storage_Id;
        }
    }
}
