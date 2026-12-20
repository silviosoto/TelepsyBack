using System.Collections.Generic;
using System.Linq;

namespace TelePsy.Domain.Common
{
    public class ErrorDetail
    {
        public string Code { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;

        public ErrorDetail() { }

        public ErrorDetail(string code, string message)
        {
            Code = code;
            Message = message;
        }
    }

    public class Result<T>
    {
        public bool IsSuccess { get; set; }
        public T? Data { get; set; }
        public List<ErrorDetail> Errors { get; set; } = new();

        public static Result<T> Success(T data) => new()
        {
            IsSuccess = true,
            Data = data,
            Errors = new List<ErrorDetail>()
        };

        public static Result<T> Failure(string code, string message) => new()
        {
            IsSuccess = false,
            Data = default,
            Errors = new List<ErrorDetail> { new(code, message) }
        };

        public static Result<T> Failure(IEnumerable<ErrorDetail> errors) => new()
        {
            IsSuccess = false,
            Data = default,
            Errors = errors.ToList()
        };
    }

    public class PagedResult<T>
    {
        public List<T> Items { get; set; } = new();
        public int PageNumber { get; set; }
        public int PageSize { get; set; }
        public int TotalCount { get; set; }
        public int TotalPages => PageSize > 0 ? (int)System.Math.Ceiling((double)TotalCount / PageSize) : 0;
        public bool IsFallbackMatch { get; set; }
        public string? FallbackMessage { get; set; }
    }
}
