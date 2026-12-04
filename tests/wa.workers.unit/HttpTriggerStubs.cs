using System.Collections.Immutable;
using System.Net;
using System.Security.Claims;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;

namespace wa.workers.unit;

/// <summary>Hand-rolled <see cref="HttpRequestData"/> for HTTP-trigger tests (no Moq); optional <c>x-zip-sign</c> and <c>traceparent</c> headers.</summary>
internal sealed class TestHttpRequest : HttpRequestData
{
    private readonly HttpHeadersCollection _headers = new();

    public TestHttpRequest(string? zipSign = null, string? traceparent = null)
        : base(TestFunctionContext.Instance)
    {
        if (zipSign is not null) _headers.Add("x-zip-sign", zipSign);
        if (traceparent is not null) _headers.Add("traceparent", traceparent);
    }

    public override Stream Body => new MemoryStream();
    public override IReadOnlyCollection<IHttpCookie> Cookies => Array.Empty<IHttpCookie>();
    public override HttpHeadersCollection Headers => _headers;
    public override IEnumerable<ClaimsIdentity> Identities => Enumerable.Empty<ClaimsIdentity>();
    public override string Method => "POST";
    public override Uri Url => new("https://example.com/zip");

    public override HttpResponseData CreateResponse() => new TestHttpResponse();
}

/// <summary>Hand-rolled <see cref="HttpResponseData"/>.</summary>
internal sealed class TestHttpResponse : HttpResponseData
{
    public TestHttpResponse()
        : base(TestFunctionContext.Instance)
    {
    }

    public override Stream Body { get; set; } = new MemoryStream();
    public override HttpStatusCode StatusCode { get; set; }
    public override HttpHeadersCollection Headers { get; set; } = new();
    public override HttpCookies Cookies => new TestHttpCookies();
}

internal sealed class TestHttpCookies : HttpCookies
{
    public override void Append(string name, string value) { }
    public override void Append(IHttpCookie cookie) { }
    public override IHttpCookie CreateNew() => throw new NotImplementedException();
}

/// <summary>Minimal <see cref="FunctionContext"/>: only required by the <see cref="HttpRequestData"/> base constructor.</summary>
internal sealed class TestFunctionContext : FunctionContext
{
    public static readonly TestFunctionContext Instance = new();

    public override string InvocationId => "test-invocation-id";
    public override string FunctionId => "test-function-id";
    public override TraceContext TraceContext => new TestTraceContext();
    public override BindingContext BindingContext => new TestBindingContext();
    public override RetryContext RetryContext => new TestRetryContext();
    public override IServiceProvider InstanceServices { get; set; } = null!;
    public override FunctionDefinition FunctionDefinition => new TestFunctionDefinition();
    public override IDictionary<object, object> Items { get; set; } = new Dictionary<object, object>();
    public override IInvocationFeatures Features => throw new NotImplementedException();
}

internal sealed class TestTraceContext : TraceContext
{
    public override string TraceParent => null!;
    public override string TraceState => null!;
}

internal sealed class TestBindingContext : BindingContext
{
    public override IReadOnlyDictionary<string, object?> BindingData => new Dictionary<string, object?>();
}

internal sealed class TestRetryContext : RetryContext
{
    public override int RetryCount => 0;
    public override int MaxRetryCount => 1;
}

internal sealed class TestFunctionDefinition : FunctionDefinition
{
    public override ImmutableArray<FunctionParameter> Parameters => ImmutableArray<FunctionParameter>.Empty;
    public override string PathToAssembly => "test";
    public override string EntryPoint => "test";
    public override string Id => "test";
    public override string Name => "test";
    public override IImmutableDictionary<string, BindingMetadata> InputBindings => ImmutableDictionary<string, BindingMetadata>.Empty;
    public override IImmutableDictionary<string, BindingMetadata> OutputBindings => ImmutableDictionary<string, BindingMetadata>.Empty;
}
