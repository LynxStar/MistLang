using global::Standard;

namespace Snippet;

public class Outer
{
    private int secret;

    public Outer(int secret)
    {
        this.secret = default(int);
        this.secret = secret;
    }

    public int ExposeViaInner()
    {
        global::Snippet.Outer.Inner inner = new global::Snippet.Outer.Inner(this);
        return inner.ReadSecret();
    }

    private class Inner
    {
        private global::Snippet.Outer owner;

        public Inner(global::Snippet.Outer owner)
        {
            this.owner = owner;
        }

        public int ReadSecret()
        {
            return this.owner.secret;
        }
    }
}
