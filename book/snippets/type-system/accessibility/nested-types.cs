using Standard;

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
        Outer.Inner inner = new Outer.Inner(this);
        return inner.ReadSecret();
    }

    private class Inner
    {
        private Outer owner;

        public Inner(Outer owner)
        {
            this.owner = owner;
        }

        public int ReadSecret()
        {
            return this.owner.secret;
        }
    }
}
