using System.Net;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Autodesk.SecureServiceAccount.Test;

/// <summary>
/// 	Offline tests for the status code that <see cref="SecureServiceAccountApiException"/> exposes.
/// </summary>
[TestClass]
public class ServiceApiExceptionTests
{
    [TestMethod]
    public void StatusCode_WithResponse_MatchesResponse()
    {
        using HttpResponseMessage response = new(HttpStatusCode.Conflict);

        SecureServiceAccountApiException exception = new("message", response, new HttpRequestException());

        Assert.AreEqual(HttpStatusCode.Conflict, exception.StatusCode);
    }

    [TestMethod]
    public void StatusCode_WithoutResponse_IsNull()
    {
        SecureServiceAccountApiException exception = new("message", null, new HttpRequestException());

        Assert.IsNull(exception.StatusCode);
    }
}
