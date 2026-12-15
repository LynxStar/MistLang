using Standard;

using Snippet;

static Result<Void> SuccessResult()
{
    return new Result<Void>(Void.Instance, true);
}
Result<Void> success = SuccessResult();
System.Console.WriteLine($"IsSuccess: {success.IsSuccess()}");

namespace Snippet
{
    public class Result<T>
    {
        [System.Diagnostics.CodeAnalysis.AllowNull]
        private T value;
        private bool success;

        public Result(T value, bool success)
        {
            this.success = default(bool);
            MistǀReceiver<T>.Rebind(ref this.value, value);
            this.success = success;
        }

        public bool IsSuccess()
        {
            return this.success;
        }
    }
}
