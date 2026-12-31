using System.Net;
using System.Net.Sockets;
using System.Text;
using Autodesk.SDKManager;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Autodesk.Oss.Test;

/// <summary>
/// 	Offline tests for the retry behavior of <see cref="OssClient"/> uploads.
/// </summary>
/// <remarks>
/// 	A local HTTP server replaces OSS and the signed S3 URLs, so these tests need no credentials.
/// </remarks>
[TestClass]
public class OssClientUploadTests
{
    private const int ChunkSizeInBytes = 5 * 1024 * 1024;
    private const int MaximumAttempts = 5;

    private readonly Dictionary<int, byte[]> _storedParts = [];
    private readonly List<int> _requestedParts = [];
    private HttpListener _server = null!;
    private Uri _baseAddress = null!;
    private OssClient _ossClient = null!;

    /// <summary>
    /// 	Selects the storage response from the part number and the count of earlier storage requests.
    /// </summary>
    private Func<int, int, HttpStatusCode> _respond = (_, _) => HttpStatusCode.OK;

    [TestInitialize]
    public void TestInitialize()
    {
        _baseAddress = new Uri($"http://localhost:{GetFreePort()}/");
        _server = new HttpListener();
        _server.Prefixes.Add(_baseAddress.ToString());
        _server.Start();
        _ = ServeAsync();

        Autodesk.SDKManager.SDKManager sdkManager = SdkManagerBuilder.Create().Build();
        sdkManager.ApsClient.Service.Client.BaseAddress = _baseAddress;
        _ossClient = new OssClient(sdkManager);
    }

    [TestCleanup]
    public void TestCleanup() => _server.Close();

    /// <summary>
    /// 	The time limit stops the test if the upload never stops by itself.
    /// </summary>
    [TestMethod]
    [DataRow(HttpStatusCode.Forbidden)]
    [DataRow(HttpStatusCode.BadRequest)]
    public async Task UploadObjectAsync_WhenStorageAlwaysFails_StopsAfterMaximumAttempts(HttpStatusCode statusCode)
    {
        _respond = (_, _) => statusCode;
        using CancellationTokenSource timeLimit = new(TimeSpan.FromSeconds(5));
        Exception? exception = null;

        try
        {
            await UploadAsync(CreateContent(1000), timeLimit.Token);
        }
        catch (Exception caught)
        {
            exception = caught;
        }

        Assert.IsInstanceOfType(exception, typeof(S3ServiceApiException));
        Assert.AreEqual(MaximumAttempts, _requestedParts.Count);
    }

    /// <summary>
    /// 	A retry must send a part to its own URL, not to the URL of the next part.
    /// </summary>
    [TestMethod]
    [DataRow(HttpStatusCode.Forbidden, 0)]
    [DataRow(HttpStatusCode.BadRequest, 0)]
    [DataRow(HttpStatusCode.BadRequest, 1)]
    public async Task UploadObjectAsync_WhenOneAttemptFails_StoresEachPartAtItsOwnUrl(
        HttpStatusCode statusCode,
        int failedRequestIndex)
    {
        _respond = (_, requestIndex) => requestIndex == failedRequestIndex ? statusCode : HttpStatusCode.OK;
        byte[] content = CreateContent((2 * ChunkSizeInBytes) + 1000);

        await UploadAsync(content, CancellationToken.None);

        CollectionAssert.AreEquivalent(new[] { 1, 2, 3 }, _storedParts.Keys);
        byte[] stored = [.. _storedParts[1], .. _storedParts[2], .. _storedParts[3]];
        Assert.IsTrue(content.AsSpan().SequenceEqual(stored), "The stored parts differ from the source.");
    }

    private async Task UploadAsync(byte[] content, CancellationToken cancellationToken)
    {
        using MemoryStream source = new(content);

        await _ossClient.UploadObjectAsync(
            bucketKey: "bucket",
            objectKey: "object",
            sourceToUpload: source,
            accessToken: "offline",
            cancellationToken: cancellationToken);
    }

    private static byte[] CreateContent(int size)
    {
        byte[] content = new byte[size];
        new Random(Seed: 1).NextBytes(content);
        return content;
    }

    private async Task ServeAsync()
    {
        while (true)
        {
            HttpListenerContext context;
            try
            {
                context = await _server.GetContextAsync();
            }
            catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException)
            {
                return;
            }

            string body = "{}";
            HttpListenerRequest request = context.Request;
            if (request.HttpMethod == "PUT")
            {
                using MemoryStream received = new();
                await request.InputStream.CopyToAsync(received);

                int part = int.Parse(request.QueryString["part"]!);
                HttpStatusCode statusCode = _respond(part, _requestedParts.Count);
                _requestedParts.Add(part);
                context.Response.StatusCode = (int)statusCode;
                if (statusCode is HttpStatusCode.OK)
                {
                    _storedParts[part] = received.ToArray();
                }
            }
            else if (request.HttpMethod == "GET")
            {
                int firstPart = int.Parse(request.QueryString["firstPart"] ?? "1");
                int count = int.Parse(request.QueryString["parts"] ?? "1");
                IEnumerable<string> urls = Enumerable
                    .Range(firstPart, count)
                    .Select(part => $"\"{_baseAddress}s3?part={part}\"");
                body = $$"""{"uploadKey":"key","urls":[{{string.Join(",", urls)}}]}""";
            }

            context.Response.ContentType = "application/json";
            context.Response.Close(Encoding.UTF8.GetBytes(body), willBlock: false);
        }
    }

    private static int GetFreePort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
