using Standard;

using Snippet;

System.Console.WriteLine(new ValOnly<int>(42).Show());

namespace Snippet
{
    internal class ValOnly<T>
        where T : struct
    {
        public T Item;

        public ValOnly(T item)
        {
            MistǀReceiver<T>.Rebind(ref this.Item, item);
        }

        public string Show()
        {
            return $"ValOnly: {MistInvariant.Text(this.Item)}";
        }
    }
}
