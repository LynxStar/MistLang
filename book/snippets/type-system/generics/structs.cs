using Standard;

using Snippet;

System.Console.WriteLine(new Pair<int, string>(1, "one").Describe());

namespace Snippet
{
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct Pair<A, B>
    {
        public A First;
        public B Second;

        public Pair(A first, B second)
        {
            this.First = default(Pair<A, B>).First!;
            this.Second = default(Pair<A, B>).Second!;
            MistǀReceiver<A>.Rebind(ref this.First, first);
            MistǀReceiver<B>.Rebind(ref this.Second, second);
        }

        private Pair(A p0, B p1, Mist.Emission.CSharp.__StructInit marker)
        {
            this.First = p0;
            this.Second = p1;
        }

        internal static Pair<A, B> __FromParts(A p0, B p1, Mist.Emission.CSharp.__StructInit marker)
        {
            return new Pair<A, B>(p0, p1, default(Mist.Emission.CSharp.__StructInit));
        }

        internal static class ǀEnumStorage
        {
            internal static Pair<A, B> ǀCreate(A ǀdefault0, B ǀdefault1)
            {
                var ǀvalue = default(Pair<A, B>);
                ǀvalue.First = ǀdefault0;
                ǀvalue.Second = ǀdefault1;
                return ǀvalue;
            }
        }

        public readonly string Describe()
        {
            return $"({MistInvariant.Text(this.First)}, {MistInvariant.Text(this.Second)})";
        }
    }
}
