namespace CppSpy.Core;

public readonly record struct Result<T>
{
    public T? Value { get; }
    public string? Error { get; }

    private Result(T? value, string? error) => (Value, Error) = (value, error);

    public bool IsOk => Error is null;

    public static Result<T> Ok(T value) => new(value, null);
    public static Result<T> Fail(string error) => new(default, error);

    public T Unwrap() => Error is null ? Value! : throw new InvalidOperationException(Error);
}
