using System.Net;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Autodesk.Construction.AccountAdmin.Test;

/// <summary>
/// 	Offline tests for the status code that <see cref="ConstructionAccountAdminApiException"/> exposes.
/// </summary>
[TestClass]
public class ServiceApiExceptionTests
{
    [TestMethod]
    public void StatusCode_WithResponse_MatchesResponse()
    {
        using HttpResponseMessage response = new(HttpStatusCode.Conflict);

        ConstructionAccountAdminApiException exception = new("message", response, new HttpRequestException());

        Assert.AreEqual(HttpStatusCode.Conflict, exception.StatusCode);
    }

    [TestMethod]
    public void StatusCode_WithoutResponse_IsNull()
    {
        ConstructionAccountAdminApiException exception = new("message", null, new HttpRequestException());

        Assert.IsNull(exception.StatusCode);
    }
}
