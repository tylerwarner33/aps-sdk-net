using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Autodesk.SDKManager;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Autodesk.Oss.Test;

/// <summary>
/// 	Offline tests for the file handling of <see cref="OssClient"/> downloads.
/// </summary>
/// <remarks>
/// 	A local HTTP server replaces OSS and the signed S3 URL, so these tests need no credentials.
/// </remarks>
[TestClass]
public class OssClientDownloadTests
{
    private const int ChunkSizeInBytes = 5 * 1024 * 1024;
    private const string BucketKey = "bucket";
    private const string ObjectKey = "object";
    private const string AccessToken = "offline";

    private FakeObjectServer _server = null!;
    private OssClient _ossClient = null!;
    private string _targetPath = null!;

    [TestInitialize]
    public void TestInitialize()
    {
        _server = new FakeObjectServer();

        Autodesk.SDKManager.SDKManager sdkManager = SdkManagerBuilder.Create().Build();
        sdkManager.ApsClient.Service.Client.BaseAddress = _server.BaseAddress;

        _ossClient = new OssClient(sdkManager);
        _targetPath = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
    }

    [TestCleanup]
    public void TestCleanup()
    {
        _server.Dispose();
        File.Delete(_targetPath);
    }

    /// <summary>
    /// 	Reads the file immediately after the download, which needs a closed and complete file.
    /// </summary>
    /// <remarks>
    /// 	The sizes cover a small object, an exact part boundary, a small last part, and three parts.
    /// 	A small last part stays in the <see cref="FileStream"/> buffer until the stream closes.
    /// </remarks>
    [TestMethod]
    [DataRow(1000)]
    [DataRow(ChunkSizeInBytes)]
    [DataRow(ChunkSizeInBytes + 1001)]
    [DataRow(12 * 1024 * 1024)]
    public async Task DownloadObjectAsync_ToFile_LeavesClosedFileWithMatchingContent(int size)
    {
        _server.Content = CreateContent(size);

        await DownloadToFileAsync();

        AssertFileMatches(_server.Content);
    }

    [TestMethod]
    public async Task DownloadObjectAsync_ToExistingLongerFile_ReplacesContent()
    {
        await File.WriteAllBytesAsync(_targetPath, new byte[5000]);
        _server.Content = CreateContent(1000);

        await DownloadToFileAsync();

        AssertFileMatches(_server.Content);
    }

    [TestMethod]
    public async Task DownloadObjectAsync_TwiceToSameFile_KeepsOneCopy()
    {
        _server.Content = CreateContent(1000);

        await DownloadToFileAsync();
        await DownloadToFileAsync();

        AssertFileMatches(_server.Content);
    }

    [TestMethod]
    public async Task DownloadObjectAsync_WhenPartsAreForbidden_ThrowsAndClosesFile()
    {
        _server.Content = CreateContent(1000);
        _server.PartStatusCode = HttpStatusCode.Forbidden;

        Exception? exception = await CatchAsync(() => DownloadToFileAsync());

        Assert.IsInstanceOfType(exception, typeof(S3ServiceApiException));

        AssertFileIsClosed();
    }

    [TestMethod]
    public async Task DownloadObjectAsync_WhenCanceledBetweenParts_ThrowsAndClosesFile()
    {
        _server.Content = CreateContent(ChunkSizeInBytes + 1001);
        using CancellationTokenSource cancellationTokenSource = new();
        _server.PartRequested = cancellationTokenSource.Cancel;

        Exception? exception = await CatchAsync(() => DownloadToFileAsync(cancellationTokenSource.Token));

        Assert.IsInstanceOfType(exception, typeof(OperationCanceledException));

        AssertFileIsClosed();
    }

    [TestMethod]
    public async Task DownloadObjectAsync_ToStream_ReturnsReadableStreamAtStart()
    {
        _server.Content = CreateContent(ChunkSizeInBytes + 1001);

        using Stream stream = await _ossClient.DownloadObjectAsync(
            bucketKey: BucketKey,
            objectKey: ObjectKey,
            accessToken: AccessToken);
        using MemoryStream copy = new();
        await stream.CopyToAsync(copy);

        Assert.IsTrue(_server.Content.AsSpan().SequenceEqual(copy.ToArray()));
    }

    private Task DownloadToFileAsync(CancellationToken cancellationToken = default) =>
        _ossClient.DownloadObjectAsync(
            bucketKey: BucketKey,
            objectKey: ObjectKey,
            filePath: _targetPath,
            cancellationToken: cancellationToken,
            accessToken: AccessToken);

    private static async Task<Exception?> CatchAsync(Func<Task> action)
    {
        try
        {
            await action();
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private void AssertFileMatches(byte[] expected)
    {
        byte[] actual = File.ReadAllBytes(_targetPath);

        Assert.AreEqual(expected.Length, actual.Length);
        Assert.IsTrue(expected.AsSpan().SequenceEqual(actual), "The file content differs from the object.");
    }

    private void AssertFileIsClosed()
    {
        using FileStream exclusive = new(_targetPath, FileMode.Open, FileAccess.Read, FileShare.None);
    }

    private static byte[] CreateContent(int size)
    {
        byte[] content = new byte[size];
        new Random(Seed: 1).NextBytes(content);
        return content;
    }

    /// <summary>
    /// 	Serves one object through a signed URL response and HTTP range requests.
    /// </summary>
    private sealed class FakeObjectServer : IDisposable
    {
        private readonly HttpListener _listener = new();

        public FakeObjectServer()
        {
            BaseAddress = new Uri($"http://localhost:{GetFreePort()}/");
            _listener.Prefixes.Add(BaseAddress.ToString());
            _listener.Start();
            _ = ServeAsync();
        }

        public Uri BaseAddress { get; }

        public byte[] Content { get; set; } = [];

        public HttpStatusCode PartStatusCode { get; set; } = HttpStatusCode.PartialContent;

        public Action? PartRequested { get; set; }

        public void Dispose() => _listener.Close();

        private async Task ServeAsync()
        {
            while (true)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync();
                }
                catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException)
                {
                    return;
                }

                byte[] body = CreateResponse(context.Request, context.Response);
                context.Response.ContentLength64 = body.Length;
                await context.Response.OutputStream.WriteAsync(body);
                context.Response.Close();
            }
        }

        private byte[] CreateResponse(HttpListenerRequest request, HttpListenerResponse response)
        {
            if (request.Url!.AbsolutePath.EndsWith("/signeds3download", StringComparison.Ordinal))
            {
                response.ContentType = "application/json";
                return Encoding.UTF8.GetBytes(
                    $$"""{"status":"complete","url":"{{BaseAddress}}s3","size":{{Content.Length}}}""");
            }

            PartRequested?.Invoke();
            response.StatusCode = (int)PartStatusCode;
            if (PartStatusCode is not HttpStatusCode.PartialContent)
            {
                return [];
            }

            Match range = Regex.Match(request.Headers["Range"]!, @"^bytes=(\d+)-(\d+)$");
            int start = int.Parse(range.Groups[1].Value);
            int end = Math.Min(int.Parse(range.Groups[2].Value), Content.Length - 1);
            return Content[start..(end + 1)];
        }

        private static int GetFreePort()
        {
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
    }
}
