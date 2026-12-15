namespace RoboSim.Core
{
    /// <summary> uniform result wrapper: success with value, or failure with stable code and message.</summary>
    public readonly struct Result<T>
    {
        /// <summary>Whether the operation succeeded.</summary>
        public bool IsSuccess { get; }
        /// <summary>Result value; default when failed.</summary>
        public T Value { get; }
        /// <summary>Stable error code; empty when succeeded.</summary>
        public string ErrorCode { get; }
        /// <summary>Human-readable developer message.</summary>
        public string Message { get; }

        private Result(bool ok, T value, string code, string message)
        {
            IsSuccess = ok;
            Value = value;
            ErrorCode = code;
            Message = message;
        }

        /// <summary>Creates a successful result.</summary>
        public static Result<T> Ok(T value) => new Result<T>(true, value, string.Empty, string.Empty);

        /// <summary>Creates a failed result.</summary>
        public static Result<T> Fail(string errorCode, string message) =>
            new Result<T>(false, default, errorCode ?? string.Empty, message ?? string.Empty);
    }
}
