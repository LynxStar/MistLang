using global::Standard;

using global::Snippet;

global::System.ReadOnlySpan<int> ro = stackalloc int[3];
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"ro.Length={ro.Length}"));
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"ro[0]={ro[0]}"));
global::System.Span<global::Snippet.Point> points = stackalloc global::Snippet.Point[2];
points[0] = new global::Snippet.Point(1, 2);
points[1] = new global::Snippet.Point(3, 4);
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"points[0].x={points[0].x}"));
global::System.Console.WriteLine(global::System.FormattableString.Invariant($"points[1].y={points[1].y}"));

namespace Snippet
{
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct Point
    {
        public int x;
        public int y;

        public Point(int a, int b)
        {
            this.x = default(int);
            this.y = default(int);
            this.x = a;
            this.y = b;
        }

        private Point(int p0, int p1, global::Mist.Emission.CSharp.__StructInit marker)
        {
            this.x = p0;
            this.y = p1;
        }

        internal static Point __FromParts(int p0, int p1, global::Mist.Emission.CSharp.__StructInit marker)
        {
            return new Point(p0, p1, default(global::Mist.Emission.CSharp.__StructInit));
        }
    }
}
