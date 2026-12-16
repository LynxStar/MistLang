using Standard;

using Snippet;

string message = "Hello from Mist!";
int total = 0;
Point origin = new Point(0, 0);

namespace Snippet
{
    public class Point
    {
        public int X;
        public int Y;

        public Point(int x, int y)
        {
            this.X = default(int);
            this.Y = default(int);
            this.X = x;
            this.Y = y;
        }
    }
}
