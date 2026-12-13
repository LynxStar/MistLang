using global::Standard;

using global::Snippet;

string message = "Hello from Mist!";
int total = 0;
global::Snippet.Point origin = new global::Snippet.Point(0, 0);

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
