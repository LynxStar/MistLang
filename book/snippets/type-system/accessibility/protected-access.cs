#nullable enable annotations
namespace Snippet;
public class Vehicle
{
    protected int speed;
    public Vehicle(int speed)
    {
        this.speed = speed;
    }
}

#nullable enable annotations
namespace Snippet;
public class Car : Vehicle
{
    private string model;
    public Car(string model, int speed) : base(speed)
    {
        this.model = model;
    }
    public string Describe()
    {
        string t1 = this.model;
        string t3 = MistText.Format(this.speed);
        return (((t1 + " going ") + t3) + " mph");
    }
}
