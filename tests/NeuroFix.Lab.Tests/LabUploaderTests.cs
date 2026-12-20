using System.Net;
using System.Text;
using NeuroFix.Lab;

namespace NeuroFix.Lab.Tests;

public class LabUploaderTests
{
    private const string Jwt = "eyJhbGciOiJSUzI1NiJ9.SECRET-PAYLOAD.SECRET-SIG";
    private const string RequestToken = "REQUEST-TOKEN-SECRET";
    private static readonly byte[] Body = Encoding.UTF8.GetBytes("{\"format\":1}");

    private static Dictionary<string, string?> Env(string requestUrl = "https://token.actions.example/idtoken?api-version=2.0") =>
        new(StringComparer.Ordinal)
        {
            [LabUploader.RequestUrlVariable] = requestUrl,
            [LabUploader.RequestTokenVariable] = RequestToken,
        };

    [Fact]
    public async Task Uploader_never_logs_token_and_requires_https()
    {
        using var handler = new RecordingHandler();
        using var http = new HttpClient(handler, disposeHandler: false);
        using var log = new StringWriter();

        var ok = await new LabUploader(http, log).UploadAsync(Body, new Uri("https://server.example"), Env(), CancellationToken.None);

        Assert.True(ok);
        Assert.Equal(2, handler.Requests.Count);

        var tokenRequest = handler.Requests[0];
        Assert.Equal(HttpMethod.Get, tokenRequest.Method);
        Assert.EndsWith("&audience=neurofix-lab", tokenRequest.Uri.OriginalString, StringComparison.Ordinal);
        Assert.Equal("Bearer " + RequestToken, tokenRequest.Authorization);

        var upload = handler.Requests[1];
        Assert.Equal(HttpMethod.Post, upload.Method);
        Assert.Equal("https://server.example/lab/results", upload.Uri.AbsoluteUri);
        Assert.Equal("Bearer " + Jwt, upload.Authorization);
        Assert.Equal(Body, upload.Body);

        // السيرفر الوهمي يعيد الرمزين في رده عمداً: يجب ألا يظهر أي منهما في السجل.
        var text = log.ToString();
        Assert.DoesNotContain("SECRET", text, StringComparison.Ordinal);
        Assert.DoesNotContain(Jwt, text, StringComparison.Ordinal);
        Assert.DoesNotContain(RequestToken, text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("http://server.example")]
    [InlineData("ftp://server.example")]
    [InlineData("https://user:pass@server.example")]
    public async Task Non_https_server_refused_before_any_request(string server)
    {
        using var handler = new RecordingHandler();
        using var http = new HttpClient(handler, disposeHandler: false);
        using var log = new StringWriter();

        var ok = await new LabUploader(http, log).UploadAsync(Body, new Uri(server), Env(), CancellationToken.None);

        Assert.False(ok);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Missing_oidc_or_non_https_token_endpoint_refused()
    {
        using var handler = new RecordingHandler();
        using var http = new HttpClient(handler, disposeHandler: false);
        using var log = new StringWriter();
        var uploader = new LabUploader(http, log);

        Assert.False(await uploader.UploadAsync(Body, new Uri("https://server.example"), new Dictionary<string, string?>(), CancellationToken.None));
        Assert.False(await uploader.UploadAsync(Body, new Uri("https://server.example"), Env("http://token.example/x?a=1"), CancellationToken.None));
        Assert.Empty(handler.Requests);
        Assert.DoesNotContain(RequestToken, log.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Server_rejection_fails_upload()
    {
        using var handler = new RecordingHandler { UploadStatus = HttpStatusCode.Unauthorized };
        using var http = new HttpClient(handler, disposeHandler: false);
        using var log = new StringWriter();

        Assert.False(await new LabUploader(http, log).UploadAsync(Body, new Uri("https://server.example"), Env(), CancellationToken.None));
        Assert.DoesNotContain("SECRET", log.ToString(), StringComparison.Ordinal);
    }

    private sealed record Recorded(HttpMethod Method, Uri Uri, string? Authorization, byte[] Body);

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<Recorded> Requests { get; } = [];

        public HttpStatusCode UploadStatus { get; set; } = HttpStatusCode.OK;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            byte[] body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            Requests.Add(new Recorded(request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(), body));

            var reply = request.Method == HttpMethod.Get
                ? "{\"count\":1,\"value\":\"" + Jwt + "\"}"
                : "{\"ok\":true,\"echo\":\"" + Jwt + " " + RequestToken + "\"}";
            return new HttpResponseMessage(request.Method == HttpMethod.Get ? HttpStatusCode.OK : UploadStatus)
            {
                Content = new StringContent(reply, Encoding.UTF8, "application/json"),
            };
        }
    }
}
