using global::Standard;

using global::Snippet;

static global::Snippet.Result<global::Standard.Void> SuccessResult()
{
    return new global::Snippet.Result<global::Standard.Void>(global::Standard.Void.Instance, true);
}
global::Snippet.Result<global::Standard.Void> success = SuccessResult();
global::System.Console.WriteLine($"IsSuccess: {success.IsSuccess()}");

namespace Snippet
{
    public class Result<T>
    {
        [global::System.Diagnostics.CodeAnalysis.AllowNull]
        private T value;
        private bool success;

        public Result(T value, bool success)
        {
            this.success = default(bool);
            this.value = value;
            this.success = success;
        }

        public bool IsSuccess()
        {
            return this.success;
        }
    }
}
