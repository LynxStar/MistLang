#nullable enable annotations
using Console = System.Console;
namespace OptionalSuccessExample;
public class Program
{
    public static ResultʹOwnedʹUnrestricted_Of_Optional_OptionalSuccessExample_Person_And_Error Find(int id)
    {
        if ((id < 0))
        {
            return new ResultʹOwnedʹUnrestricted_Of_Optional_OptionalSuccessExample_Person_And_Error(false, "Standard.Error", ((object)new Standard.Error("invalid id")));
        }
        if ((id == 0))
        {
            return new ResultʹOwnedʹUnrestricted_Of_Optional_OptionalSuccessExample_Person_And_Error(true, "OptionalSuccessExample.Person", ((object)default(Person)));
        }
        return new ResultʹOwnedʹUnrestricted_Of_Optional_OptionalSuccessExample_Person_And_Error(true, "OptionalSuccessExample.Person", ((object)new Person("Ada")));
    }
    public static ResultʹOwnedʹUnrestricted_Of_String_And_Error Greeting(int id)
    {
        ResultʹOwnedʹUnrestricted_Of_Optional_OptionalSuccessExample_Person_And_Error t2 = Program.Find(id);
        if (t2.Success)
        {
        }
        else
        {
            return new ResultʹOwnedʹUnrestricted_Of_String_And_Error(false, "Standard.Error", ((object)((Standard.Error)t2.Payload)));
        }
        Person t6 = ((Person)t2.Payload);
        string t7 = ((t6 is not null) ? t6.Name : default(string));
        string name = ((t7 is not null) ? t7 : "nobody");
        return new ResultʹOwnedʹUnrestricted_Of_String_And_Error(true, "Standard.String", ((object)("Hello, " + name)));
    }
    public static void Main()
    {
        int id = 1;
        while (true)
        {
            int t1 = id;
            int t2 = unchecked(-(1));
            if ((t1 >= t2))
            {
            }
            else
            {
                break;
            }
            {
                string text = default(string);
                Standard.Error error = default(Standard.Error);
                ResultʹOwnedʹUnrestricted_Of_String_And_Error t5 = Program.Greeting(id);
                Union_Error_String t6 = new Union_Error_String(t5.Tag, t5.Payload);
                string t7;
                bool t8 = (t6.Payload is string);
                if (t8)
                {
                    text = ((string)t6.Payload);
                    t7 = text;
                }
                else
                {
                    bool t10 = (t6.Payload is Standard.Error);
                    if (t10)
                    {
                        error = ((Standard.Error)t6.Payload);
                        t7 = error.__storage_Message;
                    }
                    else
                    {
                        throw new System.Diagnostics.UnreachableException();
                    }
                }
                Console.WriteLine(t7);
            }
            id = (id - 1);
        }
    }
}

#nullable enable annotations
namespace OptionalSuccessExample;
public class Person
{
    public string Name;
    public Person(string name)
    {
        this.Name = name;
    }
}
