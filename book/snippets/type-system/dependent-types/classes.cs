using Standard;

using Snippet;

System.Console.WriteLine(new TypedBuffer<int, Const_4>(7).Describe());

namespace Snippet
{
    public class TypedBuffer<T, TSize>
        where TSize : IConstIntegral
    {
        [System.Diagnostics.CodeAnalysis.AllowNull]
        public T Value;
        public static int Size => ((int)TSize.Value);

        public TypedBuffer(T value)
        {
            MistǀReceiver<T>.Rebind(ref this.Value, value);
        }

        public string Describe()
        {
            return System.FormattableString.Invariant($"TypedBuffer<{((int)TSize.Value)}>(value={MistInvariant.Text(this.Value)})");
        }
    }
}
