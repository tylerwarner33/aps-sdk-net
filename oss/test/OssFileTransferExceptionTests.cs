using System.Net;
using System.Net.Sockets;
using System.Text;
using Autodesk.SDKManager;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Autodesk.Oss.Test;

/// <summary>
/// 	Offline tests for the details that a failed upload or download exposes.
/// </summary>
/// <remarks>
/// 	A local HTTP server replaces OSS and the signed S3 URLs, so these tests need no credentials.
/// </remarks>
[TestClass]
public class OssFileTransferExceptionTests
{
    private HttpListener _server = null!;
    private Uri _baseAddress = null!;
    private HttpStatusCode _storageStatusCode;
    private bool _dropConnection;
    private OssClient _ossClient = null!;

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

    [TestMethod]
    [DataRow(HttpStatusCode.Forbidden)]
    [DataRow(HttpStatusCode.NotFound)]
    public async Task DownloadObjectAsync_WhenStorageReturnsError_KeepsStatusAndInnerException(HttpStatusCode statusCode)
    {
        _storageStatusCode = statusCode;

        S3ServiceApiException exception = await CatchAsync<S3ServiceApiException>(DownloadAsync);

        Assert.AreEqual(statusCode, exception.StatusCode);
        Assert.IsInstanceOfType(exception.InnerException, typeof(HttpRequestException));
        Assert.AreEqual(500, exception.ErrorCode);
    }

    [TestMethod]
    public async Task DownloadObjectAsync_WhenConnectionDrops_KeepsOriginalCause()
    {
        _dropConnection = true;

        S3ServiceApiException exception = await CatchAsync<S3ServiceApiException>(DownloadAsync);

        Assert.IsNull(exception.StatusCode);
        Assert.IsInstanceOfType(exception.InnerException, typeof(HttpRequestException));
        Assert.IsInstanceOfType(exception.InnerException!.InnerException, typeof(IOException));
    }

    [TestMethod]
    [DataRow(HttpStatusCode.BadRequest)]
    [DataRow(HttpStatusCode.InternalServerError)]
    public async Task UploadObjectAsync_WhenStorageReturnsError_KeepsStatusAndInnerException(HttpStatusCode statusCode)
    {
        _storageStatusCode = statusCode;
        using MemoryStream source = new([1, 2, 3]);

        S3ServiceApiException exception = await CatchAsync<S3ServiceApiException>(
            () => _ossClient.UploadObjectAsync(
                bucketKey: "bucket",
                objectKey: "object",
                sourceToUpload: source,
                accessToken: "offline",
                cancellationToken: CancellationToken.None));

        Assert.AreEqual(statusCode, exception.StatusCode);
        Assert.IsNotNull(exception.InnerException);
        Assert.AreEqual(500, exception.ErrorCode);
    }

    private Task DownloadAsync() =>
        _ossClient.DownloadObjectAsync(bucketKey: "bucket", objectKey: "object", accessToken: "offline");

    private static async Task<TException> CatchAsync<TException>(Func<Task> action)
        where TException : Exception
    {
        try
        {
            await action();
        }
        catch (TException exception)
        {
            return exception;
        }

        throw new AssertFailedException($"Expected {typeof(TException).Name}, but no exception was thrown.");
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

            string path = context.Request.Url!.AbsolutePath;
            string body = "";
            if (path.EndsWith("/signeds3download", StringComparison.Ordinal))
            {
                body = $$"""{"status":"complete","url":"{{_baseAddress}}s3","size":3}""";
            }
            else if (path.EndsWith("/signeds3upload", StringComparison.Ordinal))
            {
                body = $$"""{"uploadKey":"key","urls":["{{_baseAddress}}s3"]}""";
            }
            else if (_dropConnection)
            {
                // Announce three bytes, send one, and close the connection.
                context.Response.ContentLength64 = 3;
                await context.Response.OutputStream.WriteAsync(new byte[1]);
                await context.Response.OutputStream.FlushAsync();
                context.Response.Abort();
                continue;
            }
            else
            {
                context.Response.StatusCode = (int)_storageStatusCode;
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
