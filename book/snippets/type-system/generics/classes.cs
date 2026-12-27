using Standard;

using Snippet;

System.Console.WriteLine(new GenericBox<int>(42).GetItem().ToString(System.Globalization.CultureInfo.InvariantCulture));

namespace Snippet
{
    public class GenericBox<T>
    {
        [System.Diagnostics.CodeAnalysis.AllowNull]
        private T item;

        public GenericBox(T item)
        {
            MistǀReceiver<T>.Rebind(ref this.item, item);
        }

        public T GetItem()
        {
            return this.item;
        }

        public string Describe()
        {
            return $"GenericBox({MistInvariant.Text(this.item)})";
        }
    }
}
