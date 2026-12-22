using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;

namespace CargoHUB.Framework;

public abstract class Response : IResult
{
    private readonly List<(string Name, string Value)> _headers = [];

    public int StatusCode { get; protected set; } = StatusCodes.Status200OK;
    public IReadOnlyList<(string Name, string Value)> HeaderList => _headers;

    public Response Header(string name, string value)
    {
        _headers.Add((name, value));
        return this;
    }

    public Response WithStatus(int code)
    {
        StatusCode = code;
        return this;
    }

    protected abstract Task WriteBodyAsync(HttpContext ctx);

    public async Task ExecuteAsync(HttpContext ctx)
    {
        ctx.Response.StatusCode = StatusCode;
        foreach (var (name, value) in _headers)
            ctx.Response.Headers.Append(name, value);
        await WriteBodyAsync(ctx);
    }

    public static Response Status(int code)  => new EmptyResponse(code);
    public static Response NoContent()       => new EmptyResponse(StatusCodes.Status204NoContent);
    public static Response BadRequest()      => new EmptyResponse(StatusCodes.Status400BadRequest);
    public static Response Created()        => new EmptyResponse(StatusCodes.Status201Created);
    public static Response Unauthorized()    => new EmptyResponse(StatusCodes.Status401Unauthorized);
    public static Response Forbidden()       => new EmptyResponse(StatusCodes.Status403Forbidden);
    public static Response NotFound()        => new EmptyResponse(StatusCodes.Status404NotFound);
    public static Response Conflict()        => new EmptyResponse(StatusCodes.Status409Conflict);
    public static Response ServerError()        => new EmptyResponse(StatusCodes.Status500InternalServerError);
    public static Response NotImplemented()        => new EmptyResponse(StatusCodes.Status501NotImplemented);

    // Errors with an explanation use the RFC 9457 problem details format.
    public static Response Problem(int code, string detail) => new ProblemResponse(code, detail);
    public static Response BadRequest(string detail)       => Problem(StatusCodes.Status400BadRequest, detail);
    public static Response Conflict(string detail)         => Problem(StatusCodes.Status409Conflict, detail);

    public static Response Ok()        => new EmptyResponse(StatusCodes.Status200OK);
    public static Response<T> Ok<T>(T body)       => Response<T>.Ok(body);
    public static Response<T> Created<T>(T body)  => Response<T>.Created(body);
    public static Response<T> Accepted<T>(T body) => Response<T>.Accepted(body);

    private sealed class EmptyResponse : Response
    {
        public EmptyResponse(int status) => StatusCode = status;
        protected override Task WriteBodyAsync(HttpContext ctx) => Task.CompletedTask;
    }

    private sealed class ProblemResponse : Response
    {
        private readonly string _detail;

        public ProblemResponse(int status, string detail)
        {
            StatusCode = status;
            _detail = detail;
        }

        protected override Task WriteBodyAsync(HttpContext ctx) => WriteProblemAsync(ctx, StatusCode, _detail);
    }

    protected static Task WriteProblemAsync(HttpContext ctx, int status, string detail)
    {
        var problem = new ProblemDetails
        {
            Title = ReasonPhrases.GetReasonPhrase(status),
            Status = status,
            Detail = detail,
        };
        return ctx.Response.WriteAsJsonAsync(problem, options: null, "application/problem+json", ctx.RequestAborted);
    }
}

public sealed class Response<T> : Response
{
    private readonly T? _body;
    private readonly string? _problemDetail;

    private Response(T? body, int status, string? problemDetail = null)
    {
        _body = body;
        StatusCode = status;
        _problemDetail = problemDetail;
    }

    public T? Body => _body;

    public static new Response<T> BadRequest() => new(default, StatusCodes.Status400BadRequest);
    public static new Response<T> Ok(T body)       => new(body, StatusCodes.Status200OK);
    public static new Response<T> Created(T body)  => new(body, StatusCodes.Status201Created);
    public static new Response<T> Accepted(T body) => new(body, StatusCodes.Status202Accepted);
    public static new Response<T> NotFound()       => new(default, StatusCodes.Status404NotFound);

    // A route that returns a body on success can still explain an error, so OpenAPI keeps the
    // success schema of the route.
    public static new Response<T> Problem(int code, string detail) => new(default, code, detail);
    public static new Response<T> BadRequest(string detail)       => Problem(StatusCodes.Status400BadRequest, detail);
    public static new Response<T> Conflict(string detail)         => Problem(StatusCodes.Status409Conflict, detail);

    public new Response<T> Header(string name, string value)
    {
        base.Header(name, value);
        return this;
    }

    public new Response<T> WithStatus(int code)
    {
        base.WithStatus(code);
        return this;
    }

    public Response<T> CacheFor(TimeSpan ttl) =>
        Header("Cache-Control", $"max-age={(int)ttl.TotalSeconds}");

    protected override Task WriteBodyAsync(HttpContext ctx)
    {
        if (_problemDetail is not null)
            return WriteProblemAsync(ctx, StatusCode, _problemDetail);

        return _body is null
            ? Task.CompletedTask
            : ctx.Response.WriteAsJsonAsync(_body, ctx.RequestAborted);
    }
}
